using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace NanoKvmUsb.App;

public partial class App
{
    private void InitializeComponent()
    {
    }
}

public sealed partial class MainWindow
{
    private readonly TitleBar AppTitleBar = new();
    private readonly Frame RootFrame = new();

    private void InitializeComponent()
    {
    }
}

public sealed partial class MainPage
{
    private readonly ComboBox VideoDeviceBox = new();
    private readonly ComboBox VideoFormatBox = new();
    private readonly ComboBox SerialPortBox = new();
    private readonly Button RefreshButton = new();
    private readonly Button ConnectButton = new();
    private readonly ToggleButton ForwardInputButton = new();
    private readonly InfoBar StatusInfoBar = new();
    private readonly MediaPlayerElement VideoPreview = new();
    private readonly StackPanel PreviewPlaceholder = new();
    private readonly RadioButton AbsoluteModeButton = new();
    private readonly RadioButton RelativeModeButton = new();
    private readonly Border InputSurface = new();
    private readonly ToggleButton AudioMuteButton = new();
    private readonly Button PasteButton = new();
    private readonly DropDownButton ShortcutButton = new();
    private readonly ToggleButton JigglerButton = new();
    private readonly ToggleButton RecordButton = new();
    private readonly ComboBox RotationBox = new();
    private readonly ComboBox ScaleBox = new();
    private readonly TextBlock MouseHintText = new();
    private readonly ScaleTransform PreviewScaleTransform = new();
    private readonly ToggleButton VirtualKeyboardButton = new();
    private readonly DropDownButton SettingsButton = new();
    private readonly ComboBox LanguageBox = new();
    private readonly ComboBox ScrollDirectionBox = new();
    private readonly ComboBox ScrollIntervalBox = new();
    private readonly ComboBox BaudRateBox = new();
    private readonly Button CheckUpdateButton = new();
    private readonly TextBlock PreviewPlaceholderText = new();
    private readonly NanoKvmUsb.App.Controls.VirtualKeyboardView VirtualKeyboard = new();

    private void InitializeComponent()
    {
    }
}
