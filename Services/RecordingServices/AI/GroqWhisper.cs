using Serilog;
using System.Diagnostics;
using System.Linq;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace maui_blazor_template.Services.RecordingServices.AI;

public sealed class GroqWhisper
{
	private const string ApiKey = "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";
	private const string GroqTranscriptionUrl = "https://api.groq.com/openai/v1/audio/transcriptions";
	private const string ModelValue = "whisper-large-v3-turbo";
	private const string ResponseFormatValue = "verbose_json";
	private const string LanguageValue = "sv";
	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromMinutes(5)
	};


	private sealed class TranscriptionResponse
	{
		[JsonPropertyName("text")] public string? Text { get; set; }
		[JsonPropertyName("error")] public object? Error { get; set; }
	}

	public async Task<string?> TranscribeAsync(string audioUrl, CancellationToken cancellationToken = default)
	{
		if (string.IsNullOrWhiteSpace(audioUrl))
		{
			Log.Error("Recording transcription: audio URL is null or empty");
			return null;
		}

		try
		{
			Log.Information("Start recording transcription");
			var sw = Stopwatch.StartNew();

			using var form = new MultipartFormDataContent();
			form.Add(new StringContent(audioUrl), "url");
			form.Add(new StringContent(ModelValue), "model");
			form.Add(new StringContent(ResponseFormatValue), "response_format");
			form.Add(new StringContent(LanguageValue), "language");

			Log.Debug("Groq transcription request - URL: {Url}, Audio URL: {AudioUrl}", GroqTranscriptionUrl, audioUrl);

			using var request = new HttpRequestMessage(HttpMethod.Post, GroqTranscriptionUrl)
			{
				Content = form
			};
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

			if (!response.IsSuccessStatusCode)
			{
				Log.Error("Recording transcription failed. Status: {Status}, Body: {Body}, Headers: {Headers}",
					response.StatusCode, content, string.Join(", ", response.Headers.Select(h => $"{h.Key}: {string.Join(", ", h.Value)}")));
				return null;
			}

			var parsed = JsonSerializer.Deserialize<TranscriptionResponse>(content);
			var transcriptionText = parsed?.Text ?? string.Empty;

			Log.Information("Done recording transcription {ElapsedMs}ms", sw.ElapsedMilliseconds);
	

			return transcriptionText;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Recording transcription cancelled for URL: {Url}", audioUrl);
			return null;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Recording transcription error for URL: {Url}", audioUrl);
			return null;
		}
	}
}
