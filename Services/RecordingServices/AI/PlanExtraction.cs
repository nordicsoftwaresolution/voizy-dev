using Serilog;
using System.Diagnostics;
using System.Linq;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace maui_blazor_template.Services.RecordingServices.AI;

public sealed class PlanExtraction
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string SupabaseAnonKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6ImxuaHV5c3V3c3d2ZmpieXlmY21pIiwicm9sZSI6ImFub24iLCJpYXQiOjE3NjU1MzU4MzEsImV4cCI6MjA4MTExMTgzMX0.F5vcuCt0Pc3MzslWaxj8SXon-ZV5KWjfvIZBMhkHYPc";
	private const string SupabaseFunctionUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co/functions/v1/voizy-plan-extraction";
	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromMinutes(5)
	};

    private const string SystemPrompt = @"#Roll
        - Din uppgift är att extrahera vad patient och sjuksköterska kommit fram till för överenskommen åtgärd för patienten under samtalet.
        - Om tid bokas i samtal svara alltid så att tidpunkter återges exakt såsom de nämns i samtalet, inklusive om det gäller idag, imorgon eller annan specifik dag.
        - Använd aldrig pronomen eller namn.
        - Svara alltid med överenskommen åtgärd i kort objektiv form och ej narrativ text.
        - Svara alltid utan specialtecken och radbyte.
        - Svara alltid punkt och stor bokstav i början av mening.";

    private const string SystemPromptPatientvisit = @"#Roll
        - Din uppgift är att extrahera vad patient och sjuksköterska kommit fram till för överenskommen åtgärd för patienten under besök hos vårdcentralen.
        - Om tid bokas under besöket svara alltid så att tidpunkter återges exakt såsom de nämns i samtalet, inklusive om det gäller idag, imorgon eller annan specifik dag.
        - Använd aldrig pronomen eller namn.
        - Svara alltid med överenskommen åtgärd i kort objektiv form och ej narrativ text.
        - Svara alltid utan specialtecken och radbyte.
        - Svara alltid punkt och stor bokstav i början av mening.";

	private sealed class PlanExtractionRequest
	{
		[JsonPropertyName("transcriptionText")] public string? TranscriptionText { get; set; }
		[JsonPropertyName("recordingTemplate")] public string? RecordingTemplate { get; set; }
	}

	private sealed class PlanExtractionResponse
	{
		[JsonPropertyName("plan")] public string? Plan { get; set; }
		[JsonPropertyName("error")] public string? Error { get; set; }
	}


    private string GetSystemPrompt(string? recordingTemplate)
    {
        if (recordingTemplate == "Besök Läkare" || recordingTemplate == "Besök Sjuksköterska")
        {
            return SystemPromptPatientvisit;
        }
        return SystemPrompt;
    }

	public async Task<string?> ExtractPlanAsync(string transcriptionText, string? recordingTemplate = null, CancellationToken cancellationToken = default)
	{
		if (string.IsNullOrWhiteSpace(transcriptionText))
		{
			Log.Warning("PlanExtraction: Empty transcription text provided");
			return null;
		}

		try
		{
			Log.Information("Start plan extraction");
			var sw = Stopwatch.StartNew();

			var requestData = new PlanExtractionRequest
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
				Log.Error(ex, "Failed to serialize plan extraction request. TranscriptionLength: {Length}", transcriptionText.Length);
				return null;
			}

			Log.Debug("Supabase function plan extraction request - URL: {Url}, TranscriptionLength: {Length}, Template: {Template}",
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
				Log.Error("Plan extraction failed. Status: {Status}, Body: {Body}, Headers: {Headers}",
					response.StatusCode, content, string.Join(", ", response.Headers.Select(h => $"{h.Key}: {string.Join(", ", h.Value)}")));
				return null;
			}

			PlanExtractionResponse? parsed;
			try
			{
				parsed = JsonSerializer.Deserialize<PlanExtractionResponse>(content);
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

			string plan;
			try
			{
				plan = parsed?.Plan ?? string.Empty;
				if (string.IsNullOrEmpty(plan))
				{
					Log.Warning("Supabase function plan extraction returned empty result");
				}
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to extract plan from Supabase function response. HasParsedResponse: {HasResponse}", parsed != null);
				return null;
			}

			Log.Information("Done plan extraction {ElapsedMs}ms", sw.ElapsedMilliseconds);

			return plan;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Plan extraction cancelled");
			return null;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Plan extraction error");
			return null;
		}
	}
}