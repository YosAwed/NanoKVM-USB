using NanoKvmUsb.App.Models;
using Windows.Devices.Enumeration;

namespace NanoKvmUsb.App.Services;

public sealed record DeviceInventory(
    IReadOnlyList<VideoDeviceDescriptor> VideoDevices,
    IReadOnlyList<AudioDeviceDescriptor> AudioDevices,
    IReadOnlyList<SerialPortDescriptor> SerialPorts)
{
    public SerialPortDescriptor? FindPairedPort(VideoDeviceDescriptor video) =>
        video.ContainerId == default
            ? null
            : SerialPorts.FirstOrDefault(port => port.ContainerId == video.ContainerId);

    public AudioDeviceDescriptor? FindPairedAudio(VideoDeviceDescriptor video) =>
        video.ContainerId == default
            ? null
            : AudioDevices.FirstOrDefault(audio => audio.ContainerId == video.ContainerId);
}

/// <summary>
/// Enumerates UVC video devices, UAC audio-capture devices and serial ports
/// together with their USB container IDs. Devices exposed by the same
/// NanoKVM-USB unit share one container ID, which enables automatic pairing
/// (the web client can only match video and audio via <c>groupId</c>).
/// </summary>
public static class DeviceEnumerationService
{
    private const string ContainerIdProperty = "System.Devices.ContainerId";
    private const string PortNameProperty = "System.DeviceInterface.Serial.PortName";

    public static async Task<DeviceInventory> EnumerateAsync()
    {
        var videoTask = DeviceInformation.FindAllAsync(
            Windows.Media.Devices.MediaDevice.GetVideoCaptureSelector(),
            [ContainerIdProperty]).AsTask();
        var audioTask = DeviceInformation.FindAllAsync(
            Windows.Media.Devices.MediaDevice.GetAudioCaptureSelector(),
            [ContainerIdProperty]).AsTask();
        var serialTask = DeviceInformation.FindAllAsync(
            Windows.Devices.SerialCommunication.SerialDevice.GetDeviceSelector(),
            [ContainerIdProperty, PortNameProperty]).AsTask();
        await Task.WhenAll(videoTask, audioTask, serialTask);

        var videoDevices = videoTask.Result
            .Select(device => new VideoDeviceDescriptor(device.Id, device.Name, GetContainerId(device)))
            .OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        var audioDevices = audioTask.Result
            .Select(device => new AudioDeviceDescriptor(device.Id, device.Name, GetContainerId(device)))
            .OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        var serialPorts = new List<SerialPortDescriptor>();
        foreach (var device in serialTask.Result)
        {
            if (device.Properties.TryGetValue(PortNameProperty, out var value) &&
                value is string portName && !string.IsNullOrEmpty(portName))
            {
                serialPorts.Add(new SerialPortDescriptor(portName, device.Name, GetContainerId(device), device.Id));
            }
        }

        // Some drivers only surface their port through the classic Win32 API.
        foreach (var portName in SerialTransport.GetPortNames())
        {
            if (!serialPorts.Any(port => string.Equals(port.PortName, portName, StringComparison.OrdinalIgnoreCase)))
            {
                serialPorts.Add(new SerialPortDescriptor(portName, portName));
            }
        }

        return new DeviceInventory(
            videoDevices,
            audioDevices,
            serialPorts.OrderBy(port => port.PortName, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    private static Guid GetContainerId(DeviceInformation device) =>
        device.Properties.TryGetValue(ContainerIdProperty, out var value) && value is Guid containerId
            ? containerId
            : default;
}
