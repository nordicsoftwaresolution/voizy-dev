using Serilog;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace maui_blazor_template.Services;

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

			using var request = new HttpRequestMessage(HttpMethod.Post, GroqTranscriptionUrl)
			{
				Content = form
			};
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);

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
