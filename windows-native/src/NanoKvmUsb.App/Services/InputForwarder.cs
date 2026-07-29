using NanoKvmUsb.Core.Input;

namespace NanoKvmUsb.App.Services;

public sealed class InputForwarder : IAsyncDisposable
{
    private const ushort LeftDown = 0x0001;
    private const ushort LeftUp = 0x0002;
    private const ushort RightDown = 0x0004;
    private const ushort RightUp = 0x0008;
    private const ushort MiddleDown = 0x0010;
    private const ushort MiddleUp = 0x0020;
    private const ushort BackDown = 0x0040;
    private const ushort BackUp = 0x0080;
    private const ushort ForwardDown = 0x0100;
    private const ushort ForwardUp = 0x0200;

    private readonly Lock _stateLock = new();
    private readonly RawInputService _rawInput;
    private readonly NanoKvmDeviceService _device;
    private readonly HidKeyboardReport _keyboard = new();
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Task _mousePump;
    private MouseButtons _buttons;
    private MouseButtons _lastSentButtons;
    private int _deltaX;
    private int _deltaY;
    private int _wheel;
    private long _lastWheelFlush;
    private bool _mouseDirty;
    private MouseButtons _absoluteButtons;
    private double _absoluteX = 0.5;
    private double _absoluteY = 0.5;
    private int _absoluteWheel;
    private bool _absoluteDirty;

    public InputForwarder(RawInputService rawInput, NanoKvmDeviceService device)
    {
        _rawInput = rawInput;
        _device = device;
        _rawInput.KeyboardInput += OnKeyboardInput;
        _rawInput.MouseInput += OnMouseInput;
        _mousePump = RunMousePumpAsync(_cancellation.Token);
    }

    private const byte HidUsageF12 = 0x45;
    private const byte AnyControl = WindowsScanCodeMap.LeftControl | WindowsScanCodeMap.RightControl;
    private const byte AnyAlt = WindowsScanCodeMap.LeftAlt | WindowsScanCodeMap.RightAlt;

    public bool IsEnabled { get; set; }
    public bool ForwardRelativeMouse { get; set; } = true;
    public bool RelativeMouseActive { get; set; }

    /// <summary>1 = wheel up scrolls up on the target, -1 = inverted.</summary>
    public int ScrollDirection { get; set; } = 1;

    /// <summary>Minimum interval between forwarded wheel ticks (0 = no throttle).</summary>
    public int WheelIntervalMs { get; set; }

    public event EventHandler<Exception>? Faulted;

    /// <summary>Raised when the user presses Ctrl+Alt+F12 to leave relative-mouse capture.</summary>
    public event EventHandler? CaptureReleaseRequested;

    /// <summary>Raised whenever input is forwarded; used to reset the mouse-jiggler idle timer.</summary>
    public event EventHandler? Activity;

    public void QueueAbsoluteMouse(double x, double y, MouseButtons buttons, int wheel = 0)
    {
        if (!IsEnabled || ForwardRelativeMouse || !_device.IsConnected)
        {
            return;
        }

        lock (_stateLock)
        {
            _absoluteX = Math.Clamp(x, 0, 1);
            _absoluteY = Math.Clamp(y, 0, 1);
            _absoluteButtons = buttons;
            _absoluteWheel += wheel * ScrollDirection;
            _absoluteDirty = true;
        }

        Activity?.Invoke(this, EventArgs.Empty);
    }

    public async Task ReleaseAllAsync()
    {
        byte[] keyboard;
        lock (_stateLock)
        {
            keyboard = _keyboard.Reset();
        }

        if (_device.IsConnected)
        {
            await _device.SendKeyboardAsync(keyboard);
        }

        await ReleaseMouseAsync();
    }

    public async Task ReleaseMouseAsync()
    {
        lock (_stateLock)
        {
            _buttons = MouseButtons.None;
            _lastSentButtons = MouseButtons.None;
            _deltaX = 0;
            _deltaY = 0;
            _wheel = 0;
            _mouseDirty = false;
            _absoluteButtons = MouseButtons.None;
            _absoluteWheel = 0;
            _absoluteDirty = false;
        }

        if (_device.IsConnected)
        {
            await _device.SendMouseAsync(HidMouseReport.Relative(MouseButtons.None, 0, 0));
            await _device.SendMouseAsync(HidMouseReport.Absolute(MouseButtons.None, 0.5, 0.5));
        }
    }

    public async ValueTask DisposeAsync()
    {
        IsEnabled = false;
        _rawInput.KeyboardInput -= OnKeyboardInput;
        _rawInput.MouseInput -= OnMouseInput;
        _cancellation.Cancel();
        try
        {
            await _mousePump;
        }
        catch (OperationCanceledException)
        {
        }

        _cancellation.Dispose();
    }

    private void OnKeyboardInput(object? sender, RawKeyboardEventArgs args)
    {
        if (!WindowsScanCodeMap.TryGet(args.MakeCode, args.Extended, out var key))
        {
            return;
        }

        byte[]? report = null;
        var releaseRequested = false;
        lock (_stateLock)
        {
            // Always track modifiers so the release hotkey works even after the
            // serial link has already failed (IsConnected == false).
            if (!args.Released && key.Usage == HidUsageF12 &&
                (_keyboard.Modifiers & AnyControl) != 0 && (_keyboard.Modifiers & AnyAlt) != 0)
            {
                report = _keyboard.Reset();
                releaseRequested = true;
            }
            else if (IsEnabled && _device.IsConnected)
            {
                report = args.Released
                    ? _keyboard.Release(key.Usage, key.ModifierMask)
                    : _keyboard.Press(key.Usage, key.ModifierMask);
            }
            else
            {
                // Keep modifier state in sync for the hotkey even while idle.
                _ = args.Released
                    ? _keyboard.Release(key.Usage, key.ModifierMask)
                    : _keyboard.Press(key.Usage, key.ModifierMask);
            }
        }

        if (report is not null && IsEnabled && _device.IsConnected)
        {
            _ = SendKeyboardSafelyAsync(report);
            Activity?.Invoke(this, EventArgs.Empty);
        }

        if (releaseRequested)
        {
            CaptureReleaseRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnMouseInput(object? sender, RawMouseEventArgs args)
    {
        if (!IsEnabled || !ForwardRelativeMouse || !RelativeMouseActive || !_device.IsConnected)
        {
            return;
        }

        lock (_stateLock)
        {
            _deltaX += args.DeltaX;
            _deltaY += args.DeltaY;
            _wheel += args.WheelDelta == 0 ? 0 : Math.Sign(args.WheelDelta) * ScrollDirection;
            ApplyButtonFlags(args.ButtonFlags);
            _mouseDirty |= args.DeltaX != 0 || args.DeltaY != 0 ||
                           args.WheelDelta != 0 || args.ButtonFlags != 0;
        }

        Activity?.Invoke(this, EventArgs.Empty);
    }

    private async Task RunMousePumpAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(4));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            byte[]? report = null;
            lock (_stateLock)
            {
                var now = Environment.TickCount64;
                if (_mouseDirty && IsEnabled && ForwardRelativeMouse && RelativeMouseActive && _device.IsConnected)
                {
                    var x = Math.Clamp(_deltaX, -127, 127);
                    var y = Math.Clamp(_deltaY, -127, 127);
                    var wheel = TakeWheel(ref _wheel, now);
                    _deltaX -= x;
                    _deltaY -= y;
                    var buttonsChanged = _buttons != _lastSentButtons;
                    if (x != 0 || y != 0 || wheel != 0 || buttonsChanged)
                    {
                        report = HidMouseReport.Relative(_buttons, x, y, wheel);
                        _lastSentButtons = _buttons;
                    }

                    _mouseDirty = _deltaX != 0 || _deltaY != 0 || _wheel != 0;
                }
                else if (_absoluteDirty && IsEnabled && !ForwardRelativeMouse && _device.IsConnected)
                {
                    var wheel = TakeWheel(ref _absoluteWheel, now);
                    report = HidMouseReport.Absolute(
                        _absoluteButtons,
                        _absoluteX,
                        _absoluteY,
                        wheel);
                    _absoluteDirty = _absoluteWheel != 0;
                }
            }

            if (report is not null)
            {
                try
                {
                    await _device.SendMouseAsync(report, cancellationToken);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // Dropped packet (queue overflow or soft serial stall).
                }
                catch (InvalidOperationException)
                {
                    // Link already closed; Device.Faulted / IsConnected handles recovery.
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    // Only escalate when the transport is still claiming to be up.
                    if (_device.IsConnected)
                    {
                        Faulted?.Invoke(this, error);
                    }
                }
            }
        }
    }

    private int TakeWheel(ref int accumulated, long now)
    {
        if (accumulated == 0 || now - _lastWheelFlush < WheelIntervalMs)
        {
            return 0;
        }

        var wheel = Math.Clamp(accumulated, -127, 127);
        accumulated -= wheel;
        _lastWheelFlush = now;
        return wheel;
    }

    private async Task SendKeyboardSafelyAsync(byte[] report)
    {
        try
        {
            await _device.SendKeyboardAsync(report, _cancellation.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (InvalidOperationException)
        {
        }
        catch (Exception error)
        {
            if (_device.IsConnected)
            {
                Faulted?.Invoke(this, error);
            }
        }
    }

    private void ApplyButtonFlags(ushort flags)
    {
        if ((flags & LeftDown) != 0) _buttons |= MouseButtons.Left;
        if ((flags & LeftUp) != 0) _buttons &= ~MouseButtons.Left;
        if ((flags & RightDown) != 0) _buttons |= MouseButtons.Right;
        if ((flags & RightUp) != 0) _buttons &= ~MouseButtons.Right;
        if ((flags & MiddleDown) != 0) _buttons |= MouseButtons.Middle;
        if ((flags & MiddleUp) != 0) _buttons &= ~MouseButtons.Middle;
        if ((flags & BackDown) != 0) _buttons |= MouseButtons.Back;
        if ((flags & BackUp) != 0) _buttons &= ~MouseButtons.Back;
        if ((flags & ForwardDown) != 0) _buttons |= MouseButtons.Forward;
        if ((flags & ForwardUp) != 0) _buttons &= ~MouseButtons.Forward;
    }
}
