using System.ComponentModel;
using System.Runtime.InteropServices;
using NanoKvmUsb.App.Interop;

namespace NanoKvmUsb.App.Services;

public sealed record RawKeyboardEventArgs(ushort MakeCode, bool Extended, bool Released);
public sealed record RawMouseEventArgs(int DeltaX, int DeltaY, ushort ButtonFlags, short WheelDelta);

public sealed class RawInputService : IDisposable
{
    private const ushort KeyboardBreak = 0x0001;
    private const ushort KeyboardExtended0 = 0x0002;
    private const ushort MouseWheel = 0x0400;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint WindowProcedure(nint window, uint message, nint wParam, nint lParam);

    private readonly nint _window;
    private readonly WindowProcedure _windowProcedure;
    private nint _previousWindowProcedure;
    private bool _disposed;

    public RawInputService(nint window)
    {
        _window = window;
        Register(window);

        _windowProcedure = ProcessWindowMessage;
        var procedurePointer = Marshal.GetFunctionPointerForDelegate(_windowProcedure);
        Marshal.SetLastPInvokeError(0);
        _previousWindowProcedure = NativeMethods.SetWindowLongPointer(
            window,
            NativeMethods.WindowLongPointerWindowProcedure,
            procedurePointer);
        if (_previousWindowProcedure == 0 && Marshal.GetLastPInvokeError() != 0)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Unable to subclass the WinUI window for Raw Input.");
        }
    }

    public event EventHandler<RawKeyboardEventArgs>? KeyboardInput;
    public event EventHandler<RawMouseEventArgs>? MouseInput;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_previousWindowProcedure != 0)
        {
            NativeMethods.SetWindowLongPointer(
                _window,
                NativeMethods.WindowLongPointerWindowProcedure,
                _previousWindowProcedure);
            _previousWindowProcedure = 0;
        }

        var remove = new[]
        {
            new RawInputDevice { UsagePage = 0x01, Usage = 0x02, Flags = NativeMethods.RawInputDeviceRemove },
            new RawInputDevice { UsagePage = 0x01, Usage = 0x06, Flags = NativeMethods.RawInputDeviceRemove },
        };
        NativeMethods.RegisterRawInputDevices(remove, (uint)remove.Length, (uint)Marshal.SizeOf<RawInputDevice>());
        GC.SuppressFinalize(this);
    }

    private static void Register(nint window)
    {
        // INPUTSINK keeps delivering keyboard/mouse while the cursor is clipped
        // or another window briefly takes focus (without it Ctrl+Alt+F12 is lost).
        var devices = new[]
        {
            new RawInputDevice
            {
                UsagePage = 0x01,
                Usage = 0x02,
                Flags = NativeMethods.RawInputDeviceInputSink,
                TargetWindow = window,
            },
            new RawInputDevice
            {
                UsagePage = 0x01,
                Usage = 0x06,
                Flags = NativeMethods.RawInputDeviceInputSink,
                TargetWindow = window,
            },
        };
        if (!NativeMethods.RegisterRawInputDevices(
                devices,
                (uint)devices.Length,
                (uint)Marshal.SizeOf<RawInputDevice>()))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Unable to register keyboard and mouse Raw Input devices.");
        }
    }

    private nint ProcessWindowMessage(nint window, uint message, nint wParam, nint lParam)
    {
        if (message == NativeMethods.WindowMessageInput)
        {
            ProcessRawInput(lParam);
        }

        return NativeMethods.CallWindowProcedure(_previousWindowProcedure, window, message, wParam, lParam);
    }

    private void ProcessRawInput(nint rawInputHandle)
    {
        uint size = 0;
        var headerSize = (uint)Marshal.SizeOf<RawInputHeader>();
        if (NativeMethods.GetRawInputData(
                rawInputHandle,
                NativeMethods.RawInputCommandInput,
                0,
                ref size,
                headerSize) != 0 || size == 0)
        {
            return;
        }

        var buffer = Marshal.AllocHGlobal(checked((int)size));
        try
        {
            if (NativeMethods.GetRawInputData(
                    rawInputHandle,
                    NativeMethods.RawInputCommandInput,
                    buffer,
                    ref size,
                    headerSize) != size)
            {
                return;
            }

            var header = Marshal.PtrToStructure<RawInputHeader>(buffer);
            var data = IntPtr.Add(buffer, checked((int)headerSize));
            if (header.Type == NativeMethods.RawInputTypeKeyboard)
            {
                var keyboard = Marshal.PtrToStructure<RawKeyboard>(data);
                KeyboardInput?.Invoke(this, new RawKeyboardEventArgs(
                    keyboard.MakeCode,
                    (keyboard.Flags & KeyboardExtended0) != 0,
                    (keyboard.Flags & KeyboardBreak) != 0));
            }
            else if (header.Type == NativeMethods.RawInputTypeMouse)
            {
                var mouse = Marshal.PtrToStructure<RawMouse>(data);
                var wheel = (mouse.ButtonFlags & MouseWheel) != 0
                    ? unchecked((short)mouse.ButtonData)
                    : (short)0;
                MouseInput?.Invoke(this, new RawMouseEventArgs(
                    mouse.LastX,
                    mouse.LastY,
                    mouse.ButtonFlags,
                    wheel));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
