using System.Diagnostics;
using System.Text;
using OpenAI.Chat;
using Serilog;

namespace maui_blazor_template.Services;

public sealed class OpenAiTranscriptionCorrection
{
	private const string ApiKey = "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";
	private const string Model = "gpt-5-nano";

	private const string SystemPrompt = """
#Du är en transkriptionsrättare som korrigerar output från Whisper.
Du är en del av en app där användare talar istället för att skriva. Användaren pratar, skickar en ljudfil till Whisper, och du får Whisper-outputen.
- Whisper kan ibland höra fel, korrigera ord så att de passar sammanhanget.
- Säkerställ korrekt användning av specialtecken, punkt, kommatecken och liknande.
- Om texten indikerar att användaren skriver ett mejl, använd radbrytningar på ett korrekt sätt.
- Om allt är korrekt, returnera originaltexten.
""";

	private readonly ChatClient _chatClient;

	public OpenAiTranscriptionCorrection()
	{
		_chatClient = new ChatClient(model: Model, apiKey: ApiKey);
	}

	public async Task<string?> CorrectAsync(string transcription, CancellationToken cancellationToken = default)
	{
		if (string.IsNullOrWhiteSpace(transcription))
		{
			Log.Warning("OpenAI correction: empty transcription.");
			return transcription;
		}

		try
		{
			Log.Information("Start OpenAI correction");
			var sw = Stopwatch.StartNew();

			var completion = await _chatClient.CompleteChatAsync(
				new ChatMessage[]
				{
					new SystemChatMessage(SystemPrompt),
					new UserChatMessage(transcription)
				},
				cancellationToken: cancellationToken).ConfigureAwait(false);

			var result = completion.Value;
			if (result == null)
			{
				Log.Warning("OpenAI correction returned null result");
				Log.Information("Done OpenAI correction {ElapsedMs}ms", sw.ElapsedMilliseconds);
				return transcription;
			}

			if (result.Content.Count == 0)
			{
				Log.Warning("OpenAI correction returned no content");
				Log.Information("Done OpenAI correction {ElapsedMs}ms", sw.ElapsedMilliseconds);
				return transcription;
			}

			var builder = new StringBuilder();
			foreach (var content in result.Content)
			{
				if (!string.IsNullOrEmpty(content.Text))
				{
					builder.Append(content.Text);
				}
			}

			var corrected = builder.ToString().Trim();
			Log.Information("Done OpenAI correction {ElapsedMs}ms", sw.ElapsedMilliseconds);

			return string.IsNullOrWhiteSpace(corrected) ? transcription : corrected;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("OpenAI correction cancelled");
			return transcription;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "OpenAI correction failed");
			return transcription;
		}
	}
}
