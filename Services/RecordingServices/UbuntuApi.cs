using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Serilog;

namespace maui_blazor_template.Services.RecordingServices
{
    public class UbuntuApi : IDisposable
    {
        private readonly HttpClient _httpClient;
        private const string UbuntuServerUrl = "https://api.voizy.se/ingest";

        public UbuntuApi()
        {
            _httpClient = new HttpClient();
            _httpClient.Timeout = TimeSpan.FromSeconds(30); // 30 second timeout
        }

        /// <summary>
        /// Sends base64 encoded audio data to Ubuntu server
        /// </summary>
        /// <param name="systemAudioBase64">Base64 encoded system audio</param>
        /// <param name="microphoneAudioBase64">Base64 encoded microphone audio</param>
        /// <param name="recordingTemplate">The recording template type</param>
        /// <param name="sessionId">The session ID for this recording</param>
        /// <returns>True if successful, false otherwise</returns>
        public async Task<bool> SendAudioDataToUbuntuAsync(string systemAudioBase64, string microphoneAudioBase64, string? recordingTemplate = null, string? sessionId = null)
        {
            try
            {
                Log.Information("Sending audio data to Ubuntu server. System audio length: {SystemLength}, Microphone audio length: {MicrophoneLength}",
                    systemAudioBase64?.Length ?? 0, microphoneAudioBase64?.Length ?? 0);

                var requestData = new
                {
                    systemAudio = systemAudioBase64,
                    microphoneAudio = microphoneAudioBase64,
                    recordingTemplate = recordingTemplate,
                    sessionId = sessionId,
                    timestamp = DateTime.UtcNow.ToString("o") // ISO 8601 format
                };

                var jsonContent = JsonContent.Create(requestData);
                var response = await _httpClient.PostAsync(UbuntuServerUrl, jsonContent);

                if (response.IsSuccessStatusCode)
                {
                    var responseContent = await response.Content.ReadAsStringAsync();
                    Log.Information("Successfully sent audio data to Ubuntu server. Status: {StatusCode}, Response: {Response}",
                        response.StatusCode, responseContent);
                    return true;
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Log.Error("Failed to send audio data to Ubuntu server. Status: {StatusCode}, Error: {Error}",
                        response.StatusCode, errorContent);
                    return false;
                }
            }
            catch (HttpRequestException ex)
            {
                Log.Error(ex, "Network error sending audio data to Ubuntu server");
                return false;
            }
            catch (TaskCanceledException ex)
            {
                Log.Error(ex, "Request timeout sending audio data to Ubuntu server");
                return false;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Unexpected error sending audio data to Ubuntu server");
                return false;
            }
        }

        /// <summary>
        /// Sends base64 encoded audio data to Ubuntu server with retry logic
        /// </summary>
        /// <param name="systemAudioBase64">Base64 encoded system audio</param>
        /// <param name="microphoneAudioBase64">Base64 encoded microphone audio</param>
        /// <param name="recordingTemplate">The recording template type</param>
        /// <param name="sessionId">The session ID for this recording</param>
        /// <param name="maxRetries">Maximum number of retry attempts</param>
        /// <returns>True if successful, false otherwise</returns>
        public async Task<bool> SendAudioDataToUbuntuWithRetryAsync(string systemAudioBase64, string microphoneAudioBase64, string? recordingTemplate = null, string? sessionId = null, int maxRetries = 3)
        {
            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                Log.Information("Attempting to send audio data to Ubuntu server (attempt {Attempt}/{MaxRetries})", attempt, maxRetries);

                var success = await SendAudioDataToUbuntuAsync(systemAudioBase64, microphoneAudioBase64, recordingTemplate, sessionId);

                if (success)
                {
                    return true;
                }

                if (attempt < maxRetries)
                {
                    // Wait before retry (exponential backoff)
                    var delayMs = Math.Min(1000 * Math.Pow(2, attempt - 1), 10000); // Max 10 seconds
                    Log.Information("Retrying in {DelayMs}ms...", delayMs);
                    await Task.Delay((int)delayMs);
                }
            }

            Log.Error("Failed to send audio data to Ubuntu server after {MaxRetries} attempts", maxRetries);
            return false;
        }

        public void Dispose()
        {
            _httpClient?.Dispose();
        }
    }
}