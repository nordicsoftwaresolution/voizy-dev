using Serilog;
using System.Diagnostics;
using System.Linq;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace maui_blazor_template.Services.MeetingRecordingServices.AI;

public sealed class MeetingOpenAiActionsDecisions
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string SupabaseAnonKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6ImxuaHV5c3V3c3d2ZmpieXlmY21pIiwicm9sZSI6ImFub24iLCJpYXQiOjE3NjU1MzU4MzEsImV4cCI6MjA4MTExMTgzMX0.F5vcuCt0Pc3MzslWaxj8SXon-ZV5KWjfvIZBMhkHYPc";
	private const string SupabaseFunctionUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co/functions/v1/voizy-meeting-actions-decisions";
	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromMinutes(5)
	};

    private const string SystemPrompt = @"#Roll
        Din uppgift är att extrahera åtgärder och beslut från en transkribering av ett möte hos vårdcentralen Hierta.

    ##Instruktioner
- Extrahera endast åtgärder, beslut och konkreta slutsatser från mötet.
- Lista varje åtgärd eller beslut på en separat rad.
- Håll dit svar så kort som möjligt.
- Om inga åtgärder eller beslut nämns, svara ""Inga åtgärder eller beslut tagna"".
- Svara endast med listan av åtgärder och beslut, inget annat.";

	private sealed class ActionsDecisionsRequest
	{
		[JsonPropertyName("transcriptionText")] public string? TranscriptionText { get; set; }
		[JsonPropertyName("recordingTemplate")] public string? RecordingTemplate { get; set; }
	}

	private sealed class ActionsDecisionsResponse
	{
		[JsonPropertyName("actionsDecisions")] public string? ActionsDecisions { get; set; }
		[JsonPropertyName("error")] public string? Error { get; set; }
	}


	public async Task<string?> ExtractActionsDecisionsAsync(string transcriptionText, string? recordingTemplate = null, CancellationToken cancellationToken = default)
	{
		if (string.IsNullOrWhiteSpace(transcriptionText))
		{
			Log.Warning("MeetingOpenAiActionsDecisions: Empty transcription text provided");
			return null;
		}

		try
		{
			Log.Information("Start meeting actions/decisions extraction");
			var sw = Stopwatch.StartNew();

			var requestData = new ActionsDecisionsRequest
			{
				TranscriptionText = transcriptionText,
				RecordingTemplate = recordingTemplate
			};

			string requestJson;
			try
			{
				requestJson = JsonSerializer.Serialize(requestData);
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to serialize actions decisions request. TranscriptionLength: {Length}", transcriptionText.Length);
				return null;
			}

			Log.Debug("Supabase function actions decisions request - URL: {Url}, TranscriptionLength: {Length}, Template: {Template}",
				SupabaseFunctionUrl, transcriptionText.Length, recordingTemplate);

			using var request = new HttpRequestMessage(HttpMethod.Post, SupabaseFunctionUrl)
			{
				Content = new StringContent(requestJson, System.Text.Encoding.UTF8, "application/json")
			};
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", SupabaseAnonKey);

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			string content;
			try
			{
				content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to read Supabase function response content. StatusCode: {StatusCode}", response.StatusCode);
				return null;
			}

			if (!response.IsSuccessStatusCode)
			{
				Log.Error("Meeting actions/decisions extraction failed. Status: {Status}, Body: {Body}, Headers: {Headers}",
					response.StatusCode, content, string.Join(", ", response.Headers.Select(h => $"{h.Key}: {string.Join(", ", h.Value)}")));
				return null;
			}

			ActionsDecisionsResponse? parsed;
			try
			{
				parsed = JsonSerializer.Deserialize<ActionsDecisionsResponse>(content);
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to parse Supabase function response JSON. ContentLength: {Length}", content?.Length ?? 0);
				return null;
			}

			if (!string.IsNullOrEmpty(parsed?.Error))
			{
				Log.Error("Supabase function returned error: {Error}", parsed.Error);
				return null;
			}

			string actionsDecisions;
			try
			{
				actionsDecisions = parsed?.ActionsDecisions ?? string.Empty;
				if (string.IsNullOrEmpty(actionsDecisions))
				{
					Log.Warning("Supabase function actions decisions extraction returned empty result");
				}
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to extract actions decisions from Supabase function response. HasParsedResponse: {HasResponse}", parsed != null);
				return null;
			}

			Log.Information("Done meeting actions/decisions extraction {ElapsedMs}ms", sw.ElapsedMilliseconds);

			return actionsDecisions;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Meeting actions/decisions extraction cancelled");
			return null;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Meeting actions/decisions extraction error");
			return null;
		}
	}
}