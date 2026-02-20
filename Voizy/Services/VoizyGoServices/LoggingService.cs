using Serilog;
using Serilog.Events;
using Serilog.Core;
using System.IO;
using System.Linq;
using System;
using Microsoft.Maui.Storage;
using System.Net.Http;
using System.Text.Json;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Supabase.Gotrue;
using System.IdentityModel.Tokens.Jwt;

namespace maui_blazor_template.Services;

public class DateEnricher : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        var formattedDate = DateTime.Now.ToString("dd-MM-yyyy");
        logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("LogDate", formattedDate));
    }
}

public sealed class SupabaseLogUploadSink : ILogEventSink
{
    private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
    private const string SupabaseAnonKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6ImxuaHV5c3V3c3d2ZmpieXlmY21pIiwicm9sZSI6InNlcnZpY2Vfcm9sZSIsImlhdCI6MTc2NTUzNTgzMSwiZXhwIjoyMDgxMTExODMxfQ.4kk77aMEOx0TcSVXzIvqHYCKEj5rW9Ds3UlNYAk_QKQ";
    private const string SupabaseSessionKey = "supabase_session";
    private const string SupabaseBucketName = "voizy-logs";

    private static readonly HttpClient HttpClient = new();
    private static readonly SemaphoreSlim UploadGate = new(1, 1);
    private static DateTime _lastUploadUtc = DateTime.MinValue;
    private static readonly TimeSpan MinUploadInterval = TimeSpan.FromMinutes(1);
    private static ProfileData? _profileData;

    private readonly string _logDirectory;
    private readonly string _safeAppTitle;
    private readonly string _buildType;

    public SupabaseLogUploadSink(string logDirectory, string safeAppTitle, string buildType)
    {
        _logDirectory = logDirectory;
        _safeAppTitle = safeAppTitle;
        _buildType = buildType;
    }

    public static void SetProfileData(ProfileData profileData)
    {
        _profileData = profileData;
    }

    public void Emit(LogEvent logEvent)
    {
        if (logEvent.Properties.ContainsKey("SupabaseLogUpload"))
        {
            return;
        }

        // Allow all log levels including Verbose for debugging

        _ = Task.Run(UploadCurrentLogFileAsync);
    }

    private async Task UploadCurrentLogFileAsync()
    {
        if (DateTime.UtcNow - _lastUploadUtc < MinUploadInterval)
        {
            return;
        }

        if (!await UploadGate.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            _lastUploadUtc = DateTime.UtcNow;

            var logDate = DateTime.Now.ToString("dd-MM-yyyy");
#if DEBUG
            var logFilePath = Path.Combine(_logDirectory, $"{_safeAppTitle}-{_buildType}-{logDate}.txt");
#else
            var logFilePath = Path.Combine(_logDirectory, $"{_safeAppTitle}-{logDate}.txt");
#endif

            if (!File.Exists(logFilePath))
            {
                InternalLogger.Warning("Supabase log upload skipped - log file not found: {LogFilePath}", logFilePath);
                return;
            }

            var accessToken = SupabaseAnonKey;
        

            var userId = _profileData?.GetUserUid() ?? "unknown";

            var jwtInfo = TryReadJwtInfo(accessToken);

            var userIdForFilename = userId ?? "unknown";
#if DEBUG
            var objectPath = $"{_safeAppTitle}/{_safeAppTitle}-{_buildType}-{userIdForFilename}-{logDate}.txt";
#else
            var objectPath = $"{_safeAppTitle}/{_safeAppTitle}-{userIdForFilename}-{logDate}.txt";
#endif
            var encodedObjectPath = string.Join("/", objectPath.Split('/').Select(Uri.EscapeDataString));
            var uploadUrl = $"{SupabaseUrl}/storage/v1/object/{SupabaseBucketName}/{encodedObjectPath}";

            // Small delay to allow the current log event to be written to disk
            await Task.Delay(10000).ConfigureAwait(false);

            // Read entire file into memory to avoid concurrent access issues
            using var fileStream = new FileStream(logFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var memoryStream = new MemoryStream();
            await fileStream.CopyToAsync(memoryStream).ConfigureAwait(false);
            var fileBytes = memoryStream.ToArray();
            using var content = new ByteArrayContent(fileBytes);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");

            using var request = new HttpRequestMessage(HttpMethod.Post, uploadUrl);
            request.Headers.Add("apikey", SupabaseAnonKey);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Add("x-upsert", "true");
            request.Content = content;

            var response = await HttpClient.SendAsync(request).ConfigureAwait(false);

            var responseBody = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                InternalLogger.Error("Supabase Storage Upload failed - response: {ResponseBody}", responseBody);
                return;
            }
        }
        catch (Exception ex)
        {
            InternalLogger.Error(ex, "Supabase log upload failed with exception");
        }
        finally
        {
            UploadGate.Release();
        }
    }

    private static string? ExtractUserIdFromJwt(string accessToken)
    {
        try
        {
            var tokenHandler = new JwtSecurityTokenHandler();
            var jwtToken = tokenHandler.ReadJwtToken(accessToken);
            return jwtToken.Claims.FirstOrDefault(c => c.Type == "sub")?.Value;
        }
        catch (Exception ex)
        {
            InternalLogger.Warning(ex, "Failed to extract user ID from JWT token");
            return null;
        }
    }

    private static JwtInfo? TryReadJwtInfo(string accessToken)
    {
        try
        {
            var tokenHandler = new JwtSecurityTokenHandler();
            var jwtToken = tokenHandler.ReadJwtToken(accessToken);
            var role = jwtToken.Claims.FirstOrDefault(c => c.Type == "role")?.Value;
            var userId = jwtToken.Claims.FirstOrDefault(c => c.Type == "sub")?.Value;
            DateTimeOffset? expiresAtUtc = null;
            if (jwtToken.Payload.Expiration.HasValue)
            {
                expiresAtUtc = DateTimeOffset.FromUnixTimeSeconds(jwtToken.Payload.Expiration.Value);
            }

            return new JwtInfo(userId, role, expiresAtUtc);
        }
        catch (Exception ex)
        {
            InternalLogger.Warning(ex, "Failed to parse JWT token for user info extraction");
            return null;
        }
    }

    private sealed class JwtInfo
    {
        public JwtInfo(string? userId, string? role, DateTimeOffset? expiresAtUtc)
        {
            UserId = userId;
            Role = role;
            ExpiresAtUtc = expiresAtUtc;
        }

        public string? UserId { get; }
        public string? Role { get; }
        public DateTimeOffset? ExpiresAtUtc { get; }
    }

    private static ILogger InternalLogger => Log.ForContext("SupabaseLogUpload", true);
}

public static class LoggingService
{
    private static ProfileData? _profileData;

    private static string GetLogDirectory(string appTitle)
    {
#if DEBUG
        return @"C:\Users\Vilhe\1. Development\3. Logs";
#else
        // Use a dynamic app-specific directory in AppData\Local
        var safeAppName = GetSafeAppName(appTitle);
        var appDataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), safeAppName, "Logs");
        return appDataPath;
#endif
    }

    public static void ConfigureLogging(string appTitle)
    {
        try
        {
            var logDirectory = GetLogDirectory(appTitle);
            // Ensure log directory exists
            Directory.CreateDirectory(logDirectory);
            var safeAppTitle = GetSafeFileName(appTitle);

#if DEBUG
            var buildType = "debug";
            var fileNameTemplate = $"{safeAppTitle}-{buildType}-{{0}}.txt";
#else
            var buildType = "production";
            var fileNameTemplate = $"{safeAppTitle}-{{0}}.txt";
#endif

            // Configure Serilog with custom date formatting
            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Verbose()
                .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                .Enrich.FromLogContext()
                .Enrich.With(new DateEnricher())
                .WriteTo.Map("LogDate", (date, wt) => wt.File(
                    path: Path.Combine(logDirectory, string.Format(fileNameTemplate, date)),
                    retainedFileCountLimit: 30,
                    outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} {Level:u3}] {Message:lj}{NewLine}{Exception}"),
                    sinkMapCountLimit: 30)
                .WriteTo.Sink(new SupabaseLogUploadSink(logDirectory, safeAppTitle, buildType))
                .CreateLogger();


        }
        catch (Exception ex)
        {
            // Fallback to basic logger if file logging fails
            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Verbose()
                .CreateLogger();

            Log.Error(ex, "Failed to configure file logging, using basic logger");
        }
    }

    public static void SetProfileData(ProfileData profileData)
    {
        _profileData = profileData;
        SupabaseLogUploadSink.SetProfileData(profileData);
    }

    public static async Task UploadYesterdayLogAsync(string appTitle)
    {
        try
        {
            var logDirectory = GetLogDirectory(appTitle);
            var safeAppTitle = GetSafeFileName(appTitle);

#if DEBUG
            var buildType = "debug";
            var fileNameTemplate = $"{safeAppTitle}-{buildType}-{{0}}.txt";
#else
            var buildType = "production";
            var fileNameTemplate = $"{safeAppTitle}-{{0}}.txt";
#endif

            // Calculate yesterday's date
            var yesterday = DateTime.Now.AddDays(-1);
            var yesterdayDate = yesterday.ToString("dd-MM-yyyy");

            // Construct the log filename for yesterday
            var yesterdayLogFilePath = Path.Combine(logDirectory, string.Format(fileNameTemplate, yesterdayDate));

            if (!File.Exists(yesterdayLogFilePath))
            {
                Log.Information("Yesterday's log file not found: {LogFilePath}", yesterdayLogFilePath);
                return;
            }

            // Get user ID from profile data (should be loaded early on app startup)
            var userId = _profileData?.GetUserUid();
            if (string.IsNullOrEmpty(userId))
            {
                Log.Warning("User ID not available for log upload, using 'unknown'");
                userId = "unknown";
            }

            // Reuse the upload logic from SupabaseLogUploadSink
            var accessToken = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6ImxuaHV5c3V3c3d2ZmpieXlmY21pIiwicm9sZSI6InNlcnZpY2Vfcm9sZSIsImlhdCI6MTc2NTUzNTgzMSwiZXhwIjoyMDgxMTExODMxfQ.4kk77aMEOx0TcSVXzIvqHYCKEj5rW9Ds3UlNYAk_QKQ";
            var supabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
            var supabaseBucketName = "voizy-logs";

            var objectPath = $"{safeAppTitle}/{safeAppTitle}-{buildType}-{userId}-{yesterdayDate}.txt";
            var encodedObjectPath = string.Join("/", objectPath.Split('/').Select(Uri.EscapeDataString));
            var uploadUrl = $"{supabaseUrl}/storage/v1/object/{supabaseBucketName}/{encodedObjectPath}";

            using var fileStream = new FileStream(yesterdayLogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var content = new StreamContent(fileStream);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");

            using var request = new HttpRequestMessage(HttpMethod.Post, uploadUrl);
            request.Headers.Add("apikey", accessToken);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Add("x-upsert", "true");
            request.Content = content;

            using var httpClient = new HttpClient();
            var response = await httpClient.SendAsync(request).ConfigureAwait(false);

            var responseBody = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                // Upload successful - no logging needed
            }
            else
            {
                Log.Error("Failed to upload yesterday's log file to Supabase - response: {ResponseBody}", responseBody);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to upload yesterday's log file");
        }
    }

    public static void Shutdown()
    {
        Log.CloseAndFlush();
    }

    private static string GetSafeAppName(string appTitle)
    {
        // Use a simple app directory name
        return "Voizy";
    }

    private static string GetSafeFileName(string name)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        var sanitized = new string(name.Select(ch => invalidChars.Contains(ch) ? '_' : ch).ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? "app" : sanitized;
    }
}

























































































