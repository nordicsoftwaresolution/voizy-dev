using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Serilog;
using Microsoft.Maui.Storage;
using maui_blazor_template.Services;
using NAudio.Wave;

namespace maui_blazor_template.Services.RecordingServices
{
    public static class AudioMixing
    {
        private static string GetRecordingsDirectory()
        {
#if DEBUG
            // In debug mode, save to project Recordings folder
            var projectDir = Path.GetDirectoryName(typeof(AudioMixing).Assembly.Location);
            if (projectDir != null)
            {
                // Go up to project root (assuming bin/Debug/net9.0-windows... structure)
                var rootDir = Path.GetFullPath(Path.Combine(projectDir, "..", "..", "..", ".."));
                return Path.Combine(rootDir, "Recordings");
            }
            // Fallback to current directory
            return Path.Combine(Directory.GetCurrentDirectory(), "Recordings");
#else
            // In production, use app data directory (LocalState for packaged apps)
            return Path.Combine(FileSystem.AppDataDirectory, "Recordings");
#endif
        }

        /// <summary>
        /// Extracts raw PCM data from WAV files and sends to Ubuntu server
        /// </summary>
        /// <param name="systemWavPath">Path to system audio WAV file</param>
        /// <param name="microphoneWavPath">Path to microphone audio WAV file</param>
        /// <param name="recordingTemplate">The recording template type</param>
        /// <param name="sessionId">The session ID for this recording</param>
        /// <returns>True if successfully sent to Ubuntu, false otherwise</returns>
        public static async Task<bool> SendRawPcmToUbuntuAsync(string systemWavPath, string microphoneWavPath, Settings settings, int? batchNumber = null, string? recordingTemplate = null, string? sessionId = null)
        {
            if (!File.Exists(systemWavPath))
            {
                Log.Error("System WAV file not found: {Path}", systemWavPath);
                throw new FileNotFoundException("System wav saknas", systemWavPath);
            }
            if (!File.Exists(microphoneWavPath))
            {
                Log.Error("Microphone WAV file not found: {Path}", microphoneWavPath);
                throw new FileNotFoundException("Mic wav saknas", microphoneWavPath);
            }

            if (batchNumber.HasValue)
            {
                Log.Information("Start RAW PCM processing | Batch {Batch}", batchNumber.Value);
            }
            else
            {
                Log.Information("Start RAW PCM processing");
            }

            var stopwatch = Stopwatch.StartNew();

            try
            {
                // Extract raw PCM data from WAV files
                var systemPcmData = ExtractPcmDataFromWav(systemWavPath);
                var microphonePcmData = ExtractPcmDataFromWav(microphoneWavPath);

                Log.Information("Extracted PCM data. System: {SystemSize} bytes, Microphone: {MicrophoneSize} bytes",
                    systemPcmData.Length, microphonePcmData.Length);

                // Convert to base64
                var (systemAudioBase64, microphoneAudioBase64) = Base64.CreateAudioBase64Strings(systemPcmData, microphonePcmData);

                // Send to Ubuntu server
                using var ubuntuApi = new UbuntuApi();
                var success = await ubuntuApi.SendAudioDataToUbuntuWithRetryAsync(systemAudioBase64, microphoneAudioBase64, recordingTemplate, sessionId);

                stopwatch.Stop();

                if (success)
                {
                    if (batchNumber.HasValue)
                    {
                        Log.Information("Successfully sent RAW PCM to Ubuntu | Batch {Batch} | Duration: {ElapsedMs}ms",
                            batchNumber.Value, stopwatch.ElapsedMilliseconds);
                    }
                    else
                    {
                        Log.Information("Successfully sent RAW PCM to Ubuntu | Duration: {ElapsedMs}ms",
                            stopwatch.ElapsedMilliseconds);
                    }
                }
                else
                {
                    Log.Error("Failed to send RAW PCM to Ubuntu after retries");
                }

                return success;
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                Log.Error(ex, "Failed to process and send RAW PCM data");
                return false;
            }
        }

        /// <summary>
        /// Legacy method - kept for compatibility but now sends raw PCM to Ubuntu instead of mixing
        /// </summary>
        public static async Task<string> MixAudioFilesAsync(string systemWavPath, string microphoneWavPath, string outputFileName, Settings settings, int? batchNumber = null, string? recordingTemplate = null, string? sessionId = null)
        {
            // Instead of mixing, just send raw PCM to Ubuntu
            var success = await SendRawPcmToUbuntuAsync(systemWavPath, microphoneWavPath, settings, batchNumber, recordingTemplate, sessionId);

            if (!success)
            {
                throw new InvalidOperationException("Failed to send raw PCM data to Ubuntu server");
            }

            // Return a dummy path since we're not creating mixed files anymore
            return "ubuntu_sent"; // This indicates the data was sent to Ubuntu
        }

        /// <summary>
        /// Extracts raw PCM data from a WAV file (removes WAV header, keeps only audio samples)
        /// </summary>
        /// <param name="wavFilePath">Path to the WAV file</param>
        /// <returns>Byte array containing raw PCM data</returns>
        private static byte[] ExtractPcmDataFromWav(string wavFilePath)
        {
            try
            {
                using var reader = new WaveFileReader(wavFilePath);
                var pcmData = new byte[reader.Length];

                // Read all data from the WAV file
                int bytesRead = reader.Read(pcmData, 0, pcmData.Length);

                if (bytesRead != pcmData.Length)
                {
                    Log.Warning("Expected to read {Expected} bytes but read {Actual} bytes from WAV file: {Path}",
                        pcmData.Length, bytesRead, wavFilePath);
                }

                Log.Information("Extracted PCM data from WAV file. Path: {Path}, Total bytes: {TotalBytes}, PCM bytes: {PcmBytes}, Sample rate: {SampleRate}, Channels: {Channels}, Bits per sample: {BitsPerSample}",
                    wavFilePath, new FileInfo(wavFilePath).Length, pcmData.Length, reader.WaveFormat.SampleRate, reader.WaveFormat.Channels, reader.WaveFormat.BitsPerSample);

                return pcmData;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to extract PCM data from WAV file: {Path}", wavFilePath);
                throw;
            }
        }
    }
}
