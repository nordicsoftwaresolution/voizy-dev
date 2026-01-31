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

			MultipartFormDataContent form;
			try
			{
				form = new MultipartFormDataContent();
				form.Add(new StringContent(audioUrl), "url");
				form.Add(new StringContent(ModelValue), "model");
				form.Add(new StringContent(ResponseFormatValue), "response_format");
				form.Add(new StringContent(LanguageValue), "language");
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to create multipart form data for transcription. AudioUrl: {AudioUrl}", audioUrl);
				return null;
			}

			Log.Debug("Groq transcription request - URL: {Url}, Audio URL: {AudioUrl}", GroqTranscriptionUrl, audioUrl);

			using var request = new HttpRequestMessage(HttpMethod.Post, GroqTranscriptionUrl)
			{
				Content = form
			};
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			string content;
			try
			{
				content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to read Groq transcription response content. StatusCode: {StatusCode}", response.StatusCode);
				return null;
			}

			if (!response.IsSuccessStatusCode)
			{
				Log.Error("Recording transcription failed. Status: {Status}, Body: {Body}, Headers: {Headers}",
					response.StatusCode, content, string.Join(", ", response.Headers.Select(h => $"{h.Key}: {string.Join(", ", h.Value)}")));
				return null;
			}

			TranscriptionResponse? parsed;
			try
			{
				parsed = JsonSerializer.Deserialize<TranscriptionResponse>(content);
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to parse Groq transcription response JSON. ContentLength: {Length}", content?.Length ?? 0);
				return null;
			}

			string transcriptionText;
			try
			{
				transcriptionText = parsed?.Text ?? string.Empty;
				if (string.IsNullOrEmpty(transcriptionText))
				{
					Log.Warning("Groq transcription returned empty text. HasError: {HasError}", parsed?.Error != null);
				}
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to extract transcription text from response. HasParsedResponse: {HasResponse}", parsed != null);
				return null;
			}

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
