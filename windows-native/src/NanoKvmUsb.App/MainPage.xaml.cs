using System.Globalization;
using NanoKvmUsb.App.Controls;
using NanoKvmUsb.App.Interop;
using NanoKvmUsb.App.Models;
using NanoKvmUsb.App.Services;
using NanoKvmUsb.Core.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage.Pickers;

namespace NanoKvmUsb.App;

public sealed partial class MainPage : Page
{
    private readonly CaptureService _capture = new();
    private readonly NanoKvmDeviceService _device = new();
    private readonly AudioPlaybackService _audio = new();
    private readonly AppSettings _settings = SettingsService.Load();
    private MouseJiggler? _jiggler;
    private RawInputService? _rawInput;
    private InputForwarder? _inputForwarder;
    private DeviceHotplugWatcher? _hotplug;
    private DispatcherQueueTimer? _refreshDebounce;
    private DispatcherQueueTimer? _captureWatchdog;
    private DeviceInventory? _inventory;
    private MouseButtons _absoluteButtons;
    private int _rotationDegrees;
    private string? _connectedVideoId;
    private string? _connectedSerialId;
    private NativeRect _clipRect;
    private bool _connected;
    private bool _changingFormat;
    private bool _refreshingDevices;
    private bool _disposed;
    private bool _disconnecting;
    private bool _relativeCaptured;
    private bool _releaseHotkeyLatched;
    private bool _recoveringFromFault;
    private bool _initializing = true;

    public MainPage()
    {
        Loc.Language = Loc.Parse(_settings.Language);
        InitializeComponent();
        Loaded += MainPage_Loaded;
        Unloaded += MainPage_Unloaded;
        SizeChanged += (_, _) => EndRelativeCapture();
    }

    private async void MainPage_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var windowHandle = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
            _rawInput = new RawInputService(windowHandle);
            _jiggler = new MouseJiggler(_device);
            _inputForwarder = new InputForwarder(_rawInput, _device);
            _inputForwarder.Faulted += InputForwarder_Faulted;
            _inputForwarder.Activity += (_, _) => _jiggler?.NotifyActivity();
            _inputForwarder.CaptureReleaseRequested += (_, _) => DispatcherQueue.TryEnqueue(EndRelativeCapture);
            _device.Faulted += Device_Faulted;
            _capture.Faulted += Capture_Faulted;
            VirtualKeyboard.KeyActivated += VirtualKeyboard_KeyActivated;

            _refreshDebounce = DispatcherQueue.CreateTimer();
            _refreshDebounce.Interval = TimeSpan.FromMilliseconds(500);
            _refreshDebounce.IsRepeating = false;
            _refreshDebounce.Tick += async (_, _) =>
            {
                if (!_connected && !_disposed)
                {
                    await RefreshDevicesAsync();
                }
            };
            _hotplug = new DeviceHotplugWatcher();
            _hotplug.DevicesChanged += Hotplug_DevicesChanged;
            _hotplug.DeviceRemoved += Hotplug_DeviceRemoved;

            _captureWatchdog = DispatcherQueue.CreateTimer();
            _captureWatchdog.Interval = TimeSpan.FromMilliseconds(100);
            _captureWatchdog.IsRepeating = true;
            _captureWatchdog.Tick += CaptureWatchdog_Tick;

            ApplySettingsToUi();
            ApplyLanguage();
            await RefreshDevicesAsync();
        }
        catch (Exception error)
        {
            ShowError(Loc.T("初期化に失敗しました", "Initialization failed"), error.Message);
        }
    }

    private void ApplySettingsToUi()
    {
        RelativeModeButton.IsChecked = _settings.RelativeMouse;
        AbsoluteModeButton.IsChecked = !_settings.RelativeMouse;
        JigglerButton.IsChecked = _settings.JigglerEnabled;
        AudioMuteButton.IsChecked = _settings.AudioMuted;
        SelectComboBoxItemByTag(RotationBox, _settings.VideoRotation.ToString(CultureInfo.InvariantCulture));
        SelectComboBoxItemByTag(ScaleBox, _settings.VideoScale.ToString(CultureInfo.InvariantCulture));
        SelectComboBoxItemByTag(LanguageBox, Loc.Serialize(Loc.Language) ?? "auto");
        SelectComboBoxItemByTag(ScrollDirectionBox, _settings.ScrollDirection.ToString(CultureInfo.InvariantCulture));
        SelectComboBoxItemByTag(ScrollIntervalBox, _settings.ScrollIntervalMs.ToString(CultureInfo.InvariantCulture));
        SelectComboBoxItemByTag(BaudRateBox, _settings.BaudRate.ToString(CultureInfo.InvariantCulture));

        _initializing = false;
        _rotationDegrees = _settings.VideoRotation;
        _audio.IsMuted = _settings.AudioMuted;
        if (_jiggler is not null)
        {
            _jiggler.IsEnabled = _settings.JigglerEnabled;
        }

        if (_inputForwarder is not null)
        {
            _inputForwarder.ForwardRelativeMouse = _settings.RelativeMouse;
            _inputForwarder.ScrollDirection = _settings.ScrollDirection;
            _inputForwarder.WheelIntervalMs = _settings.ScrollIntervalMs;
        }

        ApplyPreviewScale(_settings.VideoScale);
    }

    private void ApplyLanguage()
    {
        VideoDeviceBox.Header = Loc.T("映像デバイス", "Video device");
        VideoDeviceBox.PlaceholderText = Loc.T("UVCデバイスを選択", "Select a UVC device");
        VideoFormatBox.Header = Loc.T("映像形式", "Video format");
        VideoFormatBox.PlaceholderText = Loc.T("接続後に選択", "Available after connect");
        SerialPortBox.Header = Loc.T("制御ポート", "Control port");
        SerialPortBox.PlaceholderText = Loc.T("COMポートを選択", "Select a COM port");
        RefreshButton.Content = Loc.T("更新", "Refresh");
        ConnectButton.Content = _connected ? Loc.T("切断", "Disconnect") : Loc.T("接続", "Connect");
        ForwardInputButton.Content = Loc.T("入力転送", "Forward input");
        AudioMuteButton.Content = Loc.T("音声ミュート", "Mute audio");
        PasteButton.Content = Loc.T("クリップボード送信", "Send clipboard");
        ShortcutButton.Content = Loc.T("ショートカット", "Shortcuts");
        VirtualKeyboardButton.Content = Loc.T("仮想キーボード", "Virtual keyboard");
        JigglerButton.Content = Loc.T("マウスジグラー", "Mouse jiggler");
        RecordButton.Content = Loc.T("録画", "Record");
        RotationBox.Header = Loc.T("回転", "Rotation");
        ScaleBox.Header = Loc.T("表示倍率", "Zoom");
        SettingsButton.Content = Loc.T("設定", "Settings");
        ScrollDirectionBox.Header = Loc.T("スクロール方向", "Scroll direction");
        SetComboBoxItemContent(ScrollDirectionBox, "1", Loc.T("標準", "Standard"));
        SetComboBoxItemContent(ScrollDirectionBox, "-1", Loc.T("反転", "Inverted"));
        ScrollIntervalBox.Header = Loc.T("スクロール間隔", "Scroll interval");
        BaudRateBox.Header = Loc.T("ボーレート", "Baud rate");
        CheckUpdateButton.Content = Loc.T("更新を確認", "Check for updates");
        AbsoluteModeButton.Content = Loc.T("絶対マウス", "Absolute mouse");
        RelativeModeButton.Content = Loc.T("相対マウス", "Relative mouse");
        PreviewPlaceholderText.Text = Loc.T("映像プレビュー", "Video preview");
        UpdateMouseHint();
        BuildShortcutMenu();
        if (!_connected)
        {
            StatusInfoBar.Severity = InfoBarSeverity.Informational;
            StatusInfoBar.Title = Loc.T("未接続", "Not connected");
            StatusInfoBar.Message = Loc.T(
                "NanoKVM-USBの映像デバイスとCOMポートを選択してください。",
                "Select the NanoKVM-USB video device and COM port.");
        }
    }

    private static void SelectComboBoxItemByTag(ComboBox comboBox, string tag)
    {
        foreach (var item in comboBox.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is string value && value == tag)
            {
                comboBox.SelectedItem = item;
                return;
            }
        }
    }

    private static void SetComboBoxItemContent(ComboBox comboBox, string tag, string content)
    {
        foreach (var item in comboBox.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is string value && value == tag)
            {
                item.Content = content;
                return;
            }
        }
    }

    private void BuildShortcutMenu()
    {
        var flyout = new MenuFlyout();
        foreach (var shortcut in KeyboardMacroSender.Shortcuts)
        {
            flyout.Items.Add(CreateShortcutItem(shortcut));
        }

        foreach (var custom in _settings.CustomShortcuts)
        {
            flyout.Items.Add(CreateShortcutItem(ToShortcut(custom)));
        }

        flyout.Items.Add(new MenuFlyoutSeparator());

        var register = new MenuFlyoutItem { Text = Loc.T("ショートカットを登録...", "Register shortcut...") };
        register.Click += async (_, _) => await ShowShortcutRecorderAsync();
        flyout.Items.Add(register);

        if (_settings.CustomShortcuts.Count > 0)
        {
            var remove = new MenuFlyoutSubItem { Text = Loc.T("登録済みを削除", "Delete registered") };
            foreach (var custom in _settings.CustomShortcuts)
            {
                var item = new MenuFlyoutItem { Text = custom.Name, Tag = custom };
                item.Click += (sender, _) =>
                {
                    if (sender is MenuFlyoutItem { Tag: CustomShortcutSetting setting })
                    {
                        _settings.CustomShortcuts.Remove(setting);
                        SaveSettings();
                        BuildShortcutMenu();
                    }
                };
                remove.Items.Add(item);
            }

            flyout.Items.Add(remove);
        }

        ShortcutButton.Flyout = flyout;
    }

    private MenuFlyoutItem CreateShortcutItem(KeyboardShortcut shortcut)
    {
        var item = new MenuFlyoutItem { Text = shortcut.Name, Tag = shortcut };
        item.Click += ShortcutItem_Click;
        return item;
    }

    private static KeyboardShortcut ToShortcut(CustomShortcutSetting setting) =>
        new(setting.Name, setting.Keys.Select(key => new HidKey(key.Usage, key.Modifier)).ToArray());

    private async Task ShowShortcutRecorderAsync()
    {
        var forwarderWasEnabled = _inputForwarder?.IsEnabled == true;
        if (_inputForwarder is not null)
        {
            _inputForwarder.IsEnabled = false;
        }

        try
        {
            var recorded = new List<(HidKey Key, string Label)>();
            var placeholder = Loc.T("キーを押してください（最大6キー）", "Press keys (up to 6)");
            var display = new TextBlock { Text = placeholder, FontSize = 16, MinWidth = 320 };
            var dialog = new ContentDialog
            {
                Title = Loc.T("ショートカットを登録", "Register shortcut"),
                Content = display,
                PrimaryButtonText = Loc.T("保存", "Save"),
                SecondaryButtonText = Loc.T("クリア", "Clear"),
                CloseButtonText = Loc.T("キャンセル", "Cancel"),
                IsPrimaryButtonEnabled = false,
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = XamlRoot,
            };
            dialog.PreviewKeyDown += (_, e) =>
            {
                e.Handled = true;
                if (!WindowsScanCodeMap.TryGet((ushort)e.KeyStatus.ScanCode, e.KeyStatus.IsExtendedKey, out var key) ||
                    recorded.Count >= HidKeyboardReport.MaximumSimultaneousKeys ||
                    recorded.Any(entry => entry.Key == key))
                {
                    return;
                }

                recorded.Add((key, DescribeKey(e.Key, key)));
                display.Text = string.Join(" + ", recorded.Select(entry => entry.Label));
                dialog.IsPrimaryButtonEnabled = true;
            };
            dialog.SecondaryButtonClick += (_, e) =>
            {
                e.Cancel = true;
                recorded.Clear();
                display.Text = placeholder;
                dialog.IsPrimaryButtonEnabled = false;
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary && recorded.Count > 0)
            {
                _settings.CustomShortcuts.Add(new CustomShortcutSetting
                {
                    Name = string.Join(" + ", recorded.Select(entry => entry.Label)),
                    Keys = recorded
                        .Select(entry => new CustomShortcutKeySetting
                        {
                            Usage = entry.Key.Usage,
                            Modifier = entry.Key.ModifierMask,
                        })
                        .ToList(),
                });
                SaveSettings();
                BuildShortcutMenu();
            }
        }
        finally
        {
            if (_inputForwarder is not null)
            {
                _inputForwarder.IsEnabled = forwarderWasEnabled;
            }
        }
    }

    private static string DescribeKey(Windows.System.VirtualKey virtualKey, HidKey key)
    {
        var name = virtualKey.ToString();
        return string.IsNullOrEmpty(name) || char.IsDigit(name[0]) || name.StartsWith('-')
            ? key.Usage != 0 ? $"0x{key.Usage:X2}" : $"Mod0x{key.ModifierMask:X2}"
            : name;
    }

    private void SaveSettings()
    {
        if (_initializing)
        {
            return;
        }

        _settings.RelativeMouse = RelativeModeButton.IsChecked == true;
        _settings.JigglerEnabled = JigglerButton.IsChecked == true;
        _settings.AudioMuted = AudioMuteButton.IsChecked == true;
        _settings.VideoRotation = _rotationDegrees;
        _settings.Language = Loc.Serialize(Loc.Language);
        SettingsService.Save(_settings);
    }

    private async void MainPage_Unloaded(object sender, RoutedEventArgs e)
    {
        await DisposeAsync();
    }

    private void Hotplug_DevicesChanged(object? sender, EventArgs e) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_refreshDebounce is not null)
            {
                _refreshDebounce.Stop();
                _refreshDebounce.Start();
            }
        });

    private void Hotplug_DeviceRemoved(object? sender, string id) =>
        DispatcherQueue.TryEnqueue(async () =>
        {
            if (_connected &&
                (string.Equals(id, _connectedVideoId, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(id, _connectedSerialId, StringComparison.OrdinalIgnoreCase)))
            {
                await DisconnectAsync();
                ShowError(
                    Loc.T("デバイスが切断されました", "Device disconnected"),
                    Loc.T("NanoKVM-USBが取り外されました。再接続後に「更新」を押してください。",
                        "The NanoKVM-USB was unplugged. Reconnect it and press Refresh."));
            }
        });

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshDevicesAsync();
    }

    private async Task RefreshDevicesAsync()
    {
        try
        {
            _refreshingDevices = true;
            var selectedVideoId = (VideoDeviceBox.SelectedItem as VideoDeviceDescriptor)?.Id;
            var selectedPort = (SerialPortBox.SelectedItem as SerialPortDescriptor)?.PortName;
            var inventory = await DeviceEnumerationService.EnumerateAsync();
            _inventory = inventory;

            VideoDeviceBox.ItemsSource = inventory.VideoDevices;
            VideoDeviceBox.SelectedItem =
                inventory.VideoDevices.FirstOrDefault(device => device.Id == selectedVideoId) ??
                inventory.VideoDevices.FirstOrDefault(device => device.Id == _settings.VideoDeviceId);

            SerialPortBox.ItemsSource = inventory.SerialPorts;
            SerialPortBox.SelectedItem =
                inventory.SerialPorts.FirstOrDefault(port => port.PortName == selectedPort) ??
                inventory.SerialPorts.FirstOrDefault(port => port.PortName == _settings.SerialPortName);

            if (VideoDeviceBox.SelectedItem is null)
            {
                // Prefer a video device that has a serial port on the same USB
                // container: that is almost certainly the NanoKVM-USB unit.
                VideoDeviceBox.SelectedItem =
                    inventory.VideoDevices.FirstOrDefault(device => inventory.FindPairedPort(device) is not null) ??
                    (inventory.VideoDevices.Count == 1 ? inventory.VideoDevices[0] : null);
            }

            if (SerialPortBox.SelectedItem is null)
            {
                SerialPortBox.SelectedItem =
                    (VideoDeviceBox.SelectedItem is VideoDeviceDescriptor video ? inventory.FindPairedPort(video) : null) ??
                    (inventory.SerialPorts.Count == 1 ? inventory.SerialPorts[0] : null);
            }
        }
        catch (Exception error)
        {
            ShowError(Loc.T("デバイス一覧を取得できません", "Failed to enumerate devices"), error.Message);
        }
        finally
        {
            _refreshingDevices = false;
        }
    }

    private void VideoDeviceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || _refreshingDevices || _connected ||
            VideoDeviceBox.SelectedItem is not VideoDeviceDescriptor video)
        {
            return;
        }

        if (_inventory?.FindPairedPort(video) is { } pairedPort)
        {
            SerialPortBox.SelectedItem = pairedPort;
        }
    }

    private async void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        if (_connected)
        {
            await DisconnectAsync();
            return;
        }

        if (VideoDeviceBox.SelectedItem is not VideoDeviceDescriptor videoDevice ||
            SerialPortBox.SelectedItem is not SerialPortDescriptor serialPort)
        {
            ShowError(
                Loc.T("デバイスを選択してください", "Select the devices"),
                Loc.T("映像デバイスと制御用COMポートの両方が必要です。", "Both a video device and a control COM port are required."));
            return;
        }

        SetBusy(true);
        try
        {
            await _device.ConnectAsync(serialPort.PortName, _settings.BaudRate);
            var deviceInfo = await _device.TryGetInfoAsync();
            var pairedAudio = _inventory?.FindPairedAudio(videoDevice);
            var formats = await _capture.OpenAsync(videoDevice.Id, VideoPreview, pairedAudio?.Id);
            await RestoreSavedFormatAsync(formats);
            _capture.SetRotation(_rotationDegrees);

            _changingFormat = true;
            VideoFormatBox.ItemsSource = formats;
            VideoFormatBox.SelectedItem = _capture.ActiveFormat ?? formats.FirstOrDefault();
            _changingFormat = false;

            var audioState = Loc.T("音声なし", "no audio");
            if (pairedAudio is not null)
            {
                try
                {
                    await _audio.StartAsync(pairedAudio.Id);
                    audioState = Loc.T("音声あり", "audio on");
                }
                catch (Exception audioError)
                {
                    audioState = Loc.T("音声再生に失敗", "audio failed");
                    System.Diagnostics.Debug.WriteLine($"Audio playback failed: {audioError.Message}");
                }
            }

            _connected = true;
            _connectedVideoId = videoDevice.Id;
            _connectedSerialId = string.IsNullOrEmpty(serialPort.Id) ? null : serialPort.Id;
            ConnectButton.Content = Loc.T("切断", "Disconnect");
            ForwardInputButton.IsEnabled = true;
            PasteButton.IsEnabled = true;
            ShortcutButton.IsEnabled = true;
            RecordButton.IsEnabled = true;
            VirtualKeyboard.IsEnabled = true;
            PreviewPlaceholder.Visibility = Visibility.Collapsed;
            StatusInfoBar.Severity = InfoBarSeverity.Success;
            StatusInfoBar.Title = Loc.T("接続済み", "Connected");
            StatusInfoBar.Message = deviceInfo is null
                ? $"{videoDevice.Name} / {serialPort.PortName} / {audioState}{Loc.T("（制御応答は未確認）", " (no control response)")}"
                : $"{videoDevice.Name} / {serialPort.PortName} / {audioState} / {deviceInfo.ChipVersion}";

            _settings.VideoDeviceId = videoDevice.Id;
            _settings.SerialPortName = serialPort.PortName;
            SaveSettings();
        }
        catch (Exception error)
        {
            await DisconnectAsync();
            ShowError(Loc.T("接続に失敗しました", "Connection failed"), error.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task RestoreSavedFormatAsync(IReadOnlyList<VideoFormatDescriptor> formats)
    {
        if (_settings.VideoWidth is not uint width ||
            _settings.VideoHeight is not uint height ||
            _settings.VideoFramesPerSecond is not double framesPerSecond ||
            _settings.VideoSubtype is not string subtype)
        {
            return;
        }

        var saved = formats.FirstOrDefault(format =>
            format.Width == width &&
            format.Height == height &&
            Math.Abs(format.FramesPerSecond - framesPerSecond) < 0.01 &&
            string.Equals(format.Subtype, subtype, StringComparison.OrdinalIgnoreCase));
        if (saved is not null && !saved.Equals(_capture.ActiveFormat))
        {
            await _capture.SetFormatAsync(saved);
        }
    }

    private async Task DisconnectAsync()
    {
        if (_disconnecting)
        {
            return;
        }

        _disconnecting = true;
        _connected = false;
        Exception? teardownError = null;
        try
        {
            try
            {
                EndRelativeCapture();
            }
            catch (Exception error)
            {
                teardownError ??= error;
                System.Diagnostics.Debug.WriteLine($"Failed to end relative capture: {error}");
            }

            ForwardInputButton.IsChecked = false;
            if (_inputForwarder is not null)
            {
                _inputForwarder.IsEnabled = false;
                try
                {
                    await _inputForwarder.ReleaseAllAsync();
                }
                catch (Exception error)
                {
                    teardownError ??= error;
                    System.Diagnostics.Debug.WriteLine($"Failed to release forwarded input: {error}");
                }
            }

            if (RecordButton.IsChecked == true)
            {
                RecordButton.IsChecked = false;
            }

            try
            {
                await _audio.StopAsync();
            }
            catch (Exception error)
            {
                teardownError ??= error;
                System.Diagnostics.Debug.WriteLine($"Failed to stop audio: {error}");
            }

            try
            {
                await _capture.StopAsync();
            }
            catch (Exception error)
            {
                teardownError ??= error;
                System.Diagnostics.Debug.WriteLine($"Failed to stop capture: {error}");
            }

            try
            {
                await _device.DisconnectAsync();
            }
            catch (Exception error)
            {
                teardownError ??= error;
                System.Diagnostics.Debug.WriteLine($"Failed to disconnect serial device: {error}");
            }

            _connectedVideoId = null;
            _connectedSerialId = null;
            _absoluteButtons = MouseButtons.None;
            ConnectButton.Content = Loc.T("接続", "Connect");
            ForwardInputButton.IsEnabled = false;
            PasteButton.IsEnabled = false;
            ShortcutButton.IsEnabled = false;
            RecordButton.IsEnabled = false;
            VirtualKeyboard.IsEnabled = false;
            VideoDeviceBox.IsEnabled = true;
            SerialPortBox.IsEnabled = true;
            VideoFormatBox.ItemsSource = null;
            PreviewPlaceholder.Visibility = Visibility.Visible;
            StatusInfoBar.Severity = InfoBarSeverity.Informational;
            StatusInfoBar.Title = Loc.T("未接続", "Not connected");
            StatusInfoBar.Message = teardownError is null
                ? Loc.T(
                    "NanoKVM-USBの映像デバイスとCOMポートを選択してください。",
                    "Select the NanoKVM-USB video device and COM port.")
                : Loc.T(
                    $"切断しました。一部の停止処理でエラーが発生しました: {teardownError.Message}",
                    $"Disconnected. Some shutdown steps failed: {teardownError.Message}");
        }
        finally
        {
            _disconnecting = false;
        }
    }

    private async void VideoFormatBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_changingFormat || !_connected || VideoFormatBox.SelectedItem is not VideoFormatDescriptor format)
        {
            return;
        }

        try
        {
            await _capture.SetFormatAsync(format);
            StatusInfoBar.Message = $"{Loc.T("映像形式", "Video format")}: {format.DisplayName}";
            _settings.VideoWidth = format.Width;
            _settings.VideoHeight = format.Height;
            _settings.VideoFramesPerSecond = format.FramesPerSecond;
            _settings.VideoSubtype = format.Subtype;
            SaveSettings();
        }
        catch (Exception error)
        {
            ShowError(Loc.T("映像形式を変更できません", "Failed to change the video format"), error.Message);
        }
    }

    private async void ForwardInputButton_Click(object sender, RoutedEventArgs e)
    {
        if (_inputForwarder is null || _disconnecting)
        {
            return;
        }

        try
        {
            _inputForwarder.IsEnabled = ForwardInputButton.IsChecked == true;
            if (!_inputForwarder.IsEnabled)
            {
                EndRelativeCapture();
                await _inputForwarder.ReleaseAllAsync();
            }

            StatusInfoBar.Title = _inputForwarder.IsEnabled
                ? Loc.T("入力転送中", "Forwarding input")
                : Loc.T("接続済み", "Connected");
            UpdateMouseHint();
        }
        catch (Exception error)
        {
            _inputForwarder.IsEnabled = false;
            _disconnecting = true;
            try
            {
                ForwardInputButton.IsChecked = false;
            }
            finally
            {
                _disconnecting = false;
            }

            ShowError(Loc.T("入力転送を停止できません", "Failed to stop input forwarding"), error.Message);
        }
    }

    private void ForwardInputButton_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_inputForwarder is not { IsEnabled: true })
        {
            return;
        }

        if (e.Key is Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Space)
        {
            e.Handled = true;
        }
    }

    private async void MouseMode_Checked(object sender, RoutedEventArgs e)
    {
        if (_inputForwarder is null || _disconnecting)
        {
            return;
        }

        try
        {
            EndRelativeCapture();
            _inputForwarder.ForwardRelativeMouse = RelativeModeButton.IsChecked == true;
            _absoluteButtons = MouseButtons.None;
            UpdateMouseHint();
            SaveSettings();
            if (_connected)
            {
                await _inputForwarder.ReleaseAllAsync();
            }
        }
        catch (Exception error)
        {
            ShowError(Loc.T("マウスモードを切り替えられません", "Failed to switch mouse mode"), error.Message);
        }
    }

    private void UpdateMouseHint()
    {
        if (_inputForwarder is not { IsEnabled: true })
        {
            MouseHintText.Text = Loc.T("入力転送は明示的に有効化してください", "Enable input forwarding explicitly");
        }
        else if (RelativeModeButton.IsChecked == true)
        {
            MouseHintText.Text = Loc.T(
                "相対マウス: 映像をクリックで取得 / Ctrl+Alt+F12 で解放",
                "Relative mouse: click the video to capture / Ctrl+Alt+F12 to release");
        }
        else
        {
            MouseHintText.Text = Loc.T(
                "絶対マウス: 映像上のポインタ位置をそのまま送信します",
                "Absolute mouse: the pointer position over the video is forwarded");
        }
    }

    private void AudioMuteButton_Click(object sender, RoutedEventArgs e)
    {
        _audio.IsMuted = AudioMuteButton.IsChecked == true;
        SaveSettings();
    }

    private async void PasteButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_connected)
        {
            return;
        }

        try
        {
            var content = Clipboard.GetContent();
            if (!content.Contains(StandardDataFormats.Text))
            {
                ShowError(
                    Loc.T("クリップボード送信", "Send clipboard"),
                    Loc.T("クリップボードにテキストがありません。", "The clipboard does not contain text."));
                return;
            }

            var text = await content.GetTextAsync();
            PasteButton.IsEnabled = false;
            var sent = await KeyboardMacroSender.SendTextAsync(_device, text);
            StatusInfoBar.Severity = InfoBarSeverity.Success;
            StatusInfoBar.Message = Loc.T(
                $"クリップボードから {sent} 文字を送信しました。",
                $"Sent {sent} characters from the clipboard.");
        }
        catch (Exception error)
        {
            ShowError(Loc.T("クリップボード送信に失敗しました", "Failed to send the clipboard"), error.Message);
        }
        finally
        {
            PasteButton.IsEnabled = _connected;
        }
    }

    private async void ShortcutItem_Click(object sender, RoutedEventArgs e)
    {
        if (!_connected || sender is not MenuFlyoutItem { Tag: KeyboardShortcut shortcut })
        {
            return;
        }

        try
        {
            await KeyboardMacroSender.SendShortcutAsync(_device, shortcut);
            StatusInfoBar.Message = Loc.T(
                $"ショートカット {shortcut.Name} を送信しました。",
                $"Sent the shortcut {shortcut.Name}.");
        }
        catch (Exception error)
        {
            ShowError(Loc.T("ショートカット送信に失敗しました", "Failed to send the shortcut"), error.Message);
        }
    }

    private async void VirtualKeyboard_KeyActivated(object? sender, VirtualKeyPressedEventArgs e)
    {
        if (!_connected)
        {
            return;
        }

        try
        {
            var press = new byte[8];
            press[0] = e.Modifiers;
            press[2] = e.Usage;
            await _device.SendKeyboardAsync(press);
            await Task.Delay(KeyboardMacroSender.TypeDelay);
            await _device.SendKeyboardAsync(new byte[8]);
            _jiggler?.NotifyActivity();
        }
        catch (Exception error)
        {
            ShowError(Loc.T("キー送信に失敗しました", "Failed to send the key"), error.Message);
        }
    }

    private void VirtualKeyboardButton_Click(object sender, RoutedEventArgs e)
    {
        VirtualKeyboard.Visibility = VirtualKeyboardButton.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void JigglerButton_Click(object sender, RoutedEventArgs e)
    {
        if (_jiggler is not null)
        {
            _jiggler.IsEnabled = JigglerButton.IsChecked == true;
        }

        SaveSettings();
    }

    private async void RecordButton_Click(object sender, RoutedEventArgs e)
    {
        if (_disconnecting)
        {
            return;
        }

        if (RecordButton.IsChecked == true)
        {
            if (!_connected)
            {
                RecordButton.IsChecked = false;
                return;
            }

            try
            {
                var picker = new FileSavePicker
                {
                    SuggestedStartLocation = PickerLocationId.VideosLibrary,
                    SuggestedFileName = $"recording-{DateTime.Now:yyyyMMdd-HHmmss}",
                };
                picker.FileTypeChoices.Add(Loc.T("MP4 動画", "MP4 video"), [".mp4"]);
                WinRT.Interop.InitializeWithWindow.Initialize(
                    picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
                var file = await picker.PickSaveFileAsync();
                if (file is null)
                {
                    RecordButton.IsChecked = false;
                    return;
                }

                await _capture.StartRecordingAsync(file);
                StatusInfoBar.Severity = InfoBarSeverity.Warning;
                StatusInfoBar.Title = Loc.T("録画中", "Recording");
                StatusInfoBar.Message = Loc.T($"{file.Name} に録画しています。", $"Recording to {file.Name}.");
            }
            catch (Exception error)
            {
                RecordButton.IsChecked = false;
                ShowError(Loc.T("録画を開始できません", "Failed to start recording"), error.Message);
            }
        }
        else
        {
            try
            {
                await _capture.StopRecordingAsync();
                if (_connected)
                {
                    StatusInfoBar.Severity = InfoBarSeverity.Success;
                    StatusInfoBar.Title = Loc.T("接続済み", "Connected");
                    StatusInfoBar.Message = Loc.T("録画を保存しました。", "The recording was saved.");
                }
            }
            catch (Exception error)
            {
                ShowError(Loc.T("録画の保存に失敗しました", "Failed to save the recording"), error.Message);
            }
        }
    }

    private void RotationBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RotationBox.SelectedItem is not ComboBoxItem { Tag: string tag } ||
            !int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var degrees))
        {
            return;
        }

        _rotationDegrees = degrees;
        _capture.SetRotation(degrees);
        SaveSettings();
    }

    private void ScaleBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ScaleBox.SelectedItem is not ComboBoxItem { Tag: string tag } ||
            !double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var scale))
        {
            return;
        }

        ApplyPreviewScale(scale);
        _settings.VideoScale = scale;
        SaveSettings();
    }

    private void LanguageBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || LanguageBox.SelectedItem is not ComboBoxItem { Tag: string tag })
        {
            return;
        }

        Loc.Language = Loc.Parse(tag);
        ApplyLanguage();
        SaveSettings();
    }

    private void ScrollDirectionBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ScrollDirectionBox.SelectedItem is not ComboBoxItem { Tag: string tag } ||
            !int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var direction))
        {
            return;
        }

        _settings.ScrollDirection = direction;
        if (_inputForwarder is not null)
        {
            _inputForwarder.ScrollDirection = direction;
        }

        SaveSettings();
    }

    private void ScrollIntervalBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ScrollIntervalBox.SelectedItem is not ComboBoxItem { Tag: string tag } ||
            !int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var interval))
        {
            return;
        }

        _settings.ScrollIntervalMs = interval;
        if (_inputForwarder is not null)
        {
            _inputForwarder.WheelIntervalMs = interval;
        }

        SaveSettings();
    }

    private void BaudRateBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (BaudRateBox.SelectedItem is not ComboBoxItem { Tag: string tag } ||
            !int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var baudRate))
        {
            return;
        }

        _settings.BaudRate = baudRate;
        SaveSettings();
        if (_connected)
        {
            StatusInfoBar.Message = Loc.T(
                "ボーレートは次回接続時に適用されます。",
                "The baud rate is applied on the next connection.");
        }
    }

    private async void CheckUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        try
        {
            var latest = await UpdateChecker.GetLatestVersionAsync();
            if (latest is null)
            {
                ShowError(
                    Loc.T("更新確認", "Update check"),
                    Loc.T("最新バージョン情報を取得できませんでした。", "Could not fetch the latest release information."));
                return;
            }

            if (UpdateChecker.IsNewer(latest))
            {
                var dialog = new ContentDialog
                {
                    Title = Loc.T("新しいバージョンがあります", "Update available"),
                    Content = Loc.T(
                        $"最新版 {latest}（現在 {UpdateChecker.CurrentVersion}）が公開されています。",
                        $"Version {latest} is available (current: {UpdateChecker.CurrentVersion})."),
                    PrimaryButtonText = Loc.T("ダウンロードページを開く", "Open download page"),
                    CloseButtonText = Loc.T("閉じる", "Close"),
                    DefaultButton = ContentDialogButton.Primary,
                    XamlRoot = XamlRoot,
                };
                if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                {
                    await Windows.System.Launcher.LaunchUriAsync(new Uri(UpdateChecker.ReleasesPageUrl));
                }
            }
            else
            {
                StatusInfoBar.Severity = _connected ? InfoBarSeverity.Success : InfoBarSeverity.Informational;
                StatusInfoBar.Message = Loc.T(
                    $"お使いのバージョン {UpdateChecker.CurrentVersion} は最新です。",
                    $"Version {UpdateChecker.CurrentVersion} is up to date.");
            }
        }
        catch (Exception error)
        {
            ShowError(Loc.T("更新確認に失敗しました", "Update check failed"), error.Message);
        }
        finally
        {
            CheckUpdateButton.IsEnabled = true;
        }
    }

    private void ApplyPreviewScale(double scale)
    {
        if (scale <= 0)
        {
            scale = 1.0;
        }

        // Guard: the selection-changed event can fire while the visual tree is
        // still being parsed and the transform has not been assigned yet.
        if (PreviewScaleTransform is not null)
        {
            PreviewScaleTransform.ScaleX = scale;
            PreviewScaleTransform.ScaleY = scale;
        }
    }

    private async void InputSurface_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (_relativeCaptured || _inputForwarder is null)
        {
            return;
        }

        if (_connected)
        {
            await _inputForwarder.ReleaseMouseAsync();
        }
    }

    private void InputSurface_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_connected && _inputForwarder is { IsEnabled: true, ForwardRelativeMouse: true })
        {
            StartRelativeCapture();
            e.Handled = true;
            return;
        }

        if (!CanSendAbsoluteMouse())
        {
            return;
        }

        InputSurface.CapturePointer(e.Pointer);
        QueueAbsolutePointer(e);
        e.Handled = true;
    }

    private void InputSurface_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!CanSendAbsoluteMouse())
        {
            return;
        }

        QueueAbsolutePointer(e);
        InputSurface.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    private void InputSurface_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (CanSendAbsoluteMouse())
        {
            QueueAbsolutePointer(e);
            e.Handled = true;
        }
    }

    private void InputSurface_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (!CanSendAbsoluteMouse())
        {
            return;
        }

        var point = e.GetCurrentPoint(InputSurface);
        UpdateAbsoluteButtons(point.Properties);
        var (x, y) = NormalizeVideoPosition(point.Position);
        _inputForwarder!.QueueAbsoluteMouse(x, y, _absoluteButtons, Math.Sign(point.Properties.MouseWheelDelta));
        e.Handled = true;
    }

    private void StartRelativeCapture()
    {
        if (_relativeCaptured || _inputForwarder is null)
        {
            return;
        }

        var scale = XamlRoot?.RasterizationScale ?? 1.0;
        var topLeft = InputSurface.TransformToVisual(null).TransformPoint(new Point(0, 0));
        var origin = new NativePoint();
        var windowHandle = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
        if (!NativeMethods.ClientToScreen(windowHandle, ref origin))
        {
            return;
        }

        var rect = new NativeRect
        {
            Left = origin.X + (int)Math.Round(topLeft.X * scale),
            Top = origin.Y + (int)Math.Round(topLeft.Y * scale),
            Right = origin.X + (int)Math.Round((topLeft.X + InputSurface.ActualWidth) * scale),
            Bottom = origin.Y + (int)Math.Round((topLeft.Y + InputSurface.ActualHeight) * scale),
        };
        if (rect.Right <= rect.Left || rect.Bottom <= rect.Top || !NativeMethods.ClipCursor(ref rect))
        {
            return;
        }

        NativeMethods.ShowCursor(false);
        _clipRect = rect;
        _relativeCaptured = true;
        _releaseHotkeyLatched = false;
        _inputForwarder.RelativeMouseActive = true;
        _captureWatchdog?.Start();
        StatusInfoBar.Title = Loc.T("相対マウス取得中", "Relative mouse captured");
        StatusInfoBar.Message = Loc.T(
            "Ctrl+Alt+F12 でマウスを解放できます。",
            "Press Ctrl+Alt+F12 to release the mouse.");
    }

    private void EndRelativeCapture()
    {
        if (!_relativeCaptured)
        {
            return;
        }

        _captureWatchdog?.Stop();
        NativeMethods.ReleaseCursorClip();
        NativeMethods.EnsureCursorVisible();
        _relativeCaptured = false;
        _releaseHotkeyLatched = false;
        if (_inputForwarder is not null)
        {
            _inputForwarder.RelativeMouseActive = false;
        }

        if (_connected)
        {
            StatusInfoBar.Title = _inputForwarder is { IsEnabled: true }
                ? Loc.T("入力転送中", "Forwarding input")
                : Loc.T("接続済み", "Connected");
            StatusInfoBar.Message = Loc.T(
                "相対マウスを解放しました。映像クリックで再取得できます。",
                "The relative mouse was released. Click the video to capture again.");
        }
    }

    private void CaptureWatchdog_Tick(DispatcherQueueTimer sender, object args)
    {
        if (!_relativeCaptured)
        {
            sender.Stop();
            return;
        }

        // Backup path when Raw Input misses the chord (focus changes, secure desktop, etc.).
        if (NativeMethods.IsReleaseHotkeyDown())
        {
            if (!_releaseHotkeyLatched)
            {
                _releaseHotkeyLatched = true;
                EndRelativeCapture();
            }

            return;
        }

        _releaseHotkeyLatched = false;

        // Ctrl+Alt+Delete clears ClipCursor at the OS level; detect that and recover UI state.
        // Only treat "clip gone" when the current clip looks like the full virtual screen
        // (much larger than our capture rect) to avoid DPI/layout false positives.
        if (NativeMethods.GetClipCursor(out var current) &&
            !RectsOverlapClosely(current, _clipRect) &&
            IsLikelyUnclippedDesktop(current, _clipRect))
        {
            EndRelativeCapture();
            if (_connected)
            {
                StatusInfoBar.Severity = InfoBarSeverity.Warning;
                StatusInfoBar.Title = Loc.T("相対マウスを解放しました", "Relative mouse released");
                StatusInfoBar.Message = Loc.T(
                    "OSがカーソル固定を解除したため、キャプチャを終了しました。映像クリックで再取得できます。",
                    "The OS cleared the cursor clip, so capture ended. Click the video to capture again.");
            }
        }
    }

    private static bool RectsOverlapClosely(NativeRect a, NativeRect b)
    {
        const int tolerance = 8;
        return Math.Abs(a.Left - b.Left) <= tolerance &&
               Math.Abs(a.Top - b.Top) <= tolerance &&
               Math.Abs(a.Right - b.Right) <= tolerance &&
               Math.Abs(a.Bottom - b.Bottom) <= tolerance;
    }

    private static bool IsLikelyUnclippedDesktop(NativeRect current, NativeRect expected)
    {
        var currentWidth = Math.Max(0, current.Right - current.Left);
        var currentHeight = Math.Max(0, current.Bottom - current.Top);
        var expectedWidth = Math.Max(1, expected.Right - expected.Left);
        var expectedHeight = Math.Max(1, expected.Bottom - expected.Top);
        return currentWidth > expectedWidth * 2 || currentHeight > expectedHeight * 2;
    }

    private bool CanSendAbsoluteMouse() =>
        _connected &&
        _inputForwarder is { IsEnabled: true, ForwardRelativeMouse: false };

    private void QueueAbsolutePointer(PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(InputSurface);
        UpdateAbsoluteButtons(point.Properties);
        var (x, y) = NormalizeVideoPosition(point.Position);
        _inputForwarder!.QueueAbsoluteMouse(x, y, _absoluteButtons);
    }

    private void UpdateAbsoluteButtons(PointerPointProperties properties)
    {
        _absoluteButtons = MouseButtons.None;
        if (properties.IsLeftButtonPressed) _absoluteButtons |= MouseButtons.Left;
        if (properties.IsRightButtonPressed) _absoluteButtons |= MouseButtons.Right;
        if (properties.IsMiddleButtonPressed) _absoluteButtons |= MouseButtons.Middle;
        if (properties.IsXButton1Pressed) _absoluteButtons |= MouseButtons.Back;
        if (properties.IsXButton2Pressed) _absoluteButtons |= MouseButtons.Forward;
    }

    private (double X, double Y) NormalizeVideoPosition(Point position)
    {
        var width = InputSurface.ActualWidth;
        var height = InputSurface.ActualHeight;
        var format = _capture.ActiveFormat;
        if (width <= 0 || height <= 0 || format is null || format.Height == 0 || format.Width == 0)
        {
            return (0.5, 0.5);
        }

        // The rendered frame is rotated, so letterboxing follows the rotated
        // aspect ratio and the display position must be mapped back to source
        // coordinates before it is sent to the target machine.
        var rotated = _rotationDegrees is 90 or 270;
        var videoRatio = rotated
            ? (double)format.Height / format.Width
            : (double)format.Width / format.Height;
        var surfaceRatio = width / height;
        var renderedWidth = width;
        var renderedHeight = height;
        var offsetX = 0.0;
        var offsetY = 0.0;
        if (videoRatio > surfaceRatio)
        {
            renderedHeight = width / videoRatio;
            offsetY = (height - renderedHeight) / 2;
        }
        else
        {
            renderedWidth = height * videoRatio;
            offsetX = (width - renderedWidth) / 2;
        }

        var u = Math.Clamp((position.X - offsetX) / renderedWidth, 0, 1);
        var v = Math.Clamp((position.Y - offsetY) / renderedHeight, 0, 1);
        return _rotationDegrees switch
        {
            90 => (v, 1 - u),
            180 => (1 - u, 1 - v),
            270 => (1 - v, u),
            _ => (u, v),
        };
    }

    private void SetBusy(bool busy)
    {
        ConnectButton.IsEnabled = !busy;
        VideoDeviceBox.IsEnabled = !busy && !_connected;
        SerialPortBox.IsEnabled = !busy && !_connected;
    }

    private void Device_Faulted(object? sender, Exception error) =>
        DispatcherQueue.TryEnqueue(() => _ = RecoverFromFaultAsync(
            Loc.T("シリアル通信エラー", "Serial communication error"),
            error.Message));

    private void InputForwarder_Faulted(object? sender, Exception error) =>
        DispatcherQueue.TryEnqueue(() => _ = RecoverFromFaultAsync(
            Loc.T("入力転送エラー", "Input forwarding error"),
            error.Message));

    private void Capture_Faulted(object? sender, Exception error) =>
        DispatcherQueue.TryEnqueue(() => ShowError(Loc.T("映像キャプチャエラー", "Video capture error"), error.Message));

    private async Task RecoverFromFaultAsync(string title, string message)
    {
        if (_recoveringFromFault || _disposed)
        {
            return;
        }

        _recoveringFromFault = true;
        try
        {
            // Always free the local cursor first so the UI is usable again even
            // if DisconnectAsync takes a moment or the serial stack is wedged.
            try
            {
                EndRelativeCapture();
            }
            catch (Exception error)
            {
                System.Diagnostics.Debug.WriteLine($"EndRelativeCapture during fault recovery failed: {error.Message}");
                NativeMethods.ReleaseCursorClip();
                NativeMethods.EnsureCursorVisible();
                _relativeCaptured = false;
            }

            if (_connected)
            {
                try
                {
                    await DisconnectAsync();
                }
                catch (Exception error)
                {
                    System.Diagnostics.Debug.WriteLine($"Disconnect during fault recovery failed: {error.Message}");
                    _connected = false;
                }
            }

            ShowError(
                title,
                message + Loc.T(
                    " 接続を切断しました。アプリは継続稼働しています。再接続してください。",
                    " Disconnected. The app stays running — please reconnect."));
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"RecoverFromFaultAsync failed: {error}");
            try
            {
                ShowError(title, message);
            }
            catch
            {
            }
        }
        finally
        {
            _recoveringFromFault = false;
        }
    }

    private void ShowError(string title, string message)
    {
        StatusInfoBar.Severity = InfoBarSeverity.Error;
        StatusInfoBar.Title = title;
        StatusInfoBar.Message = message;
    }

    private async Task DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _captureWatchdog?.Stop();
        _refreshDebounce?.Stop();
        _hotplug?.Dispose();
        await DisconnectAsync();
        if (_inputForwarder is not null)
        {
            _inputForwarder.Faulted -= InputForwarder_Faulted;
            await _inputForwarder.DisposeAsync();
        }

        if (_jiggler is not null)
        {
            await _jiggler.DisposeAsync();
        }

        _rawInput?.Dispose();
        _device.Faulted -= Device_Faulted;
        _capture.Faulted -= Capture_Faulted;
        await _audio.DisposeAsync();
        await _capture.DisposeAsync();
        await _device.DisposeAsync();
    }
}


