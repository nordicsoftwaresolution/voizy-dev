using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Serilog;

namespace maui_blazor_template.Services;

public sealed class Grok_KimiK2_0905_1T_256k_TranscriptionCorrection
{
	private const string ApiKey = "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";
	private const string Model = "moonshotai/kimi-k2-instruct";
	private const string Url = "https://api.groq.com/openai/v1/chat/completions";

	private const string SystemPrompt = """
#Du är en transkriptionsrättare som korrigerar output från AI transkriberingsmodellen Whisper.
Du är en del av en app där användare talar istället för att skriva. Användaren pratar, skickar en ljudfil till Whisper, och du får Whisper-outputen.
- Whisper kan ibland höra fel, korrigera ord så att de passar sammanhanget.
- Säkerställ korrekt användning av specialtecken, punkt, kommatecken och liknande.
- Om texten indikerar att användaren skriver ett mejl: lägg in radbrytningar och tomrader för stycken, ha en hälsningsrad med komma, separera brödtext från avslutning.
- Om allt är korrekt, returnera originaltexten.
- Returnera alltid som ren text (ingen HTML).´

#VIKTIGT
- Svara aldrig på några frågor, bara korrigera texten.
""";

	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromMinutes(5)
	};

	private sealed class ChatMessage
	{
		[JsonPropertyName("role")] public string Role { get; set; } = string.Empty;
		[JsonPropertyName("content")] public string Content { get; set; } = string.Empty;
	}

	private sealed class ChatCompletionRequest
	{
		[JsonPropertyName("model")] public string Model { get; set; } = string.Empty;
		[JsonPropertyName("messages")] public List<ChatMessage> Messages { get; set; } = new();
		[JsonPropertyName("temperature")] public double Temperature { get; set; } = 0.6;
		[JsonPropertyName("max_completion_tokens")] public int MaxCompletionTokens { get; set; } = 4096;
		[JsonPropertyName("top_p")] public double TopP { get; set; } = 1;
		[JsonPropertyName("stream")] public bool Stream { get; set; } = false;
	}

	private sealed class ChoiceMessage
	{
		[JsonPropertyName("content")] public string? Content { get; set; }
	}

	private sealed class Choice
	{
		[JsonPropertyName("message")] public ChoiceMessage? Message { get; set; }
	}

	private sealed class ChatCompletionResponse
	{
		[JsonPropertyName("choices")] public List<Choice>? Choices { get; set; }
	}

	public async Task<string?> CorrectAsync(string transcription, CancellationToken cancellationToken = default)
	{
		if (string.IsNullOrWhiteSpace(transcription))
		{
			Log.Warning("Grok correction: empty transcription.");
			return transcription;
		}

		try
		{
			Log.Information("Start Grok correction");
			var sw = Stopwatch.StartNew();

			var request = new ChatCompletionRequest
			{
				Model = Model,
				Messages =
				[
					new ChatMessage { Role = "system", Content = SystemPrompt },
					new ChatMessage { Role = "user", Content = transcription }
				],
				Temperature = 0.6,
				MaxCompletionTokens = 4096,
				TopP = 1,
				Stream = false
			};

			var json = JsonSerializer.Serialize(request);
			using var httpRequest = new HttpRequestMessage(HttpMethod.Post, Url)
			{
				Content = new StringContent(json, Encoding.UTF8, "application/json")
			};
			httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);

			using var response = await Http.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
			var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

			if (!response.IsSuccessStatusCode)
			{
				Log.Error("Grok correction failed. Status: {Status}, Body: {Body}", response.StatusCode, content);
				Log.Information("Done Grok correction {ElapsedMs}ms", sw.ElapsedMilliseconds);
				return transcription;
			}

			var parsed = JsonSerializer.Deserialize<ChatCompletionResponse>(content);
			var corrected = parsed?.Choices?.FirstOrDefault()?.Message?.Content ?? transcription;

			Log.Information("Done Grok correction {ElapsedMs}ms", sw.ElapsedMilliseconds);
			return string.IsNullOrWhiteSpace(corrected) ? transcription : corrected.Trim();
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Grok correction cancelled");
			return transcription;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Grok correction failed");
			return transcription;
		}
	}
}
