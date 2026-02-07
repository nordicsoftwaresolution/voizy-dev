using System;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using maui_blazor_template.Services.RecordingServices.Database;

namespace maui_blazor_template.Services.RecordingServices
{
    public class RecordingPipeline : IAsyncDisposable
    {
        private AudioCapture? audioCapture;
        private ClientWebSocket? statusWebSocket;
        private bool isRecording = false;
        private string? currentMicrophoneId;
        private string? currentSessionId;

        // Constructor parameters kept for UI compatibility - not used in WebSocket streaming
        private readonly Authentication _authentication;
        private readonly UserData _userData;
        private readonly ProfileData _profileData;
        private readonly Settings _settings;

        public bool IsRecording => isRecording;
    public string? CurrentSessionId => currentSessionId;

        public RecordingPipeline(Authentication authentication, UserData userData, ProfileData profileData, Settings settings)
        {
            _authentication = authentication;
            _userData = userData;
            _profileData = profileData;
            _settings = settings;
        }

        public async Task StartRecordingAsync(string? microphoneId = null)
        {
            if (isRecording)
            {
                throw new InvalidOperationException("Recording already in progress");
            }

            try
            {
                // Generate session ID for this recording (will be overridden if provided in StopAndSaveRecordingAsync)
                currentSessionId = DateTime.UtcNow.ToString("dd_MM_yyyy-HH_mm");

                audioCapture = new AudioCapture();
                currentMicrophoneId = microphoneId;
                await audioCapture.StartAsync(microphoneId);
                isRecording = true;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to start recording pipeline");

                try
                {
                    await DisposeAsync();
                }
                catch (Exception disposeEx)
                {
                    Log.Error(disposeEx, "Error during disposal after pipeline start failure");
                }

                throw;
            }
        }

        public async Task StopAndSaveRecordingAsync(string conversationName = "", string? recordingLength = null, string? recordingName = null, string? recordingTemplate = null, string? sessionId = null, Action? onSuccess = null)
        {
            if (!isRecording || audioCapture == null)
            {
                throw new InvalidOperationException("No recording in progress");
            }

            // Use provided sessionId or fall back to generated one
            var sessionIdToUse = sessionId ?? currentSessionId;

            Log.Information("Stop Recording Pipeline (WebSocket streaming) - Session: {SessionId}", sessionIdToUse);

            try
            {
                // Stop audio capture (this will close WebSocket and signal end of recording)
                await audioCapture.StopAsync();

                Log.Information("Recording stopped successfully - raw PCM data streamed to server");

                // Connect to status WebSocket and wait for pipeline completion
                if (!string.IsNullOrEmpty(sessionIdToUse))
                {
                    await WaitForPipelineCompletionAsync(sessionIdToUse, onSuccess);
                }
                else
                {
                    // Fallback if no session ID
                    onSuccess?.Invoke();
                }

                isRecording = false;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to stop recording");
                throw;
            }
            finally
            {
                await DisposeAsync();
            }
        }

        private async Task WaitForPipelineCompletionAsync(string sessionId, Action? onSuccess)
        {
            try
            {
                Log.Information("[CLIENT] Using session ID for WebSocket: {SessionId}, current client time: {Time}",
                               sessionId, DateTime.Now.ToString("dd_MM_yyyy-HH_mm"));

                statusWebSocket = new ClientWebSocket();
                var uri = new Uri($"wss://api.voizy.se/ws/session/{sessionId}");

                Log.Information("Connecting to status WebSocket for session: {SessionId}", sessionId);

                using var cancellationTokenSource = new CancellationTokenSource(TimeSpan.FromMinutes(10));
                await statusWebSocket.ConnectAsync(uri, cancellationTokenSource.Token);

                Log.Information("Connected to status WebSocket, waiting for pipeline completion");

                // Listen for completion message
                await ReceiveStatusMessagesAsync(onSuccess, cancellationTokenSource.Token);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error connecting to or communicating with status WebSocket for session {SessionId}", sessionId);
                // Fallback - call success anyway after a delay
                await Task.Delay(2000);
                onSuccess?.Invoke();
            }
        }

        private async Task ReceiveStatusMessagesAsync(Action? onSuccess, CancellationToken cancellationToken)
        {
            var buffer = new byte[4096];

            try
            {
                while (statusWebSocket?.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
                {
                    var result = await statusWebSocket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);

                    if (result.MessageType == WebSocketMessageType.Text)
                    {
                        var message = Encoding.UTF8.GetString(buffer, 0, result.Count);
                        Log.Information("[CLIENT] Received WebSocket message: {Message}", message);

                        var statusMessage = JsonSerializer.Deserialize<StatusMessage>(message);
                        Log.Information("[CLIENT] Deserialized message - Event: '{Event}', SessionId: '{SessionId}', Full object: {@StatusMessage}", statusMessage?.Event, statusMessage?.SessionId, statusMessage);

                        if (statusMessage?.Event == "pipeline_completed")
                        {
                            Log.Information("Pipeline completion received for session: {SessionId}", statusMessage.SessionId);

                            // Show UI immediately
                            onSuccess?.Invoke();

                            // Send acknowledgment to server
                            try
                            {
                                var ackMessage = new { @event = "acknowledged" };
                                var ackJson = JsonSerializer.Serialize(ackMessage);
                                var ackBuffer = Encoding.UTF8.GetBytes(ackJson);

                                await statusWebSocket.SendAsync(
                                    new ArraySegment<byte>(ackBuffer),
                                    WebSocketMessageType.Text,
                                    true,
                                    CancellationToken.None
                                );

                                Log.Information("Acknowledgment sent to server for session: {SessionId}", statusMessage.SessionId);

                                // Wait for server to close the connection
                                // Don't close from our side - let server close gracefully
                                break;
                            }
                            catch (Exception ex)
                            {
                                Log.Error(ex, "Failed to send acknowledgment for session {SessionId}", statusMessage.SessionId);
                                // Close on error
                                if (statusWebSocket?.State == WebSocketState.Open)
                                {
                                    await statusWebSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Error sending ack", CancellationToken.None);
                                }
                                break;
                            }
                        }
                    }
                    else if (result.MessageType == WebSocketMessageType.Close)
                    {
                        Log.Information("Status WebSocket closed gracefully by server");
                        // If we haven't received completion yet, something went wrong
                        if (statusWebSocket?.State == WebSocketState.Open)
                        {
                            await statusWebSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Server closed", CancellationToken.None);
                        }
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                Log.Warning("Status WebSocket receive operation was cancelled");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error receiving status messages");
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (statusWebSocket != null && statusWebSocket.State == WebSocketState.Open)
                {
                    await statusWebSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Disposing", CancellationToken.None);
                    statusWebSocket.Dispose();
                    statusWebSocket = null;
                }

                if (audioCapture != null)
                {
                    await audioCapture.DisposeAsync();
                    audioCapture = null;
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to dispose recording pipeline resources");
                // Don't rethrow - disposal errors shouldn't break the app
            }
            finally
            {
                isRecording = false;
            }
        }
    }

    public class StatusMessage
    {
        [JsonPropertyName("event")]
        public string? Event { get; set; }

        [JsonPropertyName("session_id")]
        public string? SessionId { get; set; }

        [JsonPropertyName("timestamp")]
        public string? Timestamp { get; set; }
    }
}
