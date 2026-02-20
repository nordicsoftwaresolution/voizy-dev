using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using Serilog;
using maui_blazor_template.Services;

namespace maui_blazor_template.Services.MeetingRecordingServices
{
    public sealed class MeetingAudioCapture : IAsyncDisposable
    {
        private WasapiLoopbackCapture? systemCapture;
        private WaveFileWriter? systemWriter;
        private WaveInEvent? microphoneCapture;
        private WaveFileWriter? microphoneWriter;

        private string? tempSystemPath;
        private string? tempMicrophonePath;

        public string? TempSystemPath => tempSystemPath;
        public string? TempMicrophonePath => tempMicrophonePath;

        public bool IsRunning => isStarted;

        private volatile bool isStarted;

#pragma warning disable CS1998 // Async method lacks 'await' operators and will run synchronously
        public async Task StartAsync(string? microphoneDeviceId = null, string? sessionId = null, CancellationToken cancellationToken = default)
        {
            if (isStarted)
            {
                throw new InvalidOperationException("Meeting audio capture already started");
            }
            isStarted = true;

            // Use temp files while writing, then move on stop to avoid half-written finals
            tempSystemPath = Path.GetTempFileName();
            tempMicrophonePath = Path.GetTempFileName();

            try
            {
                // System capture with its native format
                systemCapture = new WasapiLoopbackCapture();
                var systemWaveFormat = systemCapture.WaveFormat;
                systemWriter = new WaveFileWriter(tempSystemPath, systemWaveFormat);

                // Determine microphone device number
                int micDeviceNumber = -1; // Default device
                if (!string.IsNullOrEmpty(microphoneDeviceId))
                {
                    // Try to find the device by its ID
                    bool deviceFound = false;
                    for (int i = 0; i < WaveIn.DeviceCount; i++)
                    {
                        try
                        {
                            var capabilities = WaveIn.GetCapabilities(i);
                            // Note: This is a simplified mapping. In a real implementation,
                            // you might need to maintain a mapping between device IDs and device numbers
                            if (capabilities.ProductName.Contains(microphoneDeviceId) ||
                                capabilities.ProductGuid.ToString().Contains(microphoneDeviceId))
                            {
                                micDeviceNumber = i;
                                deviceFound = true;
                                break;
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.Warning(ex, "Failed to get capabilities for microphone device {DeviceIndex} during device selection", i);
                            // Continue with other devices
                        }
                    }

                    if (!deviceFound)
                    {
                        Log.Warning("Requested microphone device '{DeviceId}' not found, using default device", microphoneDeviceId);
                    }
                }

                // Microphone with its own safe default format (44.1kHz, 16-bit, mono)
                microphoneCapture = new WaveInEvent
                {
                    DeviceNumber = micDeviceNumber,
                    WaveFormat = new WaveFormat(44100, 16, 1) // 44.1kHz, 16-bit, mono
                };
                var microphoneWaveFormat = microphoneCapture.WaveFormat;
                microphoneWriter = new WaveFileWriter(tempMicrophonePath, microphoneWaveFormat);

                systemCapture.DataAvailable += (_, e) =>
                {
                    try
                    {
                        systemWriter?.Write(e.Buffer, 0, e.BytesRecorded);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "Failed to write system audio data to file");
                    }
                };

                microphoneCapture.DataAvailable += (_, e) =>
                {
                    try
                    {
                        microphoneWriter?.Write(e.Buffer, 0, e.BytesRecorded);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "Failed to write microphone audio data to file");
                    }
                };

                // Start both
                systemCapture.StartRecording();
                microphoneCapture.StartRecording();

          
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to start meeting audio capture");
                DisposeWritersAndCaptures();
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

            if (systemCapture is not null)
            {
                systemCapture.StopRecording();
            }
            else
            {
                Log.Warning("Meeting system capture was null during stop");
            }

            if (microphoneCapture is not null)
            {
                microphoneCapture.StopRecording();
            }
            else
            {
                Log.Warning("Meeting microphone capture was null during stop");
            }

            // Ensure disposals finish and files are flushed
            await Task.Run(() =>
            {
                DisposeWritersAndCaptures();
            }).ConfigureAwait(false);

           
        }



        public void DeleteTempFiles()
        {
            // Force deletion of temporary files
            try
            {
                if (!string.IsNullOrEmpty(tempSystemPath) && File.Exists(tempSystemPath))
                {
                    File.Delete(tempSystemPath);
                    Log.Verbose($"Deleted temp meeting system file: {tempSystemPath}");
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error deleting temp meeting system file");
            }

            try
            {
                if (!string.IsNullOrEmpty(tempMicrophonePath) && File.Exists(tempMicrophonePath))
                {
                    File.Delete(tempMicrophonePath);
                    Log.Verbose($"Deleted temp meeting microphone file: {tempMicrophonePath}");
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error deleting temp meeting microphone file");
            }

            // Clear the paths
            tempSystemPath = null;
            tempMicrophonePath = null;
        }


        private void DisposeWritersAndCaptures()
        {
            try { systemWriter?.Dispose(); } catch (Exception ex) { Log.Error(ex, "Error disposing system audio writer"); }
            try { microphoneWriter?.Dispose(); } catch (Exception ex) { Log.Error(ex, "Error disposing microphone audio writer"); }
            try { systemCapture?.Dispose(); } catch (Exception ex) { Log.Error(ex, "Error disposing system audio capture"); }
            try { microphoneCapture?.Dispose(); } catch (Exception ex) { Log.Error(ex, "Error disposing microphone audio capture"); }

            systemWriter = null;
            microphoneWriter = null;
            systemCapture = null;
            microphoneCapture = null;
        }



        public async ValueTask DisposeAsync()
        {
            if (isStarted)
            {
                await StopAsync();
            }
            DisposeWritersAndCaptures();
        }
    }
}