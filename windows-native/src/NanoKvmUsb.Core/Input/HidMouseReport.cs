namespace NanoKvmUsb.Core.Input;

[Flags]
public enum MouseButtons : byte
{
    None = 0,
    Left = 1 << 0,
    Right = 1 << 1,
    Middle = 1 << 2,
    Back = 1 << 3,
    Forward = 1 << 4,
}

public static class HidMouseReport
{
    public const int MaximumAbsoluteCoordinate = 4096;

    public static byte[] Relative(MouseButtons buttons, int deltaX, int deltaY, int wheel = 0) =>
    [
        0x01,
        (byte)buttons,
        ToSignedByte(deltaX),
        ToSignedByte(deltaY),
        ToSignedByte(wheel),
    ];

    public static byte[] Absolute(MouseButtons buttons, double x, double y, int wheel = 0)
    {
        var xValue = ToAbsoluteCoordinate(x);
        var yValue = ToAbsoluteCoordinate(y);
        return
        [
            0x02,
            (byte)buttons,
            unchecked((byte)xValue),
            unchecked((byte)(xValue >> 8)),
            unchecked((byte)yValue),
            unchecked((byte)(yValue >> 8)),
            ToSignedByte(wheel),
        ];
    }

    private static ushort ToAbsoluteCoordinate(double value) =>
        checked((ushort)Math.Floor(Math.Clamp(value, 0, 1) * MaximumAbsoluteCoordinate));

    private static byte ToSignedByte(int value) => unchecked((byte)Math.Clamp(value, -127, 127));
}
