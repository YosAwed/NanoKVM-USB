using NanoKvmUsb.Core.Input;

namespace NanoKvmUsb.App.Services;

public sealed record KeyboardShortcut(string Name, IReadOnlyList<HidKey> Keys)
{
    public override string ToString() => Name;
}

/// <summary>
/// Sends clipboard text and predefined shortcuts as sequences of boot-protocol
/// keyboard reports, mirroring the paste and shortcut features of the web client.
/// </summary>
public static class KeyboardMacroSender
{
    /// <summary>Delay between press and release when typing text (web client: 50 ms).</summary>
    public static readonly TimeSpan TypeDelay = TimeSpan.FromMilliseconds(50);

    public static readonly IReadOnlyList<KeyboardShortcut> Shortcuts =
    [
        new("Ctrl + Alt + Del", [
            new HidKey(0, WindowsScanCodeMap.LeftControl),
            new HidKey(0, WindowsScanCodeMap.LeftAlt),
            new HidKey(0x4C),
        ]),
        new("Win + Tab", [
            new HidKey(0, WindowsScanCodeMap.LeftWindows),
            new HidKey(0x2B),
        ]),
        new("Alt + Tab", [
            new HidKey(0, WindowsScanCodeMap.LeftAlt),
            new HidKey(0x2B),
        ]),
        new("Win + D", [
            new HidKey(0, WindowsScanCodeMap.LeftWindows),
            new HidKey(0x07),
        ]),
        new("Win + L", [
            new HidKey(0, WindowsScanCodeMap.LeftWindows),
            new HidKey(0x0F),
        ]),
    ];

    /// <summary>
    /// Types <paramref name="text"/> on the target. Characters without a US
    /// QWERTY mapping are skipped. Returns the number of characters sent.
    /// </summary>
    public static async Task<int> SendTextAsync(
        NanoKvmDeviceService device,
        string text,
        CancellationToken cancellationToken = default)
    {
        var idleReport = new byte[8];
        var sent = 0;
        var previous = '\0';
        foreach (var character in text)
        {
            // Treat CRLF as a single Enter: the CR already produced one.
            var skipLineFeed = character == '\n' && previous == '\r';
            previous = character;
            if (skipLineFeed)
            {
                continue;
            }

            var mapped = character == '\r' ? '\n' : character;
            if (!AsciiKeyMap.TryGet(mapped, out var key))
            {
                continue;
            }

            var press = new byte[8];
            press[0] = key.ModifierMask;
            press[2] = key.Usage;
            await device.SendKeyboardAsync(press, cancellationToken);
            await Task.Delay(TypeDelay, cancellationToken);
            await device.SendKeyboardAsync(idleReport, cancellationToken);
            sent++;
        }

        return sent;
    }

    /// <summary>
    /// Presses the shortcut keys one after another (building up the report as
    /// the web client does) and then releases everything.
    /// </summary>
    public static async Task SendShortcutAsync(
        NanoKvmDeviceService device,
        KeyboardShortcut shortcut,
        CancellationToken cancellationToken = default)
    {
        var report = new HidKeyboardReport();
        foreach (var key in shortcut.Keys)
        {
            await device.SendKeyboardAsync(report.Press(key.Usage, key.ModifierMask), cancellationToken);
            await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken);
        }

        await device.SendKeyboardAsync(report.Reset(), cancellationToken);
    }
}
