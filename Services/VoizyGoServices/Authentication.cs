using Supabase;
using Supabase.Gotrue;
using System.Collections.Generic;
using System.Diagnostics;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Serilog;
using Microsoft.Maui.Storage;

namespace maui_blazor_template.Services;

public enum AuthState
{
    Initializing,
    SignedIn,
    SignedOut,
    TokenInvalid
}

public class Authentication
{
    public event Action<AuthState>? AuthStateChanged;
    public event Action? InitializationCompleted;

    private readonly Supabase.Client _supabase;
    private readonly Settings _settings;
    private bool _isAuthenticated;
    private bool _isInitialized;

    // Supabase configuration
    private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
    private const string SupabaseAnonKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6ImxuaHV5c3V3c3d2ZmpieXlmY21pIiwicm9sZSI6ImFub24iLCJpYXQiOjE3NjU1MzU4MzEsImV4cCI6MjA4MTExMTgzMX0.F5vcuCt0Pc3MzslWaxj8SXon-ZV5KWjfvIZBMhkHYPc";
    private const string RedirectUrl = "voizy://auth";

    // SecureStorage keys for SDK session persistence
    private const string SessionKey = "supabase_session";
    private const string MagicLinkLoginTimestampKey = "magic_link_login_utc";
    private static readonly TimeSpan MagicLinkLoginMaxAge = TimeSpan.FromMinutes(1440);
    private const string TokenRefreshEndpoint = "/auth/v1/token?grant_type=refresh_token";
    private static readonly TimeSpan TokenRefreshBuffer = TimeSpan.FromMinutes(5);
    private static readonly HttpClient TokenRefreshHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public Authentication(Settings settings)
    {
        _settings = settings;


        try
        {
            // Create client with URL and key
            _supabase = new Supabase.Client(SupabaseUrl, SupabaseAnonKey);

            // Configure options after creation
            _supabase.Auth.Options.AllowUnconfirmedUserSessions = true;

            // Add debug listener to log SDK internal events
            _supabase.Auth.AddDebugListener((message, exception) =>
            {
                if (exception != null)
                {
                    Log.Information("Supabase.Gotrue SDK Error: {Message} - {Exception}", message, exception.Message);
                    Log.Information("Supabase.Gotrue SDK Error Details: {@Exception}", exception);
                }
                else
                {
                    Log.Information("Supabase.Gotrue SDK: {Message}", message);
                }

                // Log current session state for debugging
                var currentSession = _supabase.Auth.CurrentSession;
                if (currentSession != null)
                {
                    Log.Information("Current SDK Session State - AccessToken: {AccessToken}, RefreshToken: {RefreshToken}, ExpiresAt: {ExpiresAt}, UserId: {UserId}",
                        currentSession.AccessToken,
                        currentSession.RefreshToken,
                        currentSession.ExpiresAt(),
                        currentSession.User?.Id);
                }
                else
                {
                    Log.Information("Current SDK Session State: No active session");
                }
            });

            // Add state change listener to handle auth state changes
            _supabase.Auth.AddStateChangedListener(async (sender, state) =>
            {
                var session = _supabase.Auth.CurrentSession;
                
                // CRITICAL SECURITY FIX: Automatically save session on sign-in state changes
                // This ensures refreshed tokens from automatic SDK refresh are persisted
                if (session != null && state.ToString() == "SignedIn")
                {
                    Log.Information("Auth State Change - AccessToken: {AccessToken}, RefreshToken: {RefreshToken}", session.AccessToken, session.RefreshToken);
                    await SaveSessionToStorageAsync(session);
                }

                // Update our internal authentication state
                _isAuthenticated = session != null;
                NotifyAuthState(session != null ? AuthState.SignedIn : AuthState.SignedOut);
            });


        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to initialize Supabase client");
            throw;
        }
    }

    public void InitializeAsync()
    {
        // Run initialization in background to not block app startup
        Task.Run(async () =>
        {
            try
            {
                await LogLastMagicLinkLoginTimestampAsync();

                // Check for deep link on app launch (Windows specific)
#if WINDOWS
                await CheckForDeepLinkOnLaunchAsync();
#endif

                if (await ShouldForceMagicLinkLoginAsync())
                {
                    await ClearSessionFromStorageAsync();
                    _isAuthenticated = false;
                    NotifyAuthState(AuthState.SignedOut);
                    return;
                }

#if DEBUG
                // In debug mode, load hardcoded tokens from Settings to SecureStorage
                // This syncs debug with the MSIX installed version's session
                await LoadDebugTokensToSecureStorageAsync();
#endif

                // Try to restore session from SecureStorage
                await RestoreSessionAsync();


            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to initialize authentication service");
            }
            finally
            {
                _isInitialized = true;
                InitializationCompleted?.Invoke();
            }
        });
    }

    private async Task RestoreSessionAsync()
    {
        Log.Information("Start restoring GoTrue session from SecureStorage");

        try
        {
            var sessionJson = await SecureStorage.GetAsync(SessionKey);

            if (!string.IsNullOrEmpty(sessionJson))
            {
                var session = System.Text.Json.JsonSerializer.Deserialize<Session>(sessionJson);

                // Log only access and refresh tokens for security
                if (session != null)
                {
                    Log.Information("Done restoring GoTrue session from SecureStorage - AccessToken: {AccessToken}, RefreshToken: {RefreshToken}", session.AccessToken, session.RefreshToken);
                }

                if (session != null && !string.IsNullOrEmpty(session.AccessToken) && !string.IsNullOrEmpty(session.RefreshToken))
                {
                    try
                    {
                        Log.Information("Start loading GoTrue session from SecureStorage into GoTrue Module");
                        // Load session into Supabase client - this enables automatic refresh
                        await _supabase.Auth.SetSession(session.AccessToken, session.RefreshToken, true);
                        Log.Information("Done loading GoTrue session from SecureStorage into GoTrue Module");

                        _isAuthenticated = true;
                        NotifyAuthState(AuthState.SignedIn);
                    }
                    catch (Exception setSessionEx)
                    {
                        Log.Warning(setSessionEx, "Failed to load session into SDK - clearing invalid stored session");

                        // Clear the invalid session from storage since tokens are bad
                        await ClearSessionFromStorageAsync();

                        // Mark as NOT authenticated since tokens are invalid
                        _isAuthenticated = false;
                        NotifyAuthState(AuthState.TokenInvalid);

                        Log.Information("Invalid session cleared - user will need to re-authenticate");
                    }
                }
                else
                {
                    Log.Information("Session data found but invalid");
                    _isAuthenticated = false;
                    NotifyAuthState(AuthState.SignedOut);
                }
            }
            else
            {
                Log.Information("No session tokens found in SecureStorage");
                _isAuthenticated = false;
                NotifyAuthState(AuthState.SignedOut);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to restore session");
            _isAuthenticated = false;
            NotifyAuthState(AuthState.SignedOut);
        }
    }

    public bool IsAuthenticated => _isAuthenticated;
    public bool IsInitialized => _isInitialized;

    private async Task RefreshSessionIfNeededAsync()
    {
        try
        {
            var session = _supabase.Auth.CurrentSession;
            if (session == null || string.IsNullOrEmpty(session.RefreshToken))
            {
                return;
            }

            var expiresAt = DateTime.SpecifyKind(session.ExpiresAt(), DateTimeKind.Utc);
            var expirationOffset = new DateTimeOffset(expiresAt);

            if (expirationOffset > DateTimeOffset.UtcNow + TokenRefreshBuffer)
            {
                return;
            }

            Log.Information("Access token is expired or close to expiration - refreshing session");
            await RefreshSessionAsync(session.RefreshToken);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to refresh session automatically");
        }
    }

    private async Task<bool> RefreshSessionAsync(string refreshToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            Log.Warning("Cannot refresh session because the refresh token is missing");
            return false;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{SupabaseUrl}{TokenRefreshEndpoint}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", SupabaseAnonKey);
            request.Headers.Add("apikey", SupabaseAnonKey);
            var requestBody = new { refresh_token = refreshToken };
            var json = JsonSerializer.Serialize(requestBody, JsonOptions);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");

            using var response = await TokenRefreshHttpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync();
                Log.Warning("Token refresh failed. Status: {Status}, Body: {Body}", response.StatusCode, body);

                if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    await ClearSessionFromStorageAsync();
                    _isAuthenticated = false;
                    NotifyAuthState(AuthState.TokenInvalid);
                }

                return false;
            }

            var responseJson = await response.Content.ReadAsStringAsync();
            var refreshResponse = JsonSerializer.Deserialize<TokenRefreshResponse>(responseJson, JsonOptions);
            if (refreshResponse?.AccessToken == null)
            {
                Log.Warning("Token refresh response missing access token");
                return false;
            }

            var newRefreshToken = refreshResponse.RefreshToken ?? refreshToken;
            try
            {
                await _supabase.Auth.SetSession(refreshResponse.AccessToken, newRefreshToken, true);
                var currentSession = _supabase.Auth.CurrentSession;
                if (currentSession != null)
                {
                    await SaveSessionToStorageAsync(currentSession);
                }

                _isAuthenticated = true;
                NotifyAuthState(AuthState.SignedIn);

                Log.Information("Access token refreshed successfully");
                return true;
            }
            catch (Exception setSessionEx)
            {
                Log.Error(setSessionEx, "Failed to apply refreshed tokens to SDK session");
                return false;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Unexpected error while refreshing tokens");
            return false;
        }
    }

    private sealed class TokenRefreshResponse
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; set; }

        [JsonPropertyName("refresh_token")]
        public string? RefreshToken { get; set; }

        [JsonPropertyName("expires_in")]
        public int? ExpiresIn { get; set; }

        [JsonPropertyName("token_type")]
        public string? TokenType { get; set; }

        [JsonPropertyName("error")]
        public string? Error { get; set; }

        [JsonPropertyName("error_description")]
        public string? ErrorDescription { get; set; }
    }

    public async Task<string?> GetAccessTokenAsync()
    {
        if (!IsAuthenticated)
        {
            return null;
        }

        try
        {
            await RefreshSessionIfNeededAsync();

            var session = _supabase.Auth.CurrentSession;

            if (session?.AccessToken != null)
            {
                return session.AccessToken;
            }

            Log.Warning("No access token available from SDK session");
            return null;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to get access token from SDK. Authenticated: {IsAuthenticated}, SessionExists: {SessionExists}",
                IsAuthenticated, _supabase.Auth.CurrentSession != null);
            return null;
        }
    }

    public async Task<string?> GetUserIdAsync()
    {
        var accessToken = await GetAccessTokenAsync();
        if (string.IsNullOrEmpty(accessToken))
        {
            return null;
        }

        try
        {
            var tokenHandler = new JwtSecurityTokenHandler();
            var jwtToken = tokenHandler.ReadJwtToken(accessToken);
            var userId = jwtToken.Claims.FirstOrDefault(c => c.Type == "sub")?.Value;

            return userId;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to extract user ID from JWT token. TokenLength: {TokenLength}, TokenValid: {TokenValid}",
                accessToken.Length, !string.IsNullOrEmpty(accessToken));
            return null;
        }
    }

    public async Task SendMagicLinkAsync(string email)
    {
        try
        {
            // Use SDK's SignIn method with email
            var result = await _supabase.Auth.SignIn(email);

            if (result)
            {
                Log.Information("Magic link sent successfully to {Email} via", email);
            }
            else
            {
                Log.Warning("API Call Result: SignIn returned false for magic link request");
                throw new Exception("SDK returned false for magic link request");
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to send magic link to {Email} via SDK", email);
            Log.Error("API Call Failed: SignIn(email) threw exception: {Exception}", ex.Message);
            // Fallback to HTTP approach if SDK method fails
            Log.Information("Falling back to HTTP approach for magic link");
            await SendMagicLinkViaHttpAsync(email);
        }
    }

    private async Task SendMagicLinkViaHttpAsync(string email)
    {
        Log.Information("API Call: HTTP POST to {Url} - Magic link fallback", $"{SupabaseUrl}/auth/v1/otp");

        // Use the REST API directly with email_redirect_to parameter (fallback)
        using var client = new System.Net.Http.HttpClient();
        client.DefaultRequestHeaders.Add("apikey", SupabaseAnonKey);
        client.DefaultRequestHeaders.Add("Authorization", $"Bearer {SupabaseAnonKey}");

        var requestBody = new
        {
            email = email,
            email_redirect_to = RedirectUrl
        };

        var json = System.Text.Json.JsonSerializer.Serialize(requestBody);
        Log.Information("HTTP Request Body: {RequestBody}", json);
        var content = new System.Net.Http.StringContent(json, System.Text.Encoding.UTF8, "application/json");

        Log.Information("HTTP Headers: apikey={ApiKey}, Authorization={Auth}", SupabaseAnonKey, $"Bearer {SupabaseAnonKey}");

        var response = await client.PostAsync($"{SupabaseUrl}/auth/v1/otp", content);
        Log.Information("HTTP Response Status: {StatusCode}", response.StatusCode);

        if (!response.IsSuccessStatusCode)
        {
            var responseContent = await response.Content.ReadAsStringAsync();
            Log.Error("HTTP Response Error: {ResponseContent}", responseContent);
        }

        response.EnsureSuccessStatusCode();

        var successContent = await response.Content.ReadAsStringAsync();
        Log.Information("HTTP Response Success: {ResponseContent}", successContent);
        Log.Information("Magic link sent successfully to {Email} via HTTP fallback", email);
    }

    public async Task HandleAuthCallbackAsync(string url)
    {
        try
        {
            // Extract session from URL
            var uri = new Uri(url);
            var session = await _supabase.Auth.GetSessionFromUrl(uri);

            if (session != null)
            {
                try
                {
                    // CRITICAL: Validate tokens by setting them in SDK
                    // This will fail if tokens are invalid/expired
                    await _supabase.Auth.SetSession(session.AccessToken!, session.RefreshToken!, true);

                    // Only if validation succeeds, save and authenticate
                    await SaveSessionToStorageAsync(session);
                    await SaveMagicLinkLoginTimestampAsync();
                    _isAuthenticated = true;
                    NotifyAuthState(AuthState.SignedIn);
                }
                catch (Exception validationEx)
                {
                    Log.Error(validationEx, "Token validation failed - rejecting authentication");
                    // Don't authenticate user if tokens are invalid
                    _isAuthenticated = false;
                    throw new Exception("Authentication failed: Invalid or expired tokens", validationEx);
                }
            }
            else
            {
                Log.Warning("No session found in callback URL - GetSessionFromUrl returned null");
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to handle auth callback");
            throw;
        }
    }


#if WINDOWS
    private async Task CheckForDeepLinkOnLaunchAsync()
    {
        try
        {
            // Check if the app was launched with arguments (deep link)
            var args = Environment.GetCommandLineArgs();
            if (args.Length > 1)
            {
                var launchArg = args[1];
                Log.Information("App launched with argument: {Arg}", launchArg);

                if (launchArg.StartsWith("voizy://"))
                {
                    Log.Information("Processing deep link from launch argument");
                    await HandleAuthCallbackAsync(launchArg);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to check for deep link on launch");
        }
    }
#endif

    public async Task SignOutAsync()
    {
        Log.Information("Signing out user via SDK");
        Log.Information("API Call: SignOut() - Signing out user from Supabase");

        try
        {
            await _supabase.Auth.SignOut();
            Log.Information("API Call Result: SignOut successful");

            // Clear session from storage
            await ClearSessionFromStorageAsync();

            _isAuthenticated = false;
            NotifyAuthState(AuthState.SignedOut);

            Log.Information("User signed out successfully via SDK");
            Log.Information("Session cleared from storage and authentication state updated");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to sign out user via SDK");
            Log.Error("API Call Failed: SignOut threw exception: {Exception}", ex.Message);
            throw;
        }
    }

    private async Task SaveSessionToStorageAsync(Session session)
    {
        try
        {
            Log.Information("Start saving new GoTrue session to SecureStorage");
            var sessionJson = System.Text.Json.JsonSerializer.Serialize(session);
            await SecureStorage.SetAsync(SessionKey, sessionJson);
            Log.Information("Done saving new GoTrue session to SecureStorage");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save session to SecureStorage");
        }
    }

    private async Task SaveMagicLinkLoginTimestampAsync()
    {
        try
        {
            var utcTimestamp = DateTimeOffset.UtcNow.ToString("o");
            await SecureStorage.SetAsync(MagicLinkLoginTimestampKey, utcTimestamp);
            Log.Information("Last Magic Link Flow Login saved to Secure Storeage {UtcTimestamp}", utcTimestamp);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save magic link login timestamp to SecureStorage");
        }
    }

    private async Task LogLastMagicLinkLoginTimestampAsync()
    {
        try
        {
            var lastLoginTimestamp = await SecureStorage.GetAsync(MagicLinkLoginTimestampKey);
            if (!string.IsNullOrWhiteSpace(lastLoginTimestamp))
            {
                Log.Information("Last Magic Link Flow Login saved to Secure Storeage {UtcTimestamp}", lastLoginTimestamp);

                if (DateTimeOffset.TryParse(lastLoginTimestamp, out var lastLoginTime))
                {
                    var now = DateTimeOffset.UtcNow;
                    var delta = now - lastLoginTime;
                    Log.Information("Time now {UtcNow}, time since last Magic Link login {Elapsed}",
                        now.ToString("o"),
                        delta.ToString(@"hh\:mm\:ss"));
                }
                else
                {
                    Log.Warning("Failed to parse last Magic Link login timestamp {UtcTimestamp}", lastLoginTimestamp);
                }
            }
            else
            {
                Log.Information("No Magic Link Flow Login timestamp found in SecureStorage");
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to read magic link login timestamp from SecureStorage");
        }
    }

    private async Task<bool> ShouldForceMagicLinkLoginAsync()
    {
#if DEBUG
        await Task.CompletedTask;
        return false;
#else
        try
        {
            var lastLoginTimestamp = await SecureStorage.GetAsync(MagicLinkLoginTimestampKey);
            if (string.IsNullOrWhiteSpace(lastLoginTimestamp))
            {
                Log.Information("Magic link login timestamp missing - forcing new login");
                return true;
            }

            if (!DateTimeOffset.TryParse(lastLoginTimestamp, out var lastLoginTime))
            {
                Log.Warning("Magic link login timestamp invalid - forcing new login {UtcTimestamp}", lastLoginTimestamp);
                return true;
            }

            var elapsed = DateTimeOffset.UtcNow - lastLoginTime;
            if (elapsed > MagicLinkLoginMaxAge)
            {
                Log.Information("Magic link login expired - elapsed {Elapsed}, max {MaxAge}",
                    elapsed.ToString(@"hh\:mm\:ss"),
                    MagicLinkLoginMaxAge.ToString(@"hh\:mm\:ss"));
                return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to validate magic link login timestamp - forcing new login");
            return true;
        }
#endif
    }

    private void NotifyAuthState(AuthState state)
    {
        try
        {
            AuthStateChanged?.Invoke(state);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to notify authentication state change to {State}", state);
            // Don't rethrow - auth state notification failure shouldn't break auth flow
        }
    }

    private async Task ClearSessionFromStorageAsync()
    {
        try
        {
            Log.Information("Clearing session from SecureStorage");
            var existingSession = await SecureStorage.GetAsync(SessionKey);
            if (!string.IsNullOrEmpty(existingSession))
            {
                Log.Information("Existing session being cleared: {ExistingSession}", existingSession);
            }
            else
            {
                Log.Information("No existing session found in SecureStorage to clear");
            }
            SecureStorage.Remove(SessionKey);
            Log.Information("Session cleared successfully from SecureStorage");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to clear session from SecureStorage");
        }
    }

#if DEBUG
    private async Task LoadDebugTokensToSecureStorageAsync()
    {
        try
        {
            Log.Information("Start load tokens from settings to SecureStorage");

            // Create a session object with the hardcoded tokens from Settings
            var debugSession = new
            {
                AccessToken = _settings.DebugAccessToken,
                RefreshToken = _settings.DebugRefreshToken
            };

            var sessionJson = System.Text.Json.JsonSerializer.Serialize(debugSession);
            await SecureStorage.SetAsync(SessionKey, sessionJson);

            Log.Information("Done load tokens from settings to SecureStorage");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load debug tokens to SecureStorage");
        }
    }
#endif

}