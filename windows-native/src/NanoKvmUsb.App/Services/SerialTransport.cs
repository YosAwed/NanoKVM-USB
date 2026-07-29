using System.IO.Ports;
using System.Threading.Channels;

namespace NanoKvmUsb.App.Services;

public sealed class SerialTransport : IAsyncDisposable
{
    private sealed record WriteRequest(byte[] Data, TaskCompletionSource Completion);

    /// <summary>How many consecutive hard write failures before tearing the link down.</summary>
    private const int ConsecutiveFailureLimit = 8;

    private readonly Lock _stateLock = new();
    private SerialPort? _port;
    private Channel<WriteRequest>? _writeQueue;
    private CancellationTokenSource? _writerCancellation;
    private Task? _writerTask;
    private int _faulted;
    private int _consecutiveFailures;

    public bool IsConnected
    {
        get
        {
            lock (_stateLock)
            {
                return _port?.IsOpen == true && _writeQueue is not null && !_writeQueue.Reader.Completion.IsCompleted;
            }
        }
    }

    public event EventHandler<Exception>? Faulted;

    public static IReadOnlyList<string> GetPortNames() =>
        SerialPort.GetPortNames().Order(StringComparer.OrdinalIgnoreCase).ToArray();

    public async Task ConnectAsync(string portName, int baudRate = 57600, CancellationToken cancellationToken = default)
    {
        await DisconnectAsync();
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Exchange(ref _faulted, 0);
        Interlocked.Exchange(ref _consecutiveFailures, 0);

        var port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None,
            ReadTimeout = 500,
            // Honoured by the synchronous Write path used below.
            WriteTimeout = 1500,
            DtrEnable = false,
            RtsEnable = false,
        };

        await Task.Run(port.Open, cancellationToken);

        // Small queue: overflow drops the oldest packet (soft) so a brief USB stall
        // cannot back up minutes of mouse motion.
        var queue = Channel.CreateBounded<WriteRequest>(
            new BoundedChannelOptions(48)
            {
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false,
                FullMode = BoundedChannelFullMode.DropOldest,
            },
            dropped => dropped.Completion.TrySetCanceled());
        var writerCancellation = new CancellationTokenSource();

        lock (_stateLock)
        {
            _port = port;
            _writeQueue = queue;
            _writerCancellation = writerCancellation;
            _writerTask = RunWriterAsync(port, queue, writerCancellation.Token);
        }
    }

    public async Task WriteAsync(byte[] data, CancellationToken cancellationToken = default)
    {
        Channel<WriteRequest>? queue;
        lock (_stateLock)
        {
            queue = _writeQueue;
        }

        if (queue is null || !IsConnected)
        {
            throw new InvalidOperationException("The serial port is not connected.");
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await queue.Writer.WriteAsync(new WriteRequest(data, completion), cancellationToken);
        }
        catch (ChannelClosedException)
        {
            throw new InvalidOperationException("The serial port is not connected.");
        }

        await completion.Task.WaitAsync(cancellationToken);
    }

    public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        SerialPort? port;
        lock (_stateLock)
        {
            port = _port;
        }

        if (port?.IsOpen != true)
        {
            throw new InvalidOperationException("The serial port is not connected.");
        }

        return await port.BaseStream.ReadAsync(buffer, cancellationToken);
    }

    public async Task DisconnectAsync()
    {
        SerialPort? port;
        Channel<WriteRequest>? queue;
        CancellationTokenSource? cancellation;
        Task? writerTask;
        lock (_stateLock)
        {
            port = _port;
            queue = _writeQueue;
            cancellation = _writerCancellation;
            writerTask = _writerTask;
            _port = null;
            _writeQueue = null;
            _writerCancellation = null;
            _writerTask = null;
        }

        queue?.Writer.TryComplete();
        cancellation?.Cancel();
        if (writerTask is not null)
        {
            try
            {
                await writerTask.WaitAsync(TimeSpan.FromSeconds(3));
            }
            catch (TimeoutException)
            {
                System.Diagnostics.Debug.WriteLine("Serial writer did not stop within 3s; continuing disconnect.");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception error)
            {
                System.Diagnostics.Debug.WriteLine($"Serial writer stopped with: {error.Message}");
            }
        }

        cancellation?.Dispose();
        ClosePort(port);
    }

    public ValueTask DisposeAsync() => new(DisconnectAsync());

    private async Task RunWriterAsync(
        SerialPort port,
        Channel<WriteRequest> queue,
        CancellationToken cancellationToken)
    {
        Exception? fatal = null;
        try
        {
            await foreach (var request in queue.Reader.ReadAllAsync(cancellationToken))
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    request.Completion.TrySetCanceled(cancellationToken);
                    break;
                }

                try
                {
                    // IMPORTANT: do not Cancel() an in-flight BaseStream.WriteAsync.
                    // Cancelling Win32 overlapped I/O on many USB-serial drivers leaves
                    // the handle unusable and can tear down the whole process via an
                    // unhandled COM/IO exception. Use synchronous Write which respects
                    // SerialPort.WriteTimeout without aborting the IRP mid-flight.
                    await Task.Run(() =>
                    {
                        port.Write(request.Data, 0, request.Data.Length);
                        port.BaseStream.Flush();
                    }, cancellationToken);

                    request.Completion.TrySetResult();
                    Interlocked.Exchange(ref _consecutiveFailures, 0);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    request.Completion.TrySetCanceled(cancellationToken);
                    break;
                }
                catch (Exception error)
                {
                    // Soft-fail: cancel only this awaiter (mouse pump treats it as a
                    // dropped packet). Do NOT SetException — that used to escalate into
                    // InputForwarder.Faulted and force a full disconnect every few minutes.
                    request.Completion.TrySetCanceled();
                    var streak = Interlocked.Increment(ref _consecutiveFailures);
                    System.Diagnostics.Debug.WriteLine(
                        $"Serial write soft-fail #{streak}: {error.GetType().Name}: {error.Message}");

                    if (streak >= ConsecutiveFailureLimit || !port.IsOpen)
                    {
                        fatal = error;
                        break;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            fatal = error;
        }
        finally
        {
            queue.Writer.TryComplete();
            while (queue.Reader.TryRead(out var pending))
            {
                pending.Completion.TrySetCanceled();
            }

            if (fatal is not null)
            {
                RaiseFaultAndTeardown(port, fatal);
            }
        }
    }

    private void RaiseFaultAndTeardown(SerialPort port, Exception error)
    {
        if (Interlocked.Exchange(ref _faulted, 1) != 0)
        {
            return;
        }

        lock (_stateLock)
        {
            if (ReferenceEquals(_port, port))
            {
                _port = null;
                _writeQueue = null;
            }
        }

        ClosePort(port);

        try
        {
            Faulted?.Invoke(this, error);
        }
        catch (Exception handlerError)
        {
            System.Diagnostics.Debug.WriteLine($"Serial Faulted handler threw: {handlerError.Message}");
        }
    }

    private static void ClosePort(SerialPort? port)
    {
        if (port is null)
        {
            return;
        }

        try
        {
            if (port.IsOpen)
            {
                port.Close();
            }
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to close the serial port: {error.Message}");
        }

        try
        {
            port.Dispose();
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to dispose the serial port: {error.Message}");
        }
    }
}
