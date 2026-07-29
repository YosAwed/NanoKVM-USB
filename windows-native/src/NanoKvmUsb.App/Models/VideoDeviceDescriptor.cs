namespace NanoKvmUsb.App.Models;

public sealed record VideoDeviceDescriptor(string Id, string Name, Guid ContainerId = default)
{
    public override string ToString() => Name;
}

public sealed record AudioDeviceDescriptor(string Id, string Name, Guid ContainerId = default)
{
    public override string ToString() => Name;
}

public sealed record SerialPortDescriptor(string PortName, string Name, Guid ContainerId = default, string Id = "")
{
    public string DisplayName =>
        string.IsNullOrEmpty(Name) || string.Equals(Name, PortName, StringComparison.OrdinalIgnoreCase)
            ? PortName
            : $"{PortName} ({Name})";

    public override string ToString() => DisplayName;
}

public sealed record VideoFormatDescriptor(uint Width, uint Height, double FramesPerSecond, string Subtype)
{
    public string DisplayName => $"{Width} × {Height} @ {FramesPerSecond:0.##} fps ({Subtype})";
    public override string ToString() => DisplayName;
}
