namespace NanoKvmUsb.Core.Input;

/// <summary>
/// Maps printable ASCII characters to USB HID keyboard usages assuming a US
/// (QWERTY) layout on the target machine, mirroring the clipboard-paste
/// behaviour of the web client.
/// </summary>
public static class AsciiKeyMap
{
    private const byte Shift = WindowsScanCodeMap.LeftShift;

    public static bool TryGet(char character, out HidKey key)
    {
        switch (character)
        {
            case >= 'a' and <= 'z':
                key = new HidKey((byte)(0x04 + (character - 'a')));
                return true;
            case >= 'A' and <= 'Z':
                key = new HidKey((byte)(0x04 + (character - 'A')), Shift);
                return true;
            case >= '1' and <= '9':
                key = new HidKey((byte)(0x1E + (character - '1')));
                return true;
            case '0':
                key = new HidKey(0x27);
                return true;
            case '\n':
                key = new HidKey(0x28);
                return true;
            case '\t':
                key = new HidKey(0x2B);
                return true;
            case ' ':
                key = new HidKey(0x2C);
                return true;
        }

        (byte Usage, byte Modifier) mapped = character switch
        {
            '!' => (0x1E, Shift), '@' => (0x1F, Shift), '#' => (0x20, Shift),
            '$' => (0x21, Shift), '%' => (0x22, Shift), '^' => (0x23, Shift),
            '&' => (0x24, Shift), '*' => (0x25, Shift), '(' => (0x26, Shift),
            ')' => (0x27, Shift),
            '-' => (0x2D, 0), '_' => (0x2D, Shift),
            '=' => (0x2E, 0), '+' => (0x2E, Shift),
            '[' => (0x2F, 0), '{' => (0x2F, Shift),
            ']' => (0x30, 0), '}' => (0x30, Shift),
            '\\' => (0x31, 0), '|' => (0x31, Shift),
            ';' => (0x33, 0), ':' => (0x33, Shift),
            '\'' => (0x34, 0), '"' => (0x34, Shift),
            '`' => (0x35, 0), '~' => (0x35, Shift),
            ',' => (0x36, 0), '<' => (0x36, Shift),
            '.' => (0x37, 0), '>' => (0x37, Shift),
            '/' => (0x38, 0), '?' => (0x38, Shift),
            _ => (0, 0),
        };

        key = new HidKey(mapped.Usage, mapped.Modifier);
        return mapped.Usage != 0;
    }
}
