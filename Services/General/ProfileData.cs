using Serilog;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Maui.Storage;

namespace maui_blazor_template.Services;

public sealed class ProfileData
{
    private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
    private const string TablePath = "/rest/v1/profile-data";
    private const string ApiKey = "sb_publishable_P5hB0ipmWznvgZpxSz8uKw_43jnz_lx";
    private const string ProfileDataStorageKey = "profile_data";
    private const string ProfileDataTimestampKey = "profile_data_timestamp";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly Authentication _authentication;
    private ProfileDataRow? _currentProfile;

    public ProfileData(Authentication authentication)
    {
        _authentication = authentication;
    }

    public async Task LoadProfileDataAsync()
    {
        try
        {
            // First try to load from SecureStorage
            if (await TryLoadFromSecureStorageAsync())
            {
                Log.Information("Profile data loaded from SecureStorage");
                return;
            }

            // If SecureStorage failed, load from API
            await LoadFromApiAndSaveToStorageAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Profile data loading error");
        }
    }

    private async Task<bool> TryLoadFromSecureStorageAsync()
    {
        try
        {
            var profileDataJson = await SecureStorage.Default.GetAsync(ProfileDataStorageKey);
            var timestampStr = await SecureStorage.Default.GetAsync(ProfileDataTimestampKey);

            if (string.IsNullOrEmpty(profileDataJson) || string.IsNullOrEmpty(timestampStr))
            {
                return false;
            }

            // Check if data is stale (older than 24 hours)
            if (long.TryParse(timestampStr, out var timestamp))
            {
                var lastUpdate = DateTimeOffset.FromUnixTimeSeconds(timestamp);
                if (DateTimeOffset.Now - lastUpdate > TimeSpan.FromHours(24))
                {
                    Log.Information("Profile data in SecureStorage is stale, will refresh from API");
                    return false;
                }
            }

            _currentProfile = JsonSerializer.Deserialize<ProfileDataRow>(profileDataJson, JsonOptions);
            return _currentProfile != null;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load profile data from SecureStorage");
            return false;
        }
    }

    private async Task LoadFromApiAndSaveToStorageAsync()
    {
        try
        {
            // Get authenticated access token and user ID for RLS
            var accessToken = await _authentication.GetAccessTokenAsync();
            var userId = await _authentication.GetUserIdAsync();

            if (string.IsNullOrEmpty(accessToken) || string.IsNullOrEmpty(userId))
            {
                Log.Warning("No authenticated session available for profile data select");
                return;
            }

            // Query the profile-data table for the current user
            // RLS policy "select own profile" will filter by user_uid = auth.uid()
            // Also explicitly filter by user_uid to ensure we get the right record
            var url = $"{SupabaseUrl}{TablePath}?select=user_name,user_title,user_organization,user_uid&user_uid=eq.{userId}";

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Add("apikey", ApiKey);

            using var response = await Http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync();
                Log.Warning("Profile data select failed. Status: {Status}, Body: {Body}", response.StatusCode, body);
                return;
            }

            var jsonResponse = await response.Content.ReadAsStringAsync();

            // Parse the JSON response (should be an array with one object since RLS filters by user)
            var profileData = JsonSerializer.Deserialize<List<ProfileDataRow>>(jsonResponse, JsonOptions);

            if (profileData != null && profileData.Count > 0)
            {
                _currentProfile = profileData[0]; // Store the profile data
                var profile = profileData[0]; // Should only be one record due to RLS

                // Save to SecureStorage for fast access
                await SaveToSecureStorageAsync(_currentProfile);
            }
            else
            {
                Log.Information("Done Profile Data API: No profile data found for user");
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Profile data API error");
        }
    }

    private async Task SaveToSecureStorageAsync(ProfileDataRow profileData)
    {
        try
        {
            var json = JsonSerializer.Serialize(profileData, JsonOptions);
            var timestamp = DateTimeOffset.Now.ToUnixTimeSeconds().ToString();

            await SecureStorage.Default.SetAsync(ProfileDataStorageKey, json);
            await SecureStorage.Default.SetAsync(ProfileDataTimestampKey, timestamp);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save profile data to SecureStorage");
        }
    }

    public string? GetUserName()
    {
        return _currentProfile?.user_name;
    }

    public string? GetUserUid()
    {
        return _currentProfile?.user_uid;
    }

    /// <summary>
    /// Clears profile data from SecureStorage. Should be called when user signs out.
    /// </summary>
    public void ClearSecureStorage()
    {
        try
        {
            SecureStorage.Default.Remove(ProfileDataStorageKey);
            SecureStorage.Default.Remove(ProfileDataTimestampKey);
            _currentProfile = null;
            Log.Information("Profile data cleared from SecureStorage");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to clear profile data from SecureStorage");
        }
    }

    private class ProfileDataRow
    {
        public string? user_name { get; set; }
        public string? user_title { get; set; }
        public string? user_organization { get; set; }
        public string? user_uid { get; set; }
    }
}