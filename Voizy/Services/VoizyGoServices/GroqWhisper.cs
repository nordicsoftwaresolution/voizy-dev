using Serilog;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Maui.Storage;

namespace maui_blazor_template.Services;

public sealed class GroqWhisper
{
	private const string GroqTranscriptionUrl = "https://api.groq.com/openai/v1/audio/transcriptions";
	private const string ModelValue = "whisper-large-v3-turbo";
	private const string ResponseFormatValue = "verbose_json";
	private const string LanguageValue = "sv";
	private const string GroqKeyStorageKey = "groq_key";
	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromMinutes(5)
	};

	private sealed class TranscriptionResponse
	{
		[JsonPropertyName("text")] public string? Text { get; set; }
		[JsonPropertyName("error")] public object? Error { get; set; }
	}

	private static async Task<string?> GetGroqKeyAsync()
	{
		try
		{
			return await SecureStorage.GetAsync(GroqKeyStorageKey);
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Failed to retrieve Groq key from SecureStorage");
			return null;
		}
	}

	public async Task<string?> TranscribeAsync(string wavFilePath, CancellationToken cancellationToken = default)
	{
		if (!File.Exists(wavFilePath))
		{
			Log.Error("Groq transcription: audio file not found at {Path}", wavFilePath);
			return null;
		}

		try
		{
			Log.Information("Start Groq transcription");
			var sw = Stopwatch.StartNew();

			using var form = new MultipartFormDataContent();
			await using var fileStream = File.OpenRead(wavFilePath);
			var fileContent = new StreamContent(fileStream);
			fileContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
			form.Add(fileContent, "file", Path.GetFileName(wavFilePath));
			form.Add(new StringContent(ModelValue), "model");
			form.Add(new StringContent(ResponseFormatValue), "response_format");
			form.Add(new StringContent(LanguageValue), "language");

			var groqKey = await GetGroqKeyAsync();
			if (string.IsNullOrEmpty(groqKey))
			{
				Log.Error("Groq key not available from SecureStorage");
				return null;
			}

			using var request = new HttpRequestMessage(HttpMethod.Post, GroqTranscriptionUrl)
			{
				Content = form
			};
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", groqKey);

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

			if (!response.IsSuccessStatusCode)
			{
				Log.Error("Groq transcription failed. Status: {Status}, Body: {Body}", response.StatusCode, content);
				return null;
			}

			var parsed = JsonSerializer.Deserialize<TranscriptionResponse>(content);
			Log.Information("Done Groq transcription {ElapsedMs}ms", sw.ElapsedMilliseconds);
			return parsed?.Text;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Groq transcription cancelled for {Path}", wavFilePath);
			return null;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Groq transcription error for {Path}", wavFilePath);
			return null;
		}
	}
}
