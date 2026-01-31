using Microsoft.Maui.ApplicationModel;
using Serilog;
using System;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Velopack;

namespace maui_blazor_template.Services;

public class UpdateService
{
    private readonly HttpClient _httpClient;
    private readonly UpdateManager _updateManager;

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

        // Initialize Velopack UpdateManager with GitHub releases URL
        string repoUrl = "https://github.com/nordicsoftwaresolution/voizy-dev/releases/latest/download/";
        _updateManager = new UpdateManager(repoUrl);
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
                // Handle version format differences
                // GitHub tag "1.0.22" should equal app version "1.0.0.22"
                var isEqual = AreVersionsEqual(latestVersionStr, currentVersionStr);
                if (isEqual)
                {
                    return false; // No update needed
                }

                // If not equal, check if latest is newer
                var isNewer = latestVersion > currentVer;
                return isNewer;
            }
            else
            {
                Log.Warning("Failed to parse versions - Latest: '{Latest}', Current: '{Current}'",
                    latestVersionStr, currentVersionStr);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error comparing versions - Latest: '{Latest}', Current: '{Current}'",
                latestVersionTag, currentVersion);
        }

        return false;
    }

    private bool AreVersionsEqual(string latestVersionStr, string currentVersionStr)
    {
        // Handle the specific case where GitHub tag "1.0.22" should equal app version "1.0.0.22"
        var latestComponents = latestVersionStr.Split('.');
        var currentComponents = currentVersionStr.Split('.');

        // If GitHub tag has 3 components and app version has 4 components
        if (latestComponents.Length == 3 && currentComponents.Length == 4 &&
            currentComponents[2] == "0") // Third component is 0 (like 1.0.0.22)
        {
            // Check if they match: 1.0.22 should equal 1.0.0.22
            return latestComponents[0] == currentComponents[0] && // Major
                   latestComponents[1] == currentComponents[1] && // Minor
                   latestComponents[2] == currentComponents[3];   // Last component
        }

        // Default equality check
        return latestVersionStr == currentVersionStr;
    }

    /// <summary>
    /// Downloads and applies the available update, then restarts the application
    /// </summary>
    public async Task ApplyUpdateAsync()
    {
        try
        {
            Log.Information("Starting update process...");

            // Check for updates first
            var updateInfo = await _updateManager.CheckForUpdatesAsync();
            if (updateInfo == null)
            {
                Log.Warning("No updates available for download");
                return;
            }

            Log.Information("Downloading update: {Version}", updateInfo.TargetFullRelease.Version);

            // Download the update with progress reporting
            await _updateManager.DownloadUpdatesAsync(updateInfo, progress =>
            {
                Log.Information("Download progress: {Progress}%", progress);
            });

            Log.Information("Update downloaded successfully, applying and restarting...");

            // Apply update and restart - this will restart the application
            _updateManager.ApplyUpdatesAndRestart(updateInfo.TargetFullRelease);

            // Code after this point won't execute as the app restarts
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to apply update");
            throw;
        }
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