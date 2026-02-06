using System;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using maui_blazor_template.Services.RecordingServices.Database;

namespace maui_blazor_template.Services.RecordingServices
{
    public class RecordingPipeline : IAsyncDisposable
    {
        private AudioCapture? audioCapture;
        private bool isRecording = false;
        private string? currentMicrophoneId;

        // Constructor parameters kept for UI compatibility - not used in WebSocket streaming
        private readonly Authentication _authentication;
        private readonly UserData _userData;
        private readonly ProfileData _profileData;
        private readonly Settings _settings;

        public bool IsRecording => isRecording;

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

        public async Task StopAndSaveRecordingAsync(string conversationName = "", string? recordingLength = null, string? recordingName = null, string? recordingTemplate = null, Action? onSuccess = null)
        {
            if (!isRecording || audioCapture == null)
            {
                throw new InvalidOperationException("No recording in progress");
            }

            Log.Information("Stop Recording Pipeline (WebSocket streaming)");

            try
            {
                // Stop audio capture (this will close WebSocket and signal end of recording)
                await audioCapture.StopAsync();

                Log.Information("Recording stopped successfully - raw PCM data streamed to server");

                // Call success callback
                onSuccess?.Invoke();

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

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (audioCapture != null)
                {
                    await audioCapture.DisposeAsync();
                    audioCapture = null;
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to dispose audio capture resources");
                // Don't rethrow - disposal errors shouldn't break the app
            }
            finally
            {
                isRecording = false;
            }
        }
    }
}
