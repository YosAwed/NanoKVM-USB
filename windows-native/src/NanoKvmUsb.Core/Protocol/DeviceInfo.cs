namespace NanoKvmUsb.Core.Protocol;

public sealed record DeviceInfo(
    string ChipVersion,
    bool IsTargetConnected,
    bool NumLock,
    bool CapsLock,
    bool ScrollLock)
{
    public static DeviceInfo Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 3 || data[0] < (byte)'0')
        {
            throw new InvalidDataException("The NanoKVM GET_INFO response is invalid.");
        }

        var version = 1.0 + (data[0] - (byte)'0') / 10.0;
        var locks = data[2];
        return new DeviceInfo(
            $"V{version:F1}",
            data[1] != 0,
            (locks & 0b001) != 0,
            (locks & 0b010) != 0,
            (locks & 0b100) != 0);
    }
}
