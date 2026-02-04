using System;
using System.IO;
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
        public async Task StartAsync(string? microphoneDeviceId = null, CancellationToken cancellationToken = default)
        {
            if (isStarted)
            {
                throw new InvalidOperationException("Audio capture already started");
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
                microphoneWriter = new WaveFileWriter(tempMicrophonePath, microphoneWaveFormat);

                systemCapture.DataAvailable += (_, e) =>
                {
                    systemWriter?.Write(e.Buffer, 0, e.BytesRecorded);
                };

                microphoneCapture.DataAvailable += (_, e) =>
                {
                    microphoneWriter?.Write(e.Buffer, 0, e.BytesRecorded);
                };

                // Start both
                systemCapture.StartRecording();
                microphoneCapture.StartRecording();

                Log.Information("----------------->Start Audio Capture<----------------");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to start audio capture");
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
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error deleting temp system file");
            }

            try
            {
                if (!string.IsNullOrEmpty(tempMicrophonePath) && File.Exists(tempMicrophonePath))
                {
                    File.Delete(tempMicrophonePath);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error deleting temp microphone file");
            }

            // Clear the paths
            tempSystemPath = null;
            tempMicrophonePath = null;
        }

        private void DisposeWritersAndCaptures()
        {
            try { systemWriter?.Dispose(); } catch { }
            try { microphoneWriter?.Dispose(); } catch { }
            try { systemCapture?.Dispose(); } catch { }
            try { microphoneCapture?.Dispose(); } catch { }

            systemWriter = null;
            microphoneWriter = null;
            systemCapture = null;
            microphoneCapture = null;
        }

        public async Task AnalyzeCapturedFilesAsync()
        {
            var systemAnalysis = await Task.Run(() => AnalyzeWavFileAsync(tempSystemPath, "System"));
            var microphoneAnalysis = await Task.Run(() => AnalyzeWavFileAsync(tempMicrophonePath, "Microphone"));

            Log.Information("Recording parameters:\n" +
                           $"System length: {systemAnalysis.Length}\n" +
                           $"Microphone length: {microphoneAnalysis.Length}\n" +
                           $"\n" +
                           $"System file size: {systemAnalysis.FileSizeMB:F3} MB\n" +
                           $"Microphone file size: {microphoneAnalysis.FileSizeMB:F3} MB\n" +
                           $"\n" +
                           $"System sample rate: {systemAnalysis.SampleRate} Hz\n" +
                           $"Microphone sample rate: {microphoneAnalysis.SampleRate} Hz\n" +
                           $"\n" +
                           $"System channels: {systemAnalysis.Channels}\n" +
                           $"Microphone channels: {microphoneAnalysis.Channels}\n" +
                           $"\n" +
                           $"System bit depth: {systemAnalysis.BitDepth}\n" +
                           $"Microphone bit depth: {microphoneAnalysis.BitDepth}\n" +
                           $"\n" +
                           $"System format valid: {systemAnalysis.FormatValid}\n" +
                           $"Microphone format valid: {microphoneAnalysis.FormatValid}\n" +
                           $"\n" +
                           $"System zero samples: {systemAnalysis.ZeroSamplesPercentage:F1}%\n" +
                           $"Microphone zero samples: {microphoneAnalysis.ZeroSamplesPercentage:F1}%\n" +
                           $"\n" +
                           $"System sample range: {systemAnalysis.MinSample} to {systemAnalysis.MaxSample}\n" +
                           $"Microphone sample range: {microphoneAnalysis.MinSample} to {microphoneAnalysis.MaxSample}");
        }

        private WavAnalysisResult AnalyzeWavFileAsync(string? filePath, string fileType)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                return new WavAnalysisResult
                {
                    Length = "file not found",
                    FileSizeMB = 0,
                    SampleRate = 0,
                    Channels = 0,
                    BitDepth = 0,
                    FormatValid = false,
                    ZeroSamplesPercentage = 0,
                    MinSample = 0,
                    MaxSample = 0
                };
            }

            try
            {
                var fileInfo = new FileInfo(filePath);
                using var reader = new WaveFileReader(filePath);

                // Analyze first 1000 samples for statistics
                var buffer = new byte[Math.Min(2000, (int)reader.Length)]; // 1000 samples max
                var bytesRead = reader.Read(buffer, 0, buffer.Length);

                long totalSamples = 0;
                long zeroSamples = 0;
                long minSample = long.MaxValue;
                long maxSample = long.MinValue;

                for (int i = 0; i < bytesRead; i += 2)
                {
                    if (i + 1 >= bytesRead) break;
                    short sample = BitConverter.ToInt16(buffer, i);
                    totalSamples++;
                    if (sample == 0) zeroSamples++;
                    if (sample < minSample) minSample = sample;
                    if (sample > maxSample) maxSample = sample;
                }

                var zeroPercentage = totalSamples > 0 ? (zeroSamples * 100.0 / totalSamples) : 0;

                return new WavAnalysisResult
                {
                    Length = reader.TotalTime.ToString(@"hh\:mm\:ss"),
                    FileSizeMB = fileInfo.Length / (1024.0 * 1024.0),
                    SampleRate = reader.WaveFormat.SampleRate,
                    Channels = reader.WaveFormat.Channels,
                    BitDepth = reader.WaveFormat.BitsPerSample,
                    FormatValid = true, // If we got here without exception, format is valid
                    ZeroSamplesPercentage = zeroPercentage,
                    MinSample = minSample == long.MaxValue ? 0 : minSample,
                    MaxSample = maxSample == long.MinValue ? 0 : maxSample
                };
            }
            catch (Exception ex)
            {
                Log.Warning(ex, $"{fileType} WAV analysis failed");
                return new WavAnalysisResult
                {
                    Length = "analysis failed",
                    FileSizeMB = 0,
                    SampleRate = 0,
                    Channels = 0,
                    BitDepth = 0,
                    FormatValid = false,
                    ZeroSamplesPercentage = 0,
                    MinSample = 0,
                    MaxSample = 0
                };
            }
        }

        private class WavAnalysisResult
        {
            public string Length { get; set; } = "";
            public double FileSizeMB { get; set; }
            public int SampleRate { get; set; }
            public int Channels { get; set; }
            public int BitDepth { get; set; }
            public bool FormatValid { get; set; }
            public double ZeroSamplesPercentage { get; set; }
            public long MinSample { get; set; }
            public long MaxSample { get; set; }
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
