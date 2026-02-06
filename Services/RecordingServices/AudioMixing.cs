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

        public static async Task<string> MixAudioFilesAsync(string systemWavPath, string microphoneWavPath, string outputFileName, Settings settings, int? batchNumber = null)
        {
            if (!File.Exists(systemWavPath))
            {
                Log.Error($"System WAV file not found: {systemWavPath}");
                throw new FileNotFoundException("System wav saknas", systemWavPath);
            }
            if (!File.Exists(microphoneWavPath))
            {
                Log.Error($"Microphone WAV file not found: {microphoneWavPath}");
                throw new FileNotFoundException("Mic wav saknas", microphoneWavPath);
            }

            if (batchNumber.HasValue)
            {
                Log.Information("Start FFMPEG | Batch {Batch}", batchNumber.Value);
            }
            else
            {
                Log.Information("Start FFMPEG");
            }

            var ffmpegPath = ResolveFfmpegPath();
            if (!File.Exists(ffmpegPath))
            {
                Log.Error($"FFmpeg binary not found at {ffmpegPath}");
                throw new FileNotFoundException($"FFmpeg hittades inte på: {ffmpegPath}");
            }

            // Ensure Recordings directory exists
            var recordingsDir = GetRecordingsDirectory();
            try
            {
                Directory.CreateDirectory(recordingsDir);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to create recordings directory: {Path}", recordingsDir);
                throw;
            }

            var outputMixedAudioPath = Path.Combine(recordingsDir, outputFileName);

            // Enhanced FFmpeg arguments with format normalization and resampling for OGG Opus output
            var arguments = $"-v verbose -i \"{systemWavPath}\" -i \"{microphoneWavPath}\" " +
                           $"-filter_complex \"[0:a]aresample=16000:async=1[sys];[1:a]aresample=16000:async=1[mic];[sys][mic]amix=inputs=2:duration=longest,aresample=16000\" " +
                           $"-ac 1 -c:a libopus -b:a 24k \"{outputMixedAudioPath}\"";

            var startInfo = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            };

            var stopwatch = Stopwatch.StartNew();
            Process? process;
            try
            {
                process = Process.Start(startInfo);
                if (process == null)
                {
                    Log.Error("Failed to start FFmpeg process. FileName: {FileName}, Arguments: {Arguments}",
                        startInfo.FileName, startInfo.Arguments);
                    throw new InvalidOperationException("Failed to start FFmpeg process");
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to start FFmpeg process. FileName: {FileName}, Arguments: {Arguments}",
                    startInfo.FileName, startInfo.Arguments);
                throw;
            }

            // Start monitoring FFmpeg stderr output for detailed logging
            var stderrMonitor = Task.Run(async () =>
            {
                try
                {
                    using var reader = process.StandardError;
                    string? line;
                    while ((line = await reader.ReadLineAsync()) != null)
                    {
                        Log.Verbose("FFmpeg stderr: {Line}", line);
                    }
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Error monitoring FFmpeg stderr");
                }
            });

            using (process)
            {
                try
                {
                    await process.WaitForExitAsync().ConfigureAwait(false);
                    // Ensure stderr monitoring completes
                    await stderrMonitor.ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to wait for FFmpeg process exit");
                    throw;
                }

                if (process.ExitCode != 0)
                {
                    stopwatch.Stop();
                    string error;
                    try
                    {
                        error = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "Failed to read FFmpeg error output. ExitCode: {ExitCode}", process.ExitCode);
                        throw new InvalidOperationException($"FFmpeg failed with exit code {process.ExitCode}");
                    }
                    Log.Error("FFmpeg processing failed: {Error}", error);
                    throw new InvalidOperationException($"ffmpeg fel: {error}");
                }

                stopwatch.Stop();
            }

            // Check if we should save files
            bool shouldSave = !string.Equals(settings.RecordingSaveMode, "Notsave", StringComparison.OrdinalIgnoreCase);

            // Save individual source files if configured to save
            string? systemSavedPath = null;
            string? microphoneSavedPath = null;
            string? durationLog = null;

            if (shouldSave)
            {
                recordingsDir = GetRecordingsDirectory();
                var timestamp = DateTime.Now.ToString("dd-MM-yyyy-HH-mm-ss");

                // Save system audio file
                var systemFileName = $"System-{timestamp}.ogg";
                systemSavedPath = Path.Combine(recordingsDir, systemFileName);
                try
                {
                    File.Copy(systemWavPath, systemSavedPath, true);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to save system audio file. Source: {Source}, Destination: {Destination}",
                        systemWavPath, systemSavedPath);
                    throw;
                }

                // Save microphone audio file
                var microphoneFileName = $"Microphone-{timestamp}.ogg";
                microphoneSavedPath = Path.Combine(recordingsDir, microphoneFileName);
                try
                {
                    File.Copy(microphoneWavPath, microphoneSavedPath, true);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to save microphone audio file. Source: {Source}, Destination: {Destination}",
                        microphoneWavPath, microphoneSavedPath);
                    throw;
                }

                // Rename mixed file to include "Mixed" prefix
                var mixedFileName = $"Mixed-{timestamp}.ogg";
                var newMixedPath = Path.Combine(recordingsDir, mixedFileName);
                try
                {
                    File.Move(outputMixedAudioPath, newMixedPath, true);
                    outputMixedAudioPath = newMixedPath;
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to rename mixed audio file. Source: {Source}, Destination: {Destination}",
                        outputMixedAudioPath, newMixedPath);
                    throw;
                }

                // Prepare duration information for all saved files
                var systemMetadata = await ProbeAudioMetadataAsync(systemSavedPath).ConfigureAwait(false);
                var microphoneMetadata = await ProbeAudioMetadataAsync(microphoneSavedPath).ConfigureAwait(false);
                var mixedMetadata = await ProbeAudioMetadataAsync(newMixedPath).ConfigureAwait(false);

                var systemDuration = systemMetadata.DurationSeconds > 0
                    ? TimeSpan.FromSeconds(systemMetadata.DurationSeconds).ToString(@"hh\:mm\:ss")
                    : "unknown";
                var microphoneDuration = microphoneMetadata.DurationSeconds > 0
                    ? TimeSpan.FromSeconds(microphoneMetadata.DurationSeconds).ToString(@"hh\:mm\:ss")
                    : "unknown";
                var mixedDuration = mixedMetadata.DurationSeconds > 0
                    ? TimeSpan.FromSeconds(mixedMetadata.DurationSeconds).ToString(@"hh\:mm\:ss")
                    : "unknown";

                durationLog = $"System length: {systemDuration}\nMicrophone length: {microphoneDuration}\nMixed length: {mixedDuration}";
            }

            var metadata = await ProbeAudioMetadataAsync(outputMixedAudioPath).ConfigureAwait(false);
            var formatText = string.IsNullOrWhiteSpace(metadata.FormatName) ? "unknown" : metadata.FormatName;
            var sampleRateText = metadata.SampleRate > 0
                ? $"{metadata.SampleRate} Hz"
                : "unknown";
            var channelsText = metadata.Channels > 0
                ? metadata.Channels.ToString(CultureInfo.InvariantCulture)
                : "unknown";
            var codecText = string.IsNullOrWhiteSpace(metadata.Codec) ? "unknown" : metadata.Codec;
            var bitrateText = string.IsNullOrWhiteSpace(metadata.Bitrate) ? "unknown" : metadata.Bitrate;
            var sizeMB = metadata.SizeBytes / (1024.0 * 1024.0);
            var sizeText = $"{sizeMB.ToString("0.###", CultureInfo.InvariantCulture)} MB";

            var metadataLog = durationLog != null
                ? $"{Environment.NewLine}{durationLog}{Environment.NewLine}File format: {formatText}{Environment.NewLine}File size: {sizeText}{Environment.NewLine}Sample rate: {sampleRateText}{Environment.NewLine}Channels: {channelsText}{Environment.NewLine}Codec: {codecText}{Environment.NewLine}Bitrate: {bitrateText}{Environment.NewLine}Audio stream count: {metadata.AudioStreamCount}"
                : $"{Environment.NewLine}File format: {formatText}{Environment.NewLine}File size: {sizeText}{Environment.NewLine}Sample rate: {sampleRateText}{Environment.NewLine}Channels: {channelsText}{Environment.NewLine}Codec: {codecText}{Environment.NewLine}Bitrate: {bitrateText}{Environment.NewLine}Audio stream count: {metadata.AudioStreamCount}";

            var elapsedTime = stopwatch.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + "ms";

            if (batchNumber.HasValue)
            {
                Log.Information("Done ffmpeg {ElapsedTime} | Batch {Batch}{Metadata}", elapsedTime, batchNumber.Value, metadataLog);
            }
            else
            {
                Log.Information("Done ffmpeg {ElapsedTime}{Metadata}", elapsedTime, metadataLog);
            }

            return outputMixedAudioPath;
        }

        private static string ResolveFfmpegPath()
        {
            // Try app resources: Resources/FFMPEG/ffmpeg.exe
            var baseDir = AppContext.BaseDirectory;
            var candidate1 = Path.GetFullPath(Path.Combine(baseDir, "Resources", "FFMPEG", "ffmpeg.exe"));
            if (File.Exists(candidate1)) return candidate1;

            // Try relative to app directory
            var candidate2 = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "Resources", "FFMPEG", "ffmpeg.exe"));
            if (File.Exists(candidate2)) return candidate2;

            return candidate1; // default
        }

        private static string ResolveFfprobePath()
        {
            var ffmpegPath = ResolveFfmpegPath();
            var ffmpegDir = Path.GetDirectoryName(ffmpegPath);

            Log.Verbose($"FFmpeg path resolved to: {ffmpegPath}");
            Log.Verbose($"FFmpeg directory: {ffmpegDir}");

            if (!string.IsNullOrWhiteSpace(ffmpegDir))
            {
                var candidate = Path.Combine(ffmpegDir, "ffprobe.exe");
                Log.Verbose($"Trying ffprobe at: {candidate}, exists: {File.Exists(candidate)}");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            var fallbackCandidate = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "Resources", "FFMPEG", "ffprobe.exe"));
            Log.Verbose($"Trying ffprobe fallback at: {fallbackCandidate}, exists: {File.Exists(fallbackCandidate)}");
            if (File.Exists(fallbackCandidate))
            {
                return fallbackCandidate;
            }

            var baseDirCandidate = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Resources", "FFMPEG", "ffprobe.exe"));
            Log.Verbose($"Trying ffprobe in BaseDirectory at: {baseDirCandidate}, exists: {File.Exists(baseDirCandidate)}");
            if (File.Exists(baseDirCandidate))
            {
                return baseDirCandidate;
            }

            Log.Warning("FFprobe not found, falling back to system PATH");
            return "ffprobe";
        }

        private static async Task<AudioFileMetadata> ProbeAudioMetadataAsync(string filePath)
        {
            var fileInfo = new FileInfo(filePath);
            var defaultMetadata = new AudioFileMetadata(
                FormatName: "unknown",
                DurationSeconds: 0,
                SizeBytes: fileInfo.Exists ? fileInfo.Length : 0,
                SampleRate: 0,
                Channels: 0,
                Codec: "unknown",
                AudioStreamCount: 0,
                Bitrate: "unknown");

            var ffprobePath = ResolveFfprobePath();
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = ffprobePath,
                    Arguments = $"-v error -print_format json -show_format -show_streams \"{filePath}\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var process = Process.Start(startInfo);
                if (process == null)
                {
                    Log.Warning("FFprobe process could not be started for {Path}", filePath);
                    return defaultMetadata;
                }

                var outputTask = process.StandardOutput.ReadToEndAsync();
                var errorTask = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync().ConfigureAwait(false);
                var output = await outputTask.ConfigureAwait(false);
                var error = await errorTask.ConfigureAwait(false);

                if (process.ExitCode != 0)
                {
                    Log.Warning("FFprobe returned exit code {ExitCode}: {Error}", process.ExitCode, error.Trim());
                    return defaultMetadata;
                }

                if (string.IsNullOrWhiteSpace(output))
                {
                    Log.Warning("FFprobe produced no output for {Path}", filePath);
                    return defaultMetadata;
                }

                JsonDocument document;
                try
                {
                    document = JsonDocument.Parse(output);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Failed to parse FFprobe JSON output for {Path}. OutputLength: {Length}",
                        filePath, output?.Length ?? 0);
                    return defaultMetadata;
                }

                using (document)
                {
                    var root = document.RootElement;
                var formatName = "unknown";
                double duration = 0;
                long size = defaultMetadata.SizeBytes;
                int sampleRate = 0;
                int channels = 0;
                var codec = "unknown";
                var audioStreamCount = 0;
                var bitrate = "unknown";

                if (root.TryGetProperty("format", out var formatElement))
                {
                    if (formatElement.TryGetProperty("format_name", out var formatNameElement))
                    {
                        formatName = formatNameElement.GetString() ?? "unknown";
                    }

                    if (formatElement.TryGetProperty("duration", out var durationElement) &&
                        double.TryParse(durationElement.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedDuration))
                    {
                        duration = parsedDuration;
                    }

                    if (formatElement.TryGetProperty("size", out var sizeElement) &&
                        long.TryParse(sizeElement.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSize))
                    {
                        size = parsedSize;
                    }

                    if (formatElement.TryGetProperty("bit_rate", out var bitrateElement))
                    {
                        bitrate = bitrateElement.GetString() ?? "unknown";
                    }
                }

                if (root.TryGetProperty("streams", out var streamsElement) && streamsElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var stream in streamsElement.EnumerateArray())
                    {
                        if (!stream.TryGetProperty("codec_type", out var codecTypeProp) ||
                            !string.Equals(codecTypeProp.GetString(), "audio", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        audioStreamCount++;

                        if (sampleRate == 0 &&
                            stream.TryGetProperty("sample_rate", out var sampleRateProp) &&
                            int.TryParse(sampleRateProp.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSampleRate))
                        {
                            sampleRate = parsedSampleRate;
                        }

                        if (channels == 0 &&
                            stream.TryGetProperty("channels", out var channelsProp) &&
                            channelsProp.TryGetInt32(out var parsedChannels))
                        {
                            channels = parsedChannels;
                        }

                        if (string.Equals(codec, "unknown", StringComparison.OrdinalIgnoreCase) &&
                            stream.TryGetProperty("codec_name", out var codecProp))
                        {
                            codec = codecProp.GetString() ?? "unknown";
                        }
                    }
                }

                    return new AudioFileMetadata(formatName, duration, size, sampleRate, channels, codec, audioStreamCount, bitrate);
                }
            }
            catch (Exception ex)
            {
                Log.Warning("Failed to probe audio metadata for {Path}: {Message}", filePath, ex.Message);
                return defaultMetadata;
            }
        }

        private sealed record AudioFileMetadata(
            string FormatName,
            double DurationSeconds,
            long SizeBytes,
            int SampleRate,
            int Channels,
            string Codec,
            int AudioStreamCount,
            string Bitrate);
    }
}
