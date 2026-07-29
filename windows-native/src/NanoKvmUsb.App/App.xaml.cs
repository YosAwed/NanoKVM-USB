using Microsoft.UI.Xaml;

namespace NanoKvmUsb.App;

public partial class App : Application
{
    private static readonly string CrashLogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NanoKvmUsb",
        "crash.log");

    public static MainWindow MainWindow { get; private set; } = null!;

    public App()
    {
        UnhandledException += (_, e) =>
        {
            // Without Handled=true WinUI terminates the process on any UI-thread exception
            // (this matched the field report of "auto exit after disconnect").
            LogCrash("XAML UnhandledException", e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            LogCrash("AppDomain UnhandledException", e.ExceptionObject as Exception);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LogCrash("UnobservedTaskException", e.Exception);
            e.SetObserved();
        };
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        MainWindow = new MainWindow();
        MainWindow.Activate();
    }

    private static void LogCrash(string source, Exception? exception)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLogPath)!);
            File.AppendAllText(
                CrashLogPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}: {exception}\n");
        }
        catch (Exception logError)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to write the crash log: {logError.Message}");
        }
    }
}
