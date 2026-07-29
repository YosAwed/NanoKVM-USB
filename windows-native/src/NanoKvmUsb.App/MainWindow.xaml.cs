using Microsoft.UI.Xaml;

namespace NanoKvmUsb.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }

        AppWindow.Resize(new Windows.Graphics.SizeInt32(1280, 800));
        RootFrame.Navigate(typeof(MainPage));
    }
}
