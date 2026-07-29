using NanoKvmUsb.Core.Input;

namespace NanoKvmUsb.Core.Tests;

public sealed class InputReportTests
{
    [Fact]
    public void KeyboardReport_TracksModifiersAndKeys()
    {
        var keyboard = new HidKeyboardReport();

        keyboard.Press(0, WindowsScanCodeMap.LeftControl);
        var report = keyboard.Press(0x04);

        Assert.Equal(new byte[] { 0x01, 0, 0x04, 0, 0, 0, 0, 0 }, report);
        Assert.All(keyboard.Reset(), value => Assert.Equal(0, value));
    }

    [Fact]
    public void RelativeMouse_ClampsSignedDeltas()
    {
        var report = HidMouseReport.Relative(MouseButtons.Left, 500, -500, -1);

        Assert.Equal(new byte[] { 0x01, 0x01, 0x7F, 0x81, 0xFF }, report);
    }

    [Fact]
    public void AbsoluteMouse_UsesTheDeviceCoordinateRange()
    {
        var report = HidMouseReport.Absolute(MouseButtons.Right, 0.5, 1.0);

        Assert.Equal(new byte[] { 0x02, 0x02, 0x00, 0x08, 0x00, 0x10, 0x00 }, report);
    }
}
