using Microsoft.Maui.ApplicationModel;
using Serilog;
using System;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace maui_blazor_template.Services;

public class UpdateService
{
    private readonly HttpClient _httpClient;

    public event Action<UpdateInfo>? UpdateAvailable;

    // Store the last update info to replay for late subscribers
    private UpdateInfo? _lastUpdateInfo;

    /// <summary>
    /// Gets the last known update info, if any
    /// </summary>
    public UpdateInfo? LastUpdateInfo => _lastUpdateInfo;

    public UpdateService()
    {
        _httpClient = new HttpClient();
        _httpClient.DefaultRequestHeaders.Add("User-Agent", "Voizy-App");
    }

    public async Task LogVersionAndLatestReleaseAsync()
    {
        var currentVersion = AppInfo.VersionString;

        try
        {
            Log.Information("Checking for latest release from GitHub...");

            var releases = await _httpClient.GetFromJsonAsync<GitHubRelease[]>(
                "https://api.github.com/repos/nordicsoftwaresolution/voizy-dev/releases");

            if (releases?.Length > 0)
            {
                var latestRelease = releases[0];
                Log.Information("Current app version: {CurrentVersion}\nLatest release: {LatestRelease}",
                    currentVersion, latestRelease.TagName);

                // Check if update is available
                if (IsNewerVersion(latestRelease.TagName, currentVersion))
                {
                    Log.Information("Update available! Current: {CurrentVersion}, Latest: {LatestVersion}",
                        currentVersion, latestRelease.TagName);
                    var updateInfo = new UpdateInfo
                    {
                        Version = latestRelease.TagName,
                        CurrentVersion = currentVersion
                    };

                    // Store the update info for late subscribers
                    _lastUpdateInfo = updateInfo;

                    UpdateAvailable?.Invoke(updateInfo);
                }
                else
                {
                    Log.Information("No update needed. Current: {CurrentVersion}, Latest: {LatestVersion}",
                        currentVersion, latestRelease.TagName);
                }
            }
            else
            {
                Log.Warning("No releases found in GitHub repository");
                // Still log current version even if no releases found
                Log.Information("Current app version: {CurrentVersion}", currentVersion);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to fetch latest release from GitHub");
            // Log current version even if GitHub fetch fails
            Log.Information("Current app version: {CurrentVersion}", currentVersion);
        }
    }

    private bool IsNewerVersion(string latestVersionTag, string currentVersion)
    {
        try
        {
            // Remove 'v' prefix if present
            var latestVersionStr = latestVersionTag.TrimStart('v', 'V');
            var currentVersionStr = currentVersion;

            // Parse versions
            if (Version.TryParse(latestVersionStr, out var latestVersion) &&
                Version.TryParse(currentVersionStr, out var currentVer))
            {
                return latestVersion > currentVer;
            }
        }
        catch
        {
            // If parsing fails, assume no update available
        }

        return false;
    }
}

public class GitHubRelease
{
    [JsonPropertyName("tag_name")]
    public string TagName { get; set; } = "";

    [JsonPropertyName("published_at")]
    public DateTimeOffset? PublishedAt { get; set; }
}

public class UpdateInfo
{
    public string Version { get; set; } = "";
    public string CurrentVersion { get; set; } = "";
}