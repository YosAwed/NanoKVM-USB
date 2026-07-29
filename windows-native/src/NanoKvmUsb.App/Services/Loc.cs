using System.Globalization;

namespace NanoKvmUsb.App.Services;

public enum AppLanguage
{
    Auto,
    Japanese,
    English,
}

/// <summary>
/// Minimal in-code localization: every user-visible string is written as
/// <c>Loc.T(japanese, english)</c> so the language can be switched at runtime
/// without resource (PRI) infrastructure.
/// </summary>
public static class Loc
{
    public static AppLanguage Language { get; set; } = AppLanguage.Auto;

    public static bool IsJapanese => Language switch
    {
        AppLanguage.Japanese => true,
        AppLanguage.English => false,
        _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ja",
    };

    public static string T(string japanese, string english) => IsJapanese ? japanese : english;

    public static AppLanguage Parse(string? value) => value switch
    {
        "ja" => AppLanguage.Japanese,
        "en" => AppLanguage.English,
        _ => AppLanguage.Auto,
    };

    public static string? Serialize(AppLanguage language) => language switch
    {
        AppLanguage.Japanese => "ja",
        AppLanguage.English => "en",
        _ => null,
    };
}
