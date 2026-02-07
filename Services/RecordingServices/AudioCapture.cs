using System;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using Serilog;
using maui_blazor_template.Services;

namespace maui_blazor_template.Services.RecordingServices
{
    public sealed class AudioCapture : IAsyncDisposable
    {
        private WasapiLoopbackCapture? systemCapture;
        private WaveInEvent? microphoneCapture;
        private ClientWebSocket? systemWebSocket;
        private ClientWebSocket? microphoneWebSocket;
        private CancellationTokenSource? webSocketCts;

        public bool IsRunning => isStarted &&
            (systemWebSocket?.State == WebSocketState.Open ||
             microphoneWebSocket?.State == WebSocketState.Open);

        private volatile bool isStarted;

        public async Task StartAsync(string? microphoneDeviceId = null, string? sessionId = null, CancellationToken cancellationToken = default)
        {
            if (isStarted)
            {
                throw new InvalidOperationException("Audio capture already started");
            }
            isStarted = true;

            try
            {
                // Connect to WebSockets first
                await ConnectWebSocketsAsync(sessionId, cancellationToken);

                // System capture with its native format
                systemCapture = new WasapiLoopbackCapture();
                var systemWaveFormat = systemCapture.WaveFormat;

                // Determine microphone device number
                int micDeviceNumber = -1; // Default device
                if (!string.IsNullOrEmpty(microphoneDeviceId))
                {
                    // Try to find the device by its ID
                    for (int i = 0; i < WaveIn.DeviceCount; i++)
                    {
                        var capabilities = WaveIn.GetCapabilities(i);
                        // Note: This is a simplified mapping. In a real implementation,
                        // you might need to maintain a mapping between device IDs and device numbers
                        if (capabilities.ProductName.Contains(microphoneDeviceId) ||
                            capabilities.ProductGuid.ToString().Contains(microphoneDeviceId))
                        {
                            micDeviceNumber = i;
                            break;
                        }
                    }
                }

                // Microphone with its own safe default format (44.1kHz, 16-bit, mono)
                microphoneCapture = new WaveInEvent
                {
                    DeviceNumber = micDeviceNumber,
                    WaveFormat = new WaveFormat(44100, 16, 1) // 44.1kHz, 16-bit, mono
                };
                var microphoneWaveFormat = microphoneCapture.WaveFormat;

                // Stream raw PCM data to separate WebSockets
                systemCapture.DataAvailable += async (_, e) =>
                {
                    await SendSystemAudioDataAsync(e.Buffer, 0, e.BytesRecorded, cancellationToken);
                };

                microphoneCapture.DataAvailable += async (_, e) =>
                {
                    await SendMicrophoneAudioDataAsync(e.Buffer, 0, e.BytesRecorded, cancellationToken);
                };

                // Start both captures
                systemCapture.StartRecording();
                microphoneCapture.StartRecording();

                Log.Information("----------------->Start Audio Capture (WebSocket streaming)<----------------");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to start audio capture");
                await DisposeAsync();
                throw;
            }
        }
#pragma warning restore CS1998 // Async method lacks 'await' operators and will run synchronously

        public async Task StopAsync()
        {
            if (!isStarted)
            {
                return;
            }
            isStarted = false;

            // Stop audio captures
            if (systemCapture is not null)
            {
                systemCapture.StopRecording();
            }
            else
            {
                Log.Warning("System capture was null during stop");
            }

            if (microphoneCapture is not null)
            {
                microphoneCapture.StopRecording();
            }
            else
            {
                Log.Warning("Microphone capture was null during stop");
            }

            // Send stop signal to WebSockets and close connections
            await StopWebSocketsAsync();
        }

        private async Task ConnectWebSocketsAsync(string? sessionId, CancellationToken cancellationToken)
        {
            webSocketCts = new CancellationTokenSource();

            // Use provided session ID or generate one
            var actualSessionId = sessionId ?? DateTime.UtcNow.ToString("dd_MM_yyyy-HH_mm");

            // Connect to system audio WebSocket
            systemWebSocket = new ClientWebSocket();
            var systemUri = new Uri($"wss://api.voizy.se/ws/system/{actualSessionId}");

            try
            {
                Log.Information("Connecting to system WebSocket: {Uri}", systemUri);
                await systemWebSocket.ConnectAsync(systemUri, cancellationToken);
                Log.Information("System WebSocket connected successfully");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to connect to system WebSocket");
                throw;
            }

            // Connect to microphone audio WebSocket
            microphoneWebSocket = new ClientWebSocket();
            var microphoneUri = new Uri($"wss://api.voizy.se/ws/microphone/{actualSessionId}");

            try
            {
                Log.Information("Connecting to microphone WebSocket: {Uri}", microphoneUri);
                await microphoneWebSocket.ConnectAsync(microphoneUri, cancellationToken);
                Log.Information("Microphone WebSocket connected successfully");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to connect to microphone WebSocket");
                // Close system WebSocket if microphone fails
                await systemWebSocket.CloseAsync(WebSocketCloseStatus.InternalServerError, "Microphone WebSocket failed", CancellationToken.None);
                throw;
            }
        }

        private async Task SendSystemAudioDataAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            await SendAudioDataToWebSocketAsync(systemWebSocket, buffer, offset, count, cancellationToken, "system");
        }

        private async Task SendMicrophoneAudioDataAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            await SendAudioDataToWebSocketAsync(microphoneWebSocket, buffer, offset, count, cancellationToken, "microphone");
        }

        private async Task SendAudioDataToWebSocketAsync(ClientWebSocket? webSocket, byte[] buffer, int offset, int count, CancellationToken cancellationToken, string audioType)
        {
            if (webSocket?.State != WebSocketState.Open)
            {
                Log.Warning("{AudioType} WebSocket not connected, cannot send audio data", audioType);
                return;
            }

            try
            {
                // Create a segment of the buffer to send
                var segment = new ArraySegment<byte>(buffer, offset, count);
                await webSocket.SendAsync(segment, WebSocketMessageType.Binary, true, cancellationToken);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to send {AudioType} audio data via WebSocket", audioType);
                // Don't throw here - we don't want audio capture to fail due to network issues
            }
        }

        private async Task StopWebSocketsAsync()
        {
            var stopTasks = new List<Task>();

            // Stop system WebSocket
            if (systemWebSocket != null)
            {
                stopTasks.Add(StopWebSocketAsync(systemWebSocket, "system"));
            }

            // Stop microphone WebSocket
            if (microphoneWebSocket != null)
            {
                stopTasks.Add(StopWebSocketAsync(microphoneWebSocket, "microphone"));
            }

            // Wait for both to complete
            await Task.WhenAll(stopTasks);

            webSocketCts?.Cancel();
        }

        private async Task StopWebSocketAsync(ClientWebSocket webSocket, string audioType)
        {
            try
            {
                // Send a text message to signal end of recording
                var endMessage = new ArraySegment<byte>(System.Text.Encoding.UTF8.GetBytes("stop"));
                await webSocket.SendAsync(endMessage, WebSocketMessageType.Text, true, CancellationToken.None);

                // Close the WebSocket
                await webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Recording stopped", CancellationToken.None);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error closing {AudioType} WebSocket", audioType);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (isStarted)
            {
                await StopAsync();
            }

            // Dispose WebSockets
            if (systemWebSocket != null)
            {
                try
                {
                    systemWebSocket.Dispose();
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Error disposing system WebSocket");
                }
                systemWebSocket = null;
            }

            if (microphoneWebSocket != null)
            {
                try
                {
                    microphoneWebSocket.Dispose();
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Error disposing microphone WebSocket");
                }
                microphoneWebSocket = null;
            }

            // Dispose cancellation token
            webSocketCts?.Dispose();
            webSocketCts = null;

            // Dispose audio captures
            try { systemCapture?.Dispose(); } catch { }
            try { microphoneCapture?.Dispose(); } catch { }

            systemCapture = null;
            microphoneCapture = null;
        }
    }
}
