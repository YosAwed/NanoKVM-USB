namespace NanoKvmUsb.Core.Input;

public sealed class HidKeyboardReport
{
    public const int MaximumSimultaneousKeys = 6;

    private readonly HashSet<byte> _pressedKeys = [];
    private byte _modifiers;

    public byte Modifiers => _modifiers;

    public byte[] Press(byte usage, byte modifierMask = 0)
    {
        _modifiers |= modifierMask;
        if (usage != 0 && _pressedKeys.Count < MaximumSimultaneousKeys)
        {
            _pressedKeys.Add(usage);
        }

        return Build();
    }

    public byte[] Release(byte usage, byte modifierMask = 0)
    {
        _modifiers &= unchecked((byte)~modifierMask);
        if (usage != 0)
        {
            _pressedKeys.Remove(usage);
        }

        return Build();
    }

    public byte[] Reset()
    {
        _modifiers = 0;
        _pressedKeys.Clear();
        return Build();
    }

    public byte[] Build()
    {
        var report = new byte[8];
        report[0] = _modifiers;
        var index = 2;
        foreach (var usage in _pressedKeys.Order())
        {
            if (index >= report.Length)
            {
                break;
            }

            report[index++] = usage;
        }

        return report;
    }
}
