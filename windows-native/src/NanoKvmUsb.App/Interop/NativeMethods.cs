using System.Runtime.InteropServices;

namespace NanoKvmUsb.App.Interop;

internal static partial class NativeMethods
{
    internal const int WindowLongPointerWindowProcedure = -4;
    internal const uint WindowMessageInput = 0x00FF;
    internal const uint RawInputCommandInput = 0x10000003;
    internal const uint RawInputTypeMouse = 0;
    internal const uint RawInputTypeKeyboard = 1;
    internal const uint RawInputDeviceRemove = 0x00000001;
    /// <summary>Receive input even when the window is not focused.</summary>
    internal const uint RawInputDeviceInputSink = 0x00000100;
    internal const int VirtualKeyControl = 0x11;
    internal const int VirtualKeyMenu = 0x12;
    internal const int VirtualKeyF12 = 0x7B;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RegisterRawInputDevices(
        [In] RawInputDevice[] devices,
        uint deviceCount,
        uint structureSize);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint GetRawInputData(
        nint rawInput,
        uint command,
        nint data,
        ref uint size,
        uint headerSize);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static partial nint SetWindowLongPointer64(nint window, int index, nint value);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static partial int SetWindowLongPointer32(nint window, int index, int value);

    [LibraryImport("user32.dll", EntryPoint = "CallWindowProcW")]
    internal static partial nint CallWindowProcedure(
        nint previousWindowProcedure,
        nint window,
        uint message,
        nint wParam,
        nint lParam);

    internal static nint SetWindowLongPointer(nint window, int index, nint value) =>
        nint.Size == 8
            ? SetWindowLongPointer64(window, index, value)
            : SetWindowLongPointer32(window, index, value.ToInt32());

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ClientToScreen(nint window, ref NativePoint point);

    [LibraryImport("user32.dll", EntryPoint = "ClipCursor", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ClipCursor(ref NativeRect rect);

    [LibraryImport("user32.dll", EntryPoint = "ClipCursor", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ClipCursor(nint rect);

    internal static bool ReleaseCursorClip() => ClipCursor(nint.Zero);

    [LibraryImport("user32.dll", EntryPoint = "GetClipCursor", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetClipCursor(out NativeRect rect);

    [LibraryImport("user32.dll")]
    internal static partial int ShowCursor([MarshalAs(UnmanagedType.Bool)] bool show);

    [LibraryImport("user32.dll")]
    internal static partial short GetAsyncKeyState(int virtualKey);

    /// <summary>Force the cursor visible even if ShowCursor was called unevenly.</summary>
    internal static void EnsureCursorVisible()
    {
        // ShowCursor maintains a display counter; keep incrementing until it is >= 0.
        for (var i = 0; i < 16 && ShowCursor(true) < 0; i++)
        {
        }
    }

    internal static bool IsReleaseHotkeyDown() =>
        (GetAsyncKeyState(VirtualKeyControl) & 0x8000) != 0 &&
        (GetAsyncKeyState(VirtualKeyMenu) & 0x8000) != 0 &&
        (GetAsyncKeyState(VirtualKeyF12) & 0x8000) != 0;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativePoint
{
    internal int X;
    internal int Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeRect
{
    internal int Left;
    internal int Top;
    internal int Right;
    internal int Bottom;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RawInputDevice
{
    internal ushort UsagePage;
    internal ushort Usage;
    internal uint Flags;
    internal nint TargetWindow;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RawInputHeader
{
    internal uint Type;
    internal uint Size;
    internal nint Device;
    internal nint WParam;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RawKeyboard
{
    internal ushort MakeCode;
    internal ushort Flags;
    internal ushort Reserved;
    internal ushort VirtualKey;
    internal uint Message;
    internal uint ExtraInformation;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RawMouse
{
    internal ushort Flags;
    internal ushort Reserved;
    internal ushort ButtonFlags;
    internal ushort ButtonData;
    internal uint RawButtons;
    internal int LastX;
    internal int LastY;
    internal uint ExtraInformation;
}
