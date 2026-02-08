using System;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using maui_blazor_template.Services.RecordingServices.Database;

public delegate void PipelineErrorEventHandler(string errorMessage);

namespace maui_blazor_template.Services.RecordingServices
{
    public class RecordingPipeline : IAsyncDisposable
    {
        private AudioCapture? audioCapture;
        private ClientWebSocket? statusWebSocket;
        private bool isRecording = false;
        private string? currentMicrophoneId;
        private string? currentSessionId;
        private bool hasPipelineError = false;

        public event PipelineErrorEventHandler? PipelineError;

        // Constructor parameters kept for UI compatibility - not used in WebSocket streaming
        private readonly Authentication _authentication;
        private readonly UserData _userData;
        private readonly ProfileData _profileData;
        private readonly Settings _settings;

        public bool IsRecording => isRecording;
        public bool HasPipelineError => hasPipelineError;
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
                currentSessionId = DateTime.UtcNow.ToString("dd_MM_yyyy-HH_mm_ss");
                Log.Information("Generated session ID: {SessionId}", currentSessionId);

                audioCapture = new AudioCapture();
                currentMicrophoneId = microphoneId;
                await audioCapture.StartAsync(microphoneId, currentSessionId);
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

            try
            {
                // Stop audio capture (this will close WebSocket and signal end of recording)
                await audioCapture.StopAsync();

                // Connect to status WebSocket and wait for pipeline completion
                if (!string.IsNullOrEmpty(sessionIdToUse))
                {
                    await WaitForPipelineCompletionAsync(sessionIdToUse, recordingLength, recordingName, recordingTemplate, onSuccess);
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

        private async Task WaitForPipelineCompletionAsync(string sessionId, string? recordingLength, string? recordingName, string? recordingTemplate, Action? onSuccess)
        {
            try
            {
                Log.Information("Opening status websocket for session: {SessionId}", sessionId);
                statusWebSocket = new ClientWebSocket();
                var uri = new Uri($"wss://api.voizy.se/ws/session/{sessionId}");

                using var cancellationTokenSource = new CancellationTokenSource(TimeSpan.FromMinutes(10));
                await statusWebSocket.ConnectAsync(uri, cancellationTokenSource.Token);
                Log.Information("Status websocket connected successfully for session: {SessionId}", sessionId);

                // Send recording metadata
                try
                {
                    var metadataMessage = new
                    {
                        @event = "recording_metadata",
                        session_id = sessionId,
                        recording_length = recordingLength,
                        recording_name = recordingName,
                        recording_template = recordingTemplate,
                        device_id = _userData.DeviceId,
                        user_id = _profileData.GetUserUid(),
                        call_handler = _profileData.GetUserName()
                    };
                    var metadataJson = JsonSerializer.Serialize(metadataMessage);
                    var metadataBuffer = Encoding.UTF8.GetBytes(metadataJson);

                    await statusWebSocket.SendAsync(
                        new ArraySegment<byte>(metadataBuffer),
                        WebSocketMessageType.Text,
                        true,
                        CancellationToken.None
                    );

                    Log.Information("Sent recording metadata: length={RecordingLength}, name={RecordingName}, template={RecordingTemplate}, device={DeviceId}, user={UserId}, handler={CallHandler}", recordingLength, recordingName, recordingTemplate, _userData.DeviceId, _profileData.GetUserUid(), _profileData.GetUserName());
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to send recording metadata");
                }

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

                        var statusMessage = JsonSerializer.Deserialize<StatusMessage>(message);

                        if (statusMessage?.Event == "pipeline_completed")
                        {
                            Log.Information("----------------->Done Backend Server<-----------------");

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
                        else if (statusMessage?.Event == "pipeline_error")
                        {
                            Log.Information("Received pipeline_error event: {Error} for session {SessionId}", statusMessage.Error, statusMessage.SessionId);
                            hasPipelineError = true;
                            Log.Information("Set hasPipelineError to true");

                            // Raise event to notify UI immediately
                            PipelineError?.Invoke(statusMessage.Error ?? "Unknown pipeline error");

                            // Close WebSocket connection
                            if (statusWebSocket?.State == WebSocketState.Open)
                            {
                                await statusWebSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Pipeline error", CancellationToken.None);
                            }
                            break;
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

        [JsonPropertyName("error")]
        public string? Error { get; set; }
    }
}
