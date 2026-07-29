using NanoKvmUsb.Core.Protocol;

namespace NanoKvmUsb.App.Services;

public sealed class NanoKvmDeviceService : IAsyncDisposable
{
    private readonly SerialTransport _transport = new();

    public bool IsConnected => _transport.IsConnected;
    public event EventHandler<Exception>? Faulted
    {
        add => _transport.Faulted += value;
        remove => _transport.Faulted -= value;
    }

    public static IReadOnlyList<string> GetPortNames() => SerialTransport.GetPortNames();

    public Task ConnectAsync(string portName, int baudRate = 57600, CancellationToken cancellationToken = default) =>
        _transport.ConnectAsync(portName, baudRate, cancellationToken);

    public Task DisconnectAsync() => _transport.DisconnectAsync();

    public Task SendKeyboardAsync(byte[] report, CancellationToken cancellationToken = default)
    {
        if (report.Length != 8)
        {
            throw new ArgumentException("A boot-protocol keyboard report must contain 8 bytes.", nameof(report));
        }

        return SendAsync(CommandEvent.SendKeyboardGeneralData, report, cancellationToken);
    }

    public Task SendMouseAsync(byte[] report, CancellationToken cancellationToken = default)
    {
        if (report.Length < 2)
        {
            throw new ArgumentException("A mouse report must include its mode byte.", nameof(report));
        }

        var command = report[0] == 0x01
            ? CommandEvent.SendMouseRelativeData
            : CommandEvent.SendMouseAbsoluteData;
        return SendAsync(command, report, cancellationToken);
    }

    public async Task<DeviceInfo?> TryGetInfoAsync(CancellationToken cancellationToken = default)
    {
        await SendAsync(CommandEvent.GetInfo, [], cancellationToken);
        var buffer = new byte[256];
        var length = 0;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(500));

        try
        {
            // The response may arrive split across several reads, so keep
            // accumulating until a full packet decodes or the timeout expires.
            while (length < buffer.Length)
            {
                var count = await _transport.ReadAsync(buffer.AsMemory(length), timeout.Token);
                if (count == 0)
                {
                    return null;
                }

                length += count;
                if (CommandPacket.TryDecode(buffer.AsSpan(0, length), out var packet, out var consumed))
                {
                    // Firmware answers GET_INFO (0x01) with the high bit set (0x81).
                    if (packet is not null && ((byte)packet.Command & 0x7F) == (byte)CommandEvent.GetInfo)
                    {
                        return DeviceInfo.Parse(packet.Data);
                    }

                    return null;
                }

                // Discard garbage before the packet header (or a frame with a
                // bad checksum) and keep waiting for the remaining bytes.
                if (consumed > 0 && consumed <= length)
                {
                    buffer.AsSpan(consumed, length - consumed).CopyTo(buffer);
                    length -= consumed;
                }
            }

            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    public ValueTask DisposeAsync() => _transport.DisposeAsync();

    private Task SendAsync(CommandEvent command, byte[] data, CancellationToken cancellationToken) =>
        _transport.WriteAsync(new CommandPacket(0, command, data).Encode(), cancellationToken);
}
