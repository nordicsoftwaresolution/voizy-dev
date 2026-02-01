using Serilog;
using System.Diagnostics;
using System.Linq;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Maui.Storage;

namespace maui_blazor_template.Services.MeetingRecordingServices.AI;

public sealed class MeetingGroqWhisper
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

	public async Task<string?> TranscribeAsync(string audioUrl, CancellationToken cancellationToken = default)
	{
		if (string.IsNullOrWhiteSpace(audioUrl))
		{
			Log.Error("Meeting transcription: audio URL is null or empty");
			return null;
		}

		try
		{
			Log.Information("Start meeting transcription");
			var sw = Stopwatch.StartNew();

			using var form = new MultipartFormDataContent();
			form.Add(new StringContent(audioUrl), "url");
			form.Add(new StringContent(ModelValue), "model");
			form.Add(new StringContent(ResponseFormatValue), "response_format");
			form.Add(new StringContent(LanguageValue), "language");

			var groqKey = await GetGroqKeyAsync();
			if (string.IsNullOrEmpty(groqKey))
			{
				Log.Error("Groq key not available from SecureStorage");
				return null;
			}

			Log.Debug("Groq transcription request - URL: {Url}, Audio URL: {AudioUrl}", GroqTranscriptionUrl, audioUrl);

			using var request = new HttpRequestMessage(HttpMethod.Post, GroqTranscriptionUrl)
			{
				Content = form
			};
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", groqKey);

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

			if (!response.IsSuccessStatusCode)
			{
				Log.Error("Meeting transcription failed. Status: {Status}, Body: {Body}, Headers: {Headers}",
					response.StatusCode, content, string.Join(", ", response.Headers.Select(h => $"{h.Key}: {string.Join(", ", h.Value)}")));
				return null;
			}

			var parsed = JsonSerializer.Deserialize<TranscriptionResponse>(content);
			var transcriptionText = parsed?.Text ?? string.Empty;

			Log.Information("Done meeting transcription {ElapsedMs}ms", sw.ElapsedMilliseconds);


			return transcriptionText;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Meeting transcription cancelled for URL: {Url}", audioUrl);
			return null;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Meeting transcription error for URL: {Url}", audioUrl);
			return null;
		}
	}

}