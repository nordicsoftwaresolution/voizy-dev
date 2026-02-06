using System;
using System.IO;
using Serilog;

namespace maui_blazor_template.Services.RecordingServices
{
    public static class Base64
    {
        /// <summary>
        /// Converts a WAV file to base64 encoded string
        /// </summary>
        /// <param name="wavFilePath">Path to the WAV file</param>
        /// <returns>Base64 encoded string of the audio data</returns>
        public static string ConvertWavToBase64(string wavFilePath)
        {
            if (!File.Exists(wavFilePath))
            {
                Log.Error("WAV file not found for base64 conversion: {Path}", wavFilePath);
                throw new FileNotFoundException("WAV file not found", wavFilePath);
            }

            try
            {
                var fileBytes = File.ReadAllBytes(wavFilePath);
                var base64String = Convert.ToBase64String(fileBytes);

                Log.Information("Converted WAV file to base64. File: {Path}, Size: {Size} bytes, Base64 length: {Base64Length}",
                    wavFilePath, fileBytes.Length, base64String.Length);

                return base64String;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to convert WAV file to base64: {Path}", wavFilePath);
                throw;
            }
        }

        /// <summary>
        /// Converts byte array to base64 encoded string
        /// </summary>
        /// <param name="audioBytes">Raw audio bytes</param>
        /// <returns>Base64 encoded string</returns>
        public static string ConvertBytesToBase64(byte[]? audioBytes)
        {
            if (audioBytes == null || audioBytes.Length == 0)
            {
                Log.Warning("Empty or null audio bytes provided for base64 conversion");
                return string.Empty;
            }

            try
            {
                var base64String = Convert.ToBase64String(audioBytes);
                Log.Information("Converted audio bytes to base64. Size: {Size} bytes, Base64 length: {Base64Length}",
                    audioBytes.Length, base64String.Length);
                return base64String;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to convert audio bytes to base64");
                throw;
            }
        }

        /// <summary>
        /// Creates base64 strings for both system and microphone audio files
        /// </summary>
        /// <param name="systemWavPath">Path to system audio WAV file</param>
        /// <param name="microphoneWavPath">Path to microphone audio WAV file</param>
        /// <returns>Tuple containing base64 strings for system and microphone audio</returns>
        public static (string systemAudioBase64, string microphoneAudioBase64) CreateAudioBase64Strings(string systemWavPath, string microphoneWavPath)
        {
            Log.Information("Creating base64 strings for audio files. System: {SystemPath}, Microphone: {MicrophonePath}",
                systemWavPath, microphoneWavPath);

            var systemAudioBase64 = ConvertWavToBase64(systemWavPath);
            var microphoneAudioBase64 = ConvertWavToBase64(microphoneWavPath);

            return (systemAudioBase64, microphoneAudioBase64);
        }

        /// <summary>
        /// Creates base64 strings for both system and microphone audio byte arrays
        /// </summary>
        /// <param name="systemAudioBytes">System audio raw bytes</param>
        /// <param name="microphoneAudioBytes">Microphone audio raw bytes</param>
        /// <returns>Tuple containing base64 strings for system and microphone audio</returns>
        public static (string systemAudioBase64, string microphoneAudioBase64) CreateAudioBase64Strings(byte[]? systemAudioBytes, byte[]? microphoneAudioBytes)
        {
            Log.Information("Creating base64 strings for audio byte arrays. System size: {SystemSize} bytes, Microphone size: {MicrophoneSize} bytes",
                systemAudioBytes?.Length ?? 0, microphoneAudioBytes?.Length ?? 0);

            var systemAudioBase64 = ConvertBytesToBase64(systemAudioBytes ?? Array.Empty<byte>());
            var microphoneAudioBase64 = ConvertBytesToBase64(microphoneAudioBytes ?? Array.Empty<byte>());

            return (systemAudioBase64, microphoneAudioBase64);
        }
    }
}