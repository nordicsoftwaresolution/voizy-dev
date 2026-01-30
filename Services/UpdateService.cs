using Microsoft.Maui.ApplicationModel;
using Serilog;
using System;
using System.IO;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace maui_blazor_template.Services;

public class UpdateService
{
    private readonly HttpClient _httpClient;

    public event Action<UpdateInfo>? UpdateAvailable;

    // Store the last update info to replay for late subscribers
    private UpdateInfo? _lastUpdateInfo;

    public UpdateService()
    {
        _httpClient = new HttpClient();
        _httpClient.DefaultRequestHeaders.Add("User-Agent", "Voizy-Go-App");
    }

    /// <summary>
    /// Subscribe to update notifications and immediately receive the last known update if available
    /// </summary>
    public void SubscribeToUpdates(Action<UpdateInfo> handler)
    {
        UpdateAvailable += handler;
        // If we already have update info, immediately notify the new subscriber
        if (_lastUpdateInfo != null)
        {
            handler(_lastUpdateInfo);
        }
    }

    /// <summary>
    /// Unsubscribe from update notifications
    /// </summary>
    public void UnsubscribeFromUpdates(Action<UpdateInfo> handler)
    {
        UpdateAvailable -= handler;
    }

    public async Task LaunchAppInstallerAsync()
    {
        if (_lastUpdateInfo?.DownloadUrl is not string httpsUrl || string.IsNullOrWhiteSpace(httpsUrl))
        {
            Log.Warning("No app installer URL available");
            return;
        }

        try
        {
            Log.Information("Downloading App Installer definition from {Url}", httpsUrl);
            var response = await _httpClient.GetAsync(httpsUrl);
            response.EnsureSuccessStatusCode();

            var bytes = await response.Content.ReadAsByteArrayAsync();
            var cacheFileName = "voizy-go-update.appinstaller";
            var cacheFilePath = Path.Combine(Path.GetTempPath(), cacheFileName);

            try
            {
                File.Delete(cacheFilePath);
            }
            catch
            {
                // Ignore delete failures - OpenAsync will simply overwrite.
            }

            await File.WriteAllBytesAsync(cacheFilePath, bytes);

            var appInstallerUri = new Uri(cacheFilePath);
            Log.Information("Launching App Installer from cached file: {Path}", cacheFilePath);
            await Launcher.OpenAsync(appInstallerUri);
            Log.Information("App installer launched via downloaded .appinstaller");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to launch app installer");
        }
    }

    public void LogCurrentVersionWithLatestRelease()
    {
        var currentVersion = AppInfo.VersionString;

        // Log current app version
        Log.Information("Current app version: {CurrentVersion}", currentVersion);

        // Try to get latest GitHub release synchronously with timeout
        Version? latestVersion = null;
        GitHubRelease? latestRelease = null;

        try
        {
            // Create a task with timeout
            var getReleasesTask = _httpClient.GetFromJsonAsync<GitHubRelease[]>(
                "https://api.github.com/repos/VilhelmCarlReinhold/voizy-go-public-test/releases");

            // Wait with timeout
            if (getReleasesTask.Wait(TimeSpan.FromSeconds(3))) // 3 second timeout
            {
                var releases = getReleasesTask.Result;
                if (releases?.Length > 0)
                {
                    latestRelease = releases[0];

                    // Parse version for comparison
                    var tagName = latestRelease.TagName.TrimStart('v', 'V');
                    if (Version.TryParse(tagName, out var parsedVersion))
                    {
                        latestVersion = parsedVersion;
                    }
                }
            }
        }
        catch
        {
            // Silently handle network errors
        }

        // Check if update is available and notify
        if (latestVersion != null && latestRelease != null)
        {
            try
            {
                var currentVersionParsed = Version.Parse(currentVersion);
                if (latestVersion > currentVersionParsed)
                {
                    // Generate the appinstaller URL
                    var appInstallerUrl = $"https://github.com/VilhelmCarlReinhold/voizy-go-public-test/releases/latest/download/Voizy-Go-Test.appinstaller";

                    var updateInfo = new UpdateInfo
                    {
                        Version = latestRelease.TagName,
                        CurrentVersion = currentVersion,
                        ReleaseNotes = "", // Could fetch from GitHub API if needed
                        DownloadUrl = appInstallerUrl
                    };

                    _lastUpdateInfo = updateInfo;
                    UpdateAvailable?.Invoke(updateInfo);
                    Log.Information("New version available: {LatestVersion} > {CurrentVersion}", latestVersion, currentVersionParsed);
                }
            }
            catch
            {
                // Silently handle version comparison errors
            }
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
    public string ReleaseNotes { get; set; } = "";
    public string DownloadUrl { get; set; } = "";
}