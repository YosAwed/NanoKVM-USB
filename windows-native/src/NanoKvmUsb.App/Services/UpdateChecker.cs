using System.Net.Http;
using System.Text.Json;

namespace NanoKvmUsb.App.Services;

/// <summary>
/// Manual update check against GitHub releases, replacing the Electron
/// auto-updater. MSIX sideload distribution cannot self-update without a
/// signed package pipeline, so this points the user at the download page.
/// </summary>
public static class UpdateChecker
{
    public const string CurrentVersion = "0.1.0";
    public const string ReleasesPageUrl = "https://github.com/YosAwed/NanoKVM-USB/releases";
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/YosAwed/NanoKVM-USB/releases/latest";

    /// <summary>Returns the latest release tag, or null when it cannot be determined.</summary>
    public static async Task<string?> GetLatestVersionAsync(CancellationToken cancellationToken = default)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NanoKvmUsb-Native");
        using var response = await client.GetAsync(LatestReleaseApiUrl, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        return json.RootElement.TryGetProperty("tag_name", out var tag) ? tag.GetString() : null;
    }

    public static bool IsNewer(string latestTag)
    {
        var normalized = latestTag.TrimStart('v', 'V');
        return Version.TryParse(normalized, out var latest) &&
               Version.TryParse(CurrentVersion, out var current)
            ? latest > current
            : !string.Equals(normalized, CurrentVersion, StringComparison.OrdinalIgnoreCase);
    }
}
