using Windows.Devices.Enumeration;

namespace NanoKvmUsb.App.Services;

/// <summary>
/// Watches video-capture and serial device arrivals/removals so the UI can
/// refresh its device lists automatically and react when the connected
/// NanoKVM-USB is unplugged. Events are raised on threadpool threads.
/// </summary>
public sealed class DeviceHotplugWatcher : IDisposable
{
    private readonly DeviceWatcher _videoWatcher;
    private readonly DeviceWatcher _serialWatcher;
    private bool _disposed;

    public event EventHandler? DevicesChanged;
    public event EventHandler<string>? DeviceRemoved;

    public DeviceHotplugWatcher()
    {
        _videoWatcher = CreateWatcher(Windows.Media.Devices.MediaDevice.GetVideoCaptureSelector());
        _serialWatcher = CreateWatcher(Windows.Devices.SerialCommunication.SerialDevice.GetDeviceSelector());
        _videoWatcher.Start();
        _serialWatcher.Start();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopWatcher(_videoWatcher);
        StopWatcher(_serialWatcher);
    }

    private DeviceWatcher CreateWatcher(string selector)
    {
        var watcher = DeviceInformation.CreateWatcher(selector);
        watcher.Added += (_, _) => DevicesChanged?.Invoke(this, EventArgs.Empty);
        watcher.Removed += (_, update) =>
        {
            DeviceRemoved?.Invoke(this, update.Id);
            DevicesChanged?.Invoke(this, EventArgs.Empty);
        };
        // Subscribing to Updated/EnumerationCompleted is required for the
        // watcher to deliver Added/Removed events reliably.
        watcher.Updated += (_, _) => { };
        watcher.EnumerationCompleted += (_, _) => { };
        return watcher;
    }

    private static void StopWatcher(DeviceWatcher watcher)
    {
        try
        {
            if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
            {
                watcher.Stop();
            }
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to stop a device watcher: {error.Message}");
        }
    }
}
