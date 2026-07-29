using System.Text.Json;
using System.Text.Json.Serialization;

namespace NanoKvmUsb.App.Services;

public sealed class AppSettings
{
    public string? VideoDeviceId { get; set; }
    public string? SerialPortName { get; set; }
    public bool RelativeMouse { get; set; }
    public double VideoScale { get; set; } = 1.0;
    public int VideoRotation { get; set; }
    public bool JigglerEnabled { get; set; }
    public bool AudioMuted { get; set; }
    public uint? VideoWidth { get; set; }
    public uint? VideoHeight { get; set; }
    public double? VideoFramesPerSecond { get; set; }
    public string? VideoSubtype { get; set; }
    public string? Language { get; set; }
    public int ScrollDirection { get; set; } = 1;
    public int ScrollIntervalMs { get; set; }
    public int BaudRate { get; set; } = 57600;
    public List<CustomShortcutSetting> CustomShortcuts { get; set; } = [];
}

public sealed class CustomShortcutSetting
{
    public string Name { get; set; } = string.Empty;
    public List<CustomShortcutKeySetting> Keys { get; set; } = [];
}

public sealed class CustomShortcutKeySetting
{
    public byte Usage { get; set; }
    public byte Modifier { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;

/// <summary>
/// Persists user preferences as JSON under %LOCALAPPDATA%\NanoKvmUsb so the
/// file works identically for packaged (MSIX-virtualized) and unpackaged runs.
/// </summary>
public static class SettingsService
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NanoKvmUsb",
        "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                return JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings) ?? new AppSettings();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to load settings: {error.Message}");
        }

        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to save settings: {error.Message}");
        }
    }
}
