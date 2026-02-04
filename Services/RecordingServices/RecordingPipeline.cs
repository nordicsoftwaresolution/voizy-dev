using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Microsoft.Maui.Storage;
using maui_blazor_template.Services.RecordingServices.AI;
using maui_blazor_template.Services.RecordingServices.Database;

namespace maui_blazor_template.Services.RecordingServices
{
    public class RecordingPipeline : IAsyncDisposable
    {
        private AudioCapture? audioCapture;
        private bool isRecording = false;
        private string? currentMicrophoneId;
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

            // Start timing the entire pipeline
            var pipelineStopwatch = System.Diagnostics.Stopwatch.StartNew();

            Log.Information("Start Recording Pipeline");

            // Declare variables that need to be accessible in catch block
            string? mixedAudioPath = null;

            try
            {
                // Stop audio capture
                try
                {
                    await audioCapture.StopAsync();
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to stop audio capture during pipeline shutdown");
                    // Continue with cleanup even if stop fails
                }

                // Analyze WAV files before processing
                await audioCapture.AnalyzeCapturedFilesAsync();

                // Generate output filename
                var timestamp = DateTime.Now.ToString("dd-MM-yyyy-HH-mm-ss");
                var safeName = string.IsNullOrWhiteSpace(conversationName)
                    ? "Recording"
                    : string.Join("-", conversationName.Split(Path.GetInvalidFileNameChars()));
                var outputFileName = $"{safeName}-{timestamp}.ogg";

                // Mix the audio files
                string? audioSignedUrl = null;
                if (audioCapture.TempSystemPath != null && audioCapture.TempMicrophonePath != null)
                {
                    try
                    {
                        mixedAudioPath = await AudioMixing.MixAudioFilesAsync(
                            audioCapture.TempSystemPath,
                            audioCapture.TempMicrophonePath,
                            outputFileName,
                            _settings);

                        // Upload to bucket and get signed URL
                        if (mixedAudioPath != null && File.Exists(mixedAudioPath))
                        {
                            var bucketUpload = new AudioBucketUpload();
                            audioSignedUrl = await bucketUpload.UploadFileAndGetSignedUrlAsync(mixedAudioPath);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "Failed to mix and upload audio files. SystemPath: {SystemPath}, MicrophonePath: {MicrophonePath}",
                            audioCapture.TempSystemPath, audioCapture.TempMicrophonePath);
                        // Continue processing even if upload fails - transcription might still work
                    }

                    // Call success callback
                    onSuccess?.Invoke();
                }

                // Transcribe the mixed audio using signed URL
                if (audioSignedUrl != null)
                {
                    var groqWhisper = new maui_blazor_template.Services.RecordingServices.AI.GroqWhisper();
                    string? transcription;
                    try
                    {
                        transcription = await groqWhisper.TranscribeAsync(audioSignedUrl);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "Failed to transcribe audio. SignedUrl: {SignedUrl}", audioSignedUrl);
                        transcription = null;
                    }

                    if (!string.IsNullOrEmpty(transcription))
                    {
                        // Run AI extractions in parallel
                        var contactCause = new ContactCause();
                        var planExtraction = new PlanExtraction();
                        var symptomsExtraction = new SymptomsExtraction();

                        var contactCauseTask = Task.Run(() => contactCause.ExtractContactCauseAsync(transcription, recordingTemplate));
                        var planExtractionTask = Task.Run(() => planExtraction.ExtractPlanAsync(transcription, recordingTemplate));
                        var symptomsExtractionTask = Task.Run(() => symptomsExtraction.ExtractSymptomsAsync(transcription, recordingTemplate));

                        // Wait for all AI processing to complete
                        await Task.WhenAll(contactCauseTask, planExtractionTask, symptomsExtractionTask);

                        string? contactCauseResult = null, planExtractionResult = null, symptomsExtractionResult = null;

                        try { contactCauseResult = await contactCauseTask; }
                        catch (Exception ex) { Log.Error(ex, "Failed to extract contact cause from transcription"); }

                        try { planExtractionResult = await planExtractionTask; }
                        catch (Exception ex) { Log.Error(ex, "Failed to extract plan from transcription"); }

                        try { symptomsExtractionResult = await symptomsExtractionTask; }
                        catch (Exception ex) { Log.Error(ex, "Failed to extract symptoms from transcription"); }

                        // Save everything to database in one insert
                        var databaseInsert = new DatabaseInsert(_authentication, _userData, _profileData);
                        try
                        {
                            await databaseInsert.InsertRecordingAsync(
                                transcription,
                                contactCauseResult,
                                symptomsExtractionResult,
                                planExtractionResult,
                                recordingLength,
                                recordingName,
                                recordingTemplate,
                                () => {
                                    // Log total pipeline time when database insert completes
                                    pipelineStopwatch.Stop();
                                    Log.Information("----------------->Done Recording Pipeline {ElapsedMs}ms<----------------", pipelineStopwatch.ElapsedMilliseconds);

                                    // Clean up the local mixed audio file and any related temp files after database insert (only if save mode is disabled)
                                    CleanupMixedAudioFile(mixedAudioPath, _settings);

                                    onSuccess?.Invoke();
                                }
                            );
                        }
                        catch (Exception ex)
                        {
                            Log.Error(ex, "Failed to save recording to database. TranscriptionLength: {Length}, HasContactCause: {HasContactCause}, HasPlan: {HasPlan}, HasSymptoms: {HasSymptoms}",
                                transcription?.Length ?? 0, !string.IsNullOrEmpty(contactCauseResult), !string.IsNullOrEmpty(planExtractionResult), !string.IsNullOrEmpty(symptomsExtractionResult));
                            throw;
                        }
                    }
                    else
                    {
                        // Transcription failed, but still call success for UI consistency.
                        pipelineStopwatch.Stop();
                        Log.Information("Done Recording Pipeline {ElapsedMs}ms (transcription failed)", pipelineStopwatch.ElapsedMilliseconds);
                        onSuccess?.Invoke();
                    }

                    // Clean up the local mixed audio file after upload and transcription (only if save mode is disabled)
                    CleanupMixedAudioFile(mixedAudioPath, _settings);
                }
                else
                {
                    // No mixed audio, but still call success for consistency
                    pipelineStopwatch.Stop();
                    Log.Information("Done Recording Pipeline {ElapsedMs}ms (no mixed audio)", pipelineStopwatch.ElapsedMilliseconds);
                    onSuccess?.Invoke();

                    // Clean up the local mixed audio file if they exist (only if save mode is disabled)
                    CleanupMixedAudioFile(mixedAudioPath, _settings);
                }

                isRecording = false;
            }
            catch (Exception ex)
            {
                pipelineStopwatch.Stop();
                Log.Error(ex, "Failed to stop and save recording after {ElapsedMs}ms", pipelineStopwatch.ElapsedMilliseconds);

                // Clean up the local mixed audio file on error (only if save mode is disabled)
                CleanupMixedAudioFile(mixedAudioPath, _settings);

                throw;
            }
            finally
            {
                // Clean up temp files
                audioCapture?.DeleteTempFiles();
                await DisposeAsync();
            }
        }

        private static void CleanupMixedAudioFile(string? mixedAudioPath, Settings settings)
        {
            if (mixedAudioPath != null)
            {
                try
                {
                    // Only delete the main mixed file if save mode is disabled
                    bool shouldSave = !string.Equals(settings.RecordingSaveMode, "Notsave", StringComparison.OrdinalIgnoreCase);

                    if (!shouldSave && File.Exists(mixedAudioPath))
                    {
                        File.Delete(mixedAudioPath);
                    }
                    else if (shouldSave)
                    {
                        Log.Verbose($"Keeping mixed audio file due to save mode: {mixedAudioPath}");
                    }

                    // Also clean up any .wav files with the same base name (FFmpeg temp files) regardless of save mode
                    var wavPath = Path.ChangeExtension(mixedAudioPath, ".wav");
                    if (File.Exists(wavPath))
                    {
                        File.Delete(wavPath);
                        Log.Verbose($"Deleted temp wav file: {wavPath}");
                    }
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Failed to delete audio files: {Path}", mixedAudioPath);
                }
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
