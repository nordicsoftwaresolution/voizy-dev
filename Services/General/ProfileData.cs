using Serilog;
using System.Net.Http.Headers;
using System.Text.Json;

namespace maui_blazor_template.Services;

public sealed class ProfileData
{
    private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
    private const string TablePath = "/rest/v1/profile-data";
    private const string ApiKey = "sb_publishable_P5hB0ipmWznvgZpxSz8uKw_43jnz_lx";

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

    public string? GetUserName()
    {
        return _currentProfile?.user_name;
    }

    public string? GetUserUid()
    {
        return _currentProfile?.user_uid;
    }

    private class ProfileDataRow
    {
        public string? user_name { get; set; }
        public string? user_title { get; set; }
        public string? user_organization { get; set; }
        public string? user_uid { get; set; }
    }
}