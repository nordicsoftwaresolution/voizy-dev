using Serilog;
using System.IO;
using System.Runtime.InteropServices;
#if WINDOWS
using NAudio.Wave;
#endif
using maui_blazor_template;

namespace maui_blazor_template.Services;

/// <summary>
/// Listens to hotkey changes and records microphone audio to WAV files.
/// </summary>
public sealed class AudioCapture : IDisposable
{
	private readonly Hotkey _hotkey;
	private readonly GroqWhisper _groqWhisper;
		private readonly OpenAiTranscriptionCorrection _openAiCorrection;
	private readonly Grok_KimiK2_0905_1T_256k_TranscriptionCorrection _grokCorrection;
	private readonly Settings _settings;
	private readonly TextInsertion _textInsertion;
	private readonly DictationInsert _dictationInsert;
	private readonly Dictionary _dictionary;
	private readonly string _recordingDirectory;

#if WINDOWS
	private readonly object _sync = new();
	private WaveInEvent? _waveIn;
	private WaveFileWriter? _writer;
	private string? _currentFilePath;
#endif

	public event Action<string?>? TranscriptionAvailable;
	public event Action? PipelineCompleted;

	public AudioCapture(Hotkey hotkey, GroqWhisper groqWhisper, OpenAiTranscriptionCorrection openAiCorrection, Grok_KimiK2_0905_1T_256k_TranscriptionCorrection grokCorrection, Settings settings, TextInsertion textInsertion, DictationInsert dictationInsert, Dictionary dictionary)
	{
		_hotkey = hotkey;
		_groqWhisper = groqWhisper;
		_openAiCorrection = openAiCorrection;
		_grokCorrection = grokCorrection;
		_settings = settings;
		_textInsertion = textInsertion;
		_dictationInsert = dictationInsert;
		_dictionary = dictionary;

#if DEBUG
		_recordingDirectory = Path.Combine(Directory.GetCurrentDirectory(), "Recordings");
#else
		// For MSIX/production, use app data folder which is allowed
		var appTitle = App.AppTitle.Replace(" ", "-"); // Use ApplicationTitle from csproj, make filesystem-safe
		_recordingDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), appTitle, "Recordings");
#endif

		Directory.CreateDirectory(_recordingDirectory);

		if (OperatingSystem.IsWindows())
		{
			_hotkey.CtrlWinChanged += OnHotkeyChanged;

		}
		else
		{
			Log.Warning("AudioCapture initialized on non-Windows platform; recording disabled.");
		}
	}

	private void OnHotkeyChanged(bool isPressed)
	{
#if WINDOWS
		if (isPressed)
		{
			StartRecording();
		}
		else
		{
			StopRecording();
		}
#else
		Log.Information("Audio capture not supported on this platform.");
#endif
	}

#if WINDOWS
	private void StartRecording()
	{
		lock (_sync)
		{
			if (_waveIn != null)
			{
				Log.Warning("StartRecording called but recording already in progress.");
				return;
			}

			try
			{
				_waveIn = new WaveInEvent
				{
					WaveFormat = new WaveFormat(44100, 16, 1),
				};

				_currentFilePath = Path.Combine(_recordingDirectory, $"recording-{DateTime.UtcNow:yyyyMMdd_HHmmssfff}.wav");
				_writer = new WaveFileWriter(_currentFilePath, _waveIn.WaveFormat);
				_waveIn.DataAvailable += OnDataAvailable;
				_waveIn.RecordingStopped += OnRecordingStopped;

				Log.Information("Start Audio Capture");
				_waveIn.StartRecording();
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to start audio recording.");
				CleanupRecording();
			}
		}
	}

	private void StopRecording()
	{
		lock (_sync)
		{
			if (_waveIn == null)
			{
				Log.Warning("StopRecording called but no active recording.");
				return;
			}

			try
			{
				_waveIn.StopRecording();
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to stop audio recording.");
				CleanupRecording();
			}
		}
	}

	private void OnRecordingStopped(object? sender, StoppedEventArgs e)
	{
		lock (_sync)
		{
			CleanupRecording();
		}

		if (!string.IsNullOrWhiteSpace(_currentFilePath))
		{
			var path = _currentFilePath;
			try
			{
				var exists = File.Exists(path);
				var size = exists ? new FileInfo(path).Length : 0;
				Log.Information("Done Audio Capture");

				if (exists && size > 0)
				{
					_ = Task.Run(() => TranscribeAsync(path));
				}
				else
				{
					Log.Warning("Recording at {Path} missing or empty; skipping transcription.", path);
				}
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to finalize audio recording metadata for {Path}", path);
			}
		}

		_currentFilePath = null;
	}

	private void OnDataAvailable(object? sender, WaveInEventArgs e)
	{
		if (_writer == null)
		{
			return;
		}

		_writer.Write(e.Buffer, 0, e.BytesRecorded);
		_writer.Flush();
	}
#endif

	private async Task TranscribeAsync(string filePath)
	{
		var text = await _groqWhisper.TranscribeAsync(filePath).ConfigureAwait(false);

		var finalText = string.Empty;

		if (!string.IsNullOrWhiteSpace(text))
		{
			var useGrok = string.Equals(_settings.PreferredCorrectionService, "Grok-KimiK2-0905-1T-256k-TranscriptionCorrection.cs", StringComparison.OrdinalIgnoreCase);
			var corrected = useGrok
				? await _grokCorrection.CorrectAsync(text).ConfigureAwait(false)
				: await _openAiCorrection.CorrectAsync(text).ConfigureAwait(false);

			var correctedText = string.IsNullOrWhiteSpace(corrected) ? text : corrected;

			// Apply dictionary corrections
			finalText = await _dictionary.ProcessTextAsync(correctedText).ConfigureAwait(false);
		}
		TranscriptionAvailable?.Invoke(finalText);

		if (!string.IsNullOrWhiteSpace(finalText))
		{

			var finalTextForInsertion = NormalizeLineEndings(finalText);
			_textInsertion.InsertText(finalTextForInsertion);


			try
			{
				// Wait for database insertion to complete before firing completion event
				await _dictationInsert.InsertAsync(finalText).ConfigureAwait(false);
				PipelineCompleted?.Invoke();
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to insert dictation for {Path}", filePath);
			}
		}

		// Delete recording file if configured not to save.
		if (string.Equals(_settings.RecordingSaveMode, "Notsave", StringComparison.OrdinalIgnoreCase))
		{
			try
			{
				if (File.Exists(filePath))
				{
					File.Delete(filePath);
				}
			}
			catch (Exception ex)
			{
				Log.Warning(ex, "Failed to delete recording at {Path}", filePath);
			}
		}
	}

	private static string NormalizeLineEndings(string text)
	{
		return text
			.Replace("\r\n", "\n")
			.Replace("\r", "\n")
			.Replace("\n", "\r\n");
	}

	private void CleanupRecording()
	{
#if WINDOWS
		if (_waveIn != null)
		{
			_waveIn.DataAvailable -= OnDataAvailable;
			_waveIn.RecordingStopped -= OnRecordingStopped;
			_waveIn.Dispose();
			_waveIn = null;
		}

		if (_writer != null)
		{
			_writer.Dispose();
			_writer = null;
		}
#endif
	}

	public void Dispose()
	{
#if WINDOWS
		StopRecording();
#endif
		if (OperatingSystem.IsWindows())
		{
			_hotkey.CtrlWinChanged -= OnHotkeyChanged;
		}
	}
}
