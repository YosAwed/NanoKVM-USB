using NanoKvmUsb.Core.Input;

namespace NanoKvmUsb.App.Services;

/// <summary>
/// Sends a small relative mouse wiggle to the target when no input has been
/// forwarded for a while, matching the web client (15 s idle threshold,
/// checked every 3 s, +10/+10 followed by -10/-10).
/// </summary>
public sealed class MouseJiggler : IAsyncDisposable
{
    private static readonly TimeSpan IdleThreshold = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(3);

    private readonly NanoKvmDeviceService _device;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Task _loop;
    private long _lastActivityTicks = Environment.TickCount64;

    public MouseJiggler(NanoKvmDeviceService device)
    {
        _device = device;
        _loop = RunAsync(_cancellation.Token);
    }

    public bool IsEnabled { get; set; }

    public void NotifyActivity() => Interlocked.Exchange(ref _lastActivityTicks, Environment.TickCount64);

    public async ValueTask DisposeAsync()
    {
        _cancellation.Cancel();
        try
        {
            await _loop;
        }
        catch (OperationCanceledException)
        {
        }

        _cancellation.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(CheckInterval);
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            if (!IsEnabled || !_device.IsConnected)
            {
                continue;
            }

            var idle = Environment.TickCount64 - Interlocked.Read(ref _lastActivityTicks);
            if (idle < IdleThreshold.TotalMilliseconds)
            {
                continue;
            }

            try
            {
                await _device.SendMouseAsync(HidMouseReport.Relative(MouseButtons.None, 10, 10), cancellationToken);
                await _device.SendMouseAsync(HidMouseReport.Relative(MouseButtons.None, -10, -10), cancellationToken);
                NotifyActivity();
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                System.Diagnostics.Debug.WriteLine($"Mouse jiggler failed: {error.Message}");
            }
        }
    }
}
