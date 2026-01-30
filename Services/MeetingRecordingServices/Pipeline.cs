using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using maui_blazor_template.Services.RecordingServices;
using maui_blazor_template.Services.RecordingServices.Database;
using maui_blazor_template.Services.MeetingRecordingServices.AI;
using maui_blazor_template.Services.MeetingRecordingServices.Database;

namespace maui_blazor_template.Services.MeetingRecordingServices
{
    public class MeetingRecordingPipeline : IAsyncDisposable
    {
        private MeetingAudioCapture? audioCapture;
        private bool isRecording = false;
        private string? currentMicrophoneId;
        private readonly Authentication _authentication;
        private readonly UserData _userData;
        private readonly ProfileData _profileData;
        private readonly Settings _settings;

        public bool IsRecording => isRecording;

        public MeetingRecordingPipeline(Authentication authentication, UserData userData, ProfileData profileData, Settings settings)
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
                throw new InvalidOperationException("Meeting recording already in progress");
            }

            try
            {
                audioCapture = new MeetingAudioCapture();
                currentMicrophoneId = microphoneId;
                await audioCapture.StartAsync(microphoneId);
                isRecording = true;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to start meeting recording pipeline");

                try
                {
                    await DisposeAsync();
                }
                catch (Exception disposeEx)
                {
                    Log.Error(disposeEx, "Error during disposal after meeting pipeline start failure");
                }

                throw;
            }
        }

        public async Task StopAndSaveRecordingAsync(string conversationName = "", string? recordingLength = null, string? recordingName = null, string? recordingTemplate = null, Action? onSuccess = null)
        {
            if (!isRecording || audioCapture == null)
            {
                throw new InvalidOperationException("No meeting recording in progress");
            }

            // Start timing the entire pipeline
            var pipelineStopwatch = System.Diagnostics.Stopwatch.StartNew();

            Log.Information("Start Meeting Recording Pipeline");

            // Declare variables that need to be accessible in catch block
            string? mixedAudioPath = null;

            try
            {
                // Stop audio capture
                await audioCapture.StopAsync();

                // Generate output filename
                var timestamp = DateTime.Now.ToString("dd-MM-yyyy-HH-mm-ss");
                var safeName = string.IsNullOrWhiteSpace(conversationName)
                    ? "meeting"
                    : string.Join("-", conversationName.Split(Path.GetInvalidFileNameChars()));
                var outputFileName = $"{safeName}-{timestamp}.ogg";

                // Mix the audio files
                string? audioSignedUrl = null;
                if (audioCapture.TempSystemPath != null && audioCapture.TempMicrophonePath != null)
                {
                    mixedAudioPath = await AudioMixing.MixAudioFilesAsync(
                        audioCapture.TempSystemPath,
                        audioCapture.TempMicrophonePath,
                        outputFileName,
                        _settings
                    ).ConfigureAwait(false);

                    // Upload to bucket and get signed URL
                    if (mixedAudioPath != null && File.Exists(mixedAudioPath))
                    {
                        var bucketUpload = new AudioBucketUpload();
                        audioSignedUrl = await bucketUpload.UploadFileAndGetSignedUrlAsync(mixedAudioPath);
                    }

                    // Call success callback
                    onSuccess?.Invoke();
                }

                // Transcribe the mixed audio using signed URL
                if (audioSignedUrl != null)
                {
                    var groqWhisper = new MeetingGroqWhisper();
                    var transcription = await groqWhisper.TranscribeAsync(audioSignedUrl).ConfigureAwait(false);

                    if (!string.IsNullOrEmpty(transcription))
                    {
                        // Run AI extractions in parallel
                        var actionsDecisions = new MeetingOpenAiActionsDecisions();
                        var discussionPoints = new MeetingOpenAiDiscussionPoints();
                        var summary = new MeetingOpenAiSummary();

                        var actionsDecisionsTask = actionsDecisions.ExtractActionsDecisionsAsync(transcription, recordingTemplate);
                        var discussionPointsTask = discussionPoints.ExtractDiscussionPointsAsync(transcription, recordingTemplate);
                        var summaryTask = summary.ExtractSummaryAsync(transcription, recordingTemplate);

                        // Wait for all AI processing to complete
                        await Task.WhenAll(actionsDecisionsTask, discussionPointsTask, summaryTask).ConfigureAwait(false);

                        var actionsDecisionsResult = await actionsDecisionsTask.ConfigureAwait(false);
                        var discussionPointsResult = await discussionPointsTask.ConfigureAwait(false);
                        var summaryResult = await summaryTask.ConfigureAwait(false);

                        var meetingTitle = string.IsNullOrWhiteSpace(recordingName) ? "Namnge ditt samtal" : recordingName;

                        // Save everything to database in one insert
                        var databaseInsert = new MeetingDatabaseInsert(_authentication, _userData, _profileData);
                        await databaseInsert.InsertMeetingAsync(
                            summaryResult,
                            discussionPointsResult,
                            actionsDecisionsResult,
                            meetingTitle,
                            recordingLength,
                            onSuccess: null
                        ).ConfigureAwait(false);

                        onSuccess?.Invoke();
                    }
                    else
                    {
                        // Transcription failed, but still call success for UI consistency.
                        pipelineStopwatch.Stop();
                        Log.Information("Done Meeting Recording Pipeline {ElapsedMs}ms (transcription failed)", pipelineStopwatch.ElapsedMilliseconds);
                        onSuccess?.Invoke();
                    }

                    // Clean up the local mixed audio file after processing (only if save mode is disabled)
                    CleanupMixedAudioFile(mixedAudioPath, _settings);
                }
                else
                {
                    // No mixed audio, but still call success for consistency
                    pipelineStopwatch.Stop();
                    Log.Information("Done Meeting Recording Pipeline {ElapsedMs}ms (no mixed audio)", pipelineStopwatch.ElapsedMilliseconds);
                    onSuccess?.Invoke();

                    // Clean up the local mixed audio file if they exist (only if save mode is disabled)
                    CleanupMixedAudioFile(mixedAudioPath, _settings);
                }

                isRecording = false;
            }
            catch (Exception ex)
            {
                pipelineStopwatch.Stop();
                Log.Error(ex, "Failed to stop and save meeting recording after {ElapsedMs}ms", pipelineStopwatch.ElapsedMilliseconds);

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
                        Log.Verbose($"Deleted mixed audio file: {mixedAudioPath}");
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
            if (audioCapture != null)
            {
                await audioCapture.DisposeAsync();
                audioCapture = null;
            }
            isRecording = false;
        }
    }
}