using NanoKvmUsb.Core.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace NanoKvmUsb.App.Controls;

public sealed record VirtualKeyPressedEventArgs(byte Modifiers, byte Usage);

/// <summary>
/// On-screen US keyboard (75% layout plus media keys). Modifier keys latch
/// until the next regular key, mirroring the web client's virtual keyboard;
/// re-tapping a latched modifier sends the modifiers alone.
/// </summary>
public sealed partial class VirtualKeyboardView : UserControl
{
    private sealed record KeyDef(string Label, byte Usage, byte Modifier = 0, double Width = 1);

    private const double UnitWidth = 34;

    private static readonly KeyDef[][] Layout =
    [
        [
            new("Esc", 0x29), new("F1", 0x3A), new("F2", 0x3B), new("F3", 0x3C), new("F4", 0x3D),
            new("F5", 0x3E), new("F6", 0x3F), new("F7", 0x40), new("F8", 0x41), new("F9", 0x42),
            new("F10", 0x43), new("F11", 0x44), new("F12", 0x45),
            new("PrtSc", 0x46, Width: 1.2), new("ScrLk", 0x47, Width: 1.2), new("Pause", 0x48, Width: 1.2),
        ],
        [
            new("`", 0x35), new("1", 0x1E), new("2", 0x1F), new("3", 0x20), new("4", 0x21),
            new("5", 0x22), new("6", 0x23), new("7", 0x24), new("8", 0x25), new("9", 0x26),
            new("0", 0x27), new("-", 0x2D), new("=", 0x2E), new("Back", 0x2A, Width: 2),
            new("Ins", 0x49, Width: 1.2), new("Home", 0x4A, Width: 1.2), new("PgUp", 0x4B, Width: 1.2),
        ],
        [
            new("Tab", 0x2B, Width: 1.5), new("Q", 0x14), new("W", 0x1A), new("E", 0x08), new("R", 0x15),
            new("T", 0x17), new("Y", 0x1C), new("U", 0x18), new("I", 0x0C), new("O", 0x12),
            new("P", 0x13), new("[", 0x2F), new("]", 0x30), new("\\", 0x31, Width: 1.5),
            new("Del", 0x4C, Width: 1.2), new("End", 0x4D, Width: 1.2), new("PgDn", 0x4E, Width: 1.2),
        ],
        [
            new("Caps", 0x39, Width: 1.75), new("A", 0x04), new("S", 0x16), new("D", 0x07), new("F", 0x09),
            new("G", 0x0A), new("H", 0x0B), new("J", 0x0D), new("K", 0x0E), new("L", 0x0F),
            new(";", 0x33), new("'", 0x34), new("Enter", 0x28, Width: 2.25),
            new("Mute", 0x7F, Width: 1.2), new("Vol-", 0x81, Width: 1.2), new("Vol+", 0x80, Width: 1.2),
        ],
        [
            new("Shift", 0, WindowsScanCodeMap.LeftShift, 2.25), new("Z", 0x1D), new("X", 0x1B),
            new("C", 0x06), new("V", 0x19), new("B", 0x05), new("N", 0x11), new("M", 0x10),
            new(",", 0x36), new(".", 0x37), new("/", 0x38),
            new("Shift", 0, WindowsScanCodeMap.RightShift, 2.15), new("↑", 0x52, Width: 1.2),
        ],
        [
            new("Ctrl", 0, WindowsScanCodeMap.LeftControl, 1.25), new("Win", 0, WindowsScanCodeMap.LeftWindows, 1.25),
            new("Alt", 0, WindowsScanCodeMap.LeftAlt, 1.25), new("Space", 0x2C, Width: 6.25),
            new("Alt", 0, WindowsScanCodeMap.RightAlt, 1.25), new("Win", 0, WindowsScanCodeMap.RightWindows, 1.25),
            new("Menu", 0x65, Width: 1.25), new("Ctrl", 0, WindowsScanCodeMap.RightControl, 1.25),
            new("←", 0x50, Width: 1.2), new("↓", 0x51, Width: 1.2), new("→", 0x4F, Width: 1.2),
        ],
    ];

    private readonly List<ToggleButton> _modifierButtons = [];
    private bool _clearingModifiers;

    public event EventHandler<VirtualKeyPressedEventArgs>? KeyActivated;

    public VirtualKeyboardView()
    {
        var rows = new StackPanel { Spacing = 2 };
        foreach (var rowDefinition in Layout)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            foreach (var key in rowDefinition)
            {
                row.Children.Add(CreateKeyButton(key));
            }

            rows.Children.Add(row);
        }

        Content = rows;
    }

    private FrameworkElement CreateKeyButton(KeyDef key)
    {
        if (key.Modifier != 0)
        {
            var toggle = new ToggleButton
            {
                Content = key.Label,
                Tag = key,
                MinWidth = key.Width * UnitWidth,
                Height = UnitWidth,
                Padding = new Thickness(2, 0, 2, 0),
                FontSize = 11,
            };
            toggle.Click += ModifierButton_Click;
            _modifierButtons.Add(toggle);
            return toggle;
        }

        var button = new Button
        {
            Content = key.Label,
            Tag = key,
            MinWidth = key.Width * UnitWidth,
            Height = UnitWidth,
            Padding = new Thickness(2, 0, 2, 0),
            FontSize = 11,
        };
        button.Click += KeyButton_Click;
        return button;
    }

    private void KeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: KeyDef key })
        {
            return;
        }

        KeyActivated?.Invoke(this, new VirtualKeyPressedEventArgs(LatchedModifiers(), key.Usage));
        ClearModifiers();
    }

    private void ModifierButton_Click(object sender, RoutedEventArgs e)
    {
        if (_clearingModifiers || sender is not ToggleButton toggle)
        {
            return;
        }

        // Re-tapping a latched modifier sends the latched modifiers alone
        // (e.g. a lone Win-key tap to open the Start menu on the target).
        if (toggle.IsChecked != true && toggle.Tag is KeyDef key)
        {
            var modifiers = (byte)(LatchedModifiers() | key.Modifier);
            KeyActivated?.Invoke(this, new VirtualKeyPressedEventArgs(modifiers, 0));
            ClearModifiers();
        }
    }

    private byte LatchedModifiers()
    {
        byte modifiers = 0;
        foreach (var toggle in _modifierButtons)
        {
            if (toggle.IsChecked == true && toggle.Tag is KeyDef key)
            {
                modifiers |= key.Modifier;
            }
        }

        return modifiers;
    }

    private void ClearModifiers()
    {
        _clearingModifiers = true;
        foreach (var toggle in _modifierButtons)
        {
            toggle.IsChecked = false;
        }

        _clearingModifiers = false;
    }
}
