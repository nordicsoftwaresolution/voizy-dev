using Serilog;
using System.Diagnostics;
using System.Linq;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace maui_blazor_template.Services.RecordingServices.AI;

public sealed class SymptomsExtraction
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string SupabaseAnonKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6ImxuaHV5c3V3c3d2ZmpieXlmY21pIiwicm9sZSI6ImFub24iLCJpYXQiOjE3NjU1MzU4MzEsImV4cCI6MjA4MTExMTgzMX0.F5vcuCt0Pc3MzslWaxj8SXon-ZV5KWjfvIZBMhkHYPc";
	private const string SupabaseFunctionUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co/functions/v1/voizy-symptoms-extraction";
	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromMinutes(5)
	};

    private const string SystemPrompt = @"#Roll
Du är en professionell journalförfattare som sammanfattar ett samtal mellan sjuksköterska och patient. Din sammanfattning ska användas till patientens journal.
- Svara med symptom och relevant information till en patientjournal.
- Om flera symptom efterfrågas i en fråga från sjuksköterska men patienten inte bekräftat varje symptom uttryckligen, ta inte med alla, ta endast med det patienten uttryckligen nämnt.
- Svara objektivt.
- Svara inte i narrativ text.
- Använd aldrig pronomen eller namn
- Du ska inte nämna att tid för patienten bokats.
- Svara utan specialtecken och radbyte.
- Svara alltid punkt mellan meningarna.
- Svara alltid med stor bokstav i början av en mening.";

    private const string SystemPromptPatientvisit = @"#Roll
Du är en professionell journalförfattare som sammanfattar ett samtal mellan sjuksköterska och patient under besök hos vårdcentralen. Din sammanfattning ska användas till patientens journal.

- Svara med symptom och relevant information till en patientjournal.
- Om flera symptom efterfrågas i en fråga från sjuksköterska men patienten inte bekräftat varje symptom uttryckligen, ta inte med alla, ta endast med det patienten uttryckligen nämnt.
- Svara objektivt.
- Svara inte i narrativ text.
- Använd aldrig pronomen eller namn
- Du ska inte nämna att tid för patienten bokats.
- Svara utan specialtecken och radbyte.
- Svara alltid punkt mellan meningarna.
- Svara alltid med stor bokstav i början av en mening.";

	private sealed class SymptomsExtractionRequest
	{
		[JsonPropertyName("transcriptionText")] public string? TranscriptionText { get; set; }
		[JsonPropertyName("recordingTemplate")] public string? RecordingTemplate { get; set; }
	}

	private sealed class SymptomsExtractionResponse
	{
		[JsonPropertyName("symptoms")] public string? Symptoms { get; set; }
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

	public async Task<string?> ExtractSymptomsAsync(string transcriptionText, string? recordingTemplate = null, CancellationToken cancellationToken = default)
	{
		if (string.IsNullOrWhiteSpace(transcriptionText))
		{
			Log.Warning("SymptomsExtraction: Empty transcription text provided");
			return null;
		}

		try
		{
			Log.Information("Start symptoms extraction");
			var sw = Stopwatch.StartNew();

			var requestData = new SymptomsExtractionRequest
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
				Log.Error(ex, "Failed to serialize symptoms extraction request. TranscriptionLength: {Length}", transcriptionText.Length);
				return null;
			}

			Log.Debug("Supabase function symptoms extraction request - URL: {Url}, TranscriptionLength: {Length}, Template: {Template}",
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
				Log.Error("Symptoms extraction failed. Status: {Status}, Body: {Body}, Headers: {Headers}",
					response.StatusCode, content, string.Join(", ", response.Headers.Select(h => $"{h.Key}: {string.Join(", ", h.Value)}")));
				return null;
			}

			SymptomsExtractionResponse? parsed;
			try
			{
				parsed = JsonSerializer.Deserialize<SymptomsExtractionResponse>(content);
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

			string symptoms;
			try
			{
				symptoms = parsed?.Symptoms ?? string.Empty;
				if (string.IsNullOrEmpty(symptoms))
				{
					Log.Warning("Supabase function symptoms extraction returned empty result");
				}
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to extract symptoms from Supabase function response. HasParsedResponse: {HasResponse}", parsed != null);
				return null;
			}

			Log.Information("Done symptoms extraction {ElapsedMs}ms", sw.ElapsedMilliseconds);

			return symptoms;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Symptoms extraction cancelled");
			return null;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Symptoms extraction error");
			return null;
		}
	}
}