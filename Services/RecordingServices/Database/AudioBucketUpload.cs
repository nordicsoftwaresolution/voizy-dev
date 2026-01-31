using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Serilog;

namespace maui_blazor_template.Services.RecordingServices.Database
{
    public class AudioBucketUpload
    {
        private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
        private const string SupabaseApiKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6ImxuaHV5c3V3c3d2ZmpieXlmY21pIiwicm9sZSI6InNlcnZpY2Vfcm9sZSIsImlhdCI6MTc2NTUzNTgzMSwiZXhwIjoyMDgxMTExODMxfQ.4kk77aMEOx0TcSVXzIvqHYCKEj5rW9Ds3UlNYAk_QKQ";
        private const string BucketName = "voizy-go-audio";
        private static readonly HttpClient HttpClient = new()
        {
            Timeout = TimeSpan.FromMinutes(5)
        };

        private sealed class SignedUrlResponse
        {
            [JsonPropertyName("signedURL")]
            public string? SignedUrl { get; set; }
        }

        public async Task<string?> UploadFileAndGetSignedUrlAsync(string filePath, CancellationToken cancellationToken = default)
        {
            if (!File.Exists(filePath))
            {
                Log.Error("Audio bucket upload: file not found at {Path}", filePath);
                return null;
            }

            var fileName = Path.GetFileName(filePath);
            var objectKey = $"{Guid.NewGuid()}_{fileName}";

            try
            {
                Log.Information("Start Audio Bucket Upload");

                var sw = Stopwatch.StartNew();

                // Upload file to Supabase storage
                var uploadUrl = $"{SupabaseUrl}/storage/v1/object/{BucketName}/{objectKey}";

                using (FileStream fileStream = File.OpenRead(filePath))
                {
                    using var content = new StreamContent(fileStream);
                    content.Headers.ContentType = new MediaTypeHeaderValue("audio/flac");

                    using var uploadRequest = new HttpRequestMessage(HttpMethod.Post, uploadUrl)
                    {
                        Content = content
                    };
                    uploadRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", SupabaseApiKey);
                    uploadRequest.Headers.Add("x-upsert", "true");

                    using var uploadResponse = await HttpClient.SendAsync(uploadRequest, cancellationToken).ConfigureAwait(false);

                    if (!uploadResponse.IsSuccessStatusCode)
                    {
                        string errorContent;
                        try
                        {
                            errorContent = await uploadResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            Log.Error(ex, "Failed to read upload error response content. StatusCode: {StatusCode}", uploadResponse.StatusCode);
                            return null;
                        }
                        Log.Error("Audio bucket upload failed. Status: {Status}, Body: {Body}", uploadResponse.StatusCode, errorContent);
                        return null;
                    }
                }

                // Generate signed URL (5 minutes expiry)
                var signedUrlRequest = $"{SupabaseUrl}/storage/v1/object/sign/{BucketName}/{objectKey}";

                var signedUrlBody = new { expiresIn = 300 };
                string signedUrlJson;
                try
                {
                    signedUrlJson = JsonSerializer.Serialize(signedUrlBody);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to serialize signed URL request body");
                    return null;
                }

                using var signedUrlHttpRequest = new HttpRequestMessage(HttpMethod.Post, signedUrlRequest)
                {
                    Content = new StringContent(signedUrlJson, System.Text.Encoding.UTF8, "application/json")
                };
                signedUrlHttpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", SupabaseApiKey);

                using var signedUrlResponse = await HttpClient.SendAsync(signedUrlHttpRequest, cancellationToken).ConfigureAwait(false);

                if (!signedUrlResponse.IsSuccessStatusCode)
                {
                    string errorContent;
                    try
                    {
                        errorContent = await signedUrlResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "Failed to read signed URL error response content. StatusCode: {StatusCode}", signedUrlResponse.StatusCode);
                        return null;
                    }
                    Log.Error("Signed URL generation failed. Status: {Status}, Body: {Body}", signedUrlResponse.StatusCode, errorContent);
                    return null;
                }

                string signedUrlContent;
                try
                {
                    signedUrlContent = await signedUrlResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to read signed URL response content. StatusCode: {StatusCode}", signedUrlResponse.StatusCode);
                    return null;
                }

                SignedUrlResponse? signedUrlResponseObj;
                try
                {
                    signedUrlResponseObj = JsonSerializer.Deserialize<SignedUrlResponse>(signedUrlContent);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to parse signed URL response JSON. ContentLength: {Length}", signedUrlContent?.Length ?? 0);
                    return null;
                }

                if (signedUrlResponseObj?.SignedUrl == null)
                {
                    Log.Error("Signed URL response missing signedURL field. ResponseKeys: {Keys}",
                        signedUrlResponseObj?.GetType().GetProperties().Select(p => p.Name) ?? Array.Empty<string>());
                    return null;
                }

                // Fix the signed URL path - handle both full URLs and relative paths
                try
                {
                    var signedUrl = signedUrlResponseObj.SignedUrl ?? "";
                    var fullSignedUrl = signedUrl.StartsWith("http")
                        ? signedUrl.Replace("/object/sign/", "/storage/v1/object/sign/")
                        : $"{SupabaseUrl}{signedUrl.Replace("/object/sign/", "/storage/v1/object/sign/")}";

                    Log.Information("Done Audio Bucket Upload {ElapsedMs}ms", sw.ElapsedMilliseconds);

                    return fullSignedUrl;
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to construct full signed URL. RawSignedUrl: {RawUrl}", signedUrlResponseObj.SignedUrl);
                    return null;
                }
            }
            catch (OperationCanceledException)
            {
                Log.Warning("Audio bucket upload cancelled for {Path}", filePath);
                return null;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Audio bucket upload error for {Path}", filePath);
                return null;
            }
        }
    }
}