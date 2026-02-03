using Serilog;
using System.Diagnostics;
using System.Linq;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace maui_blazor_template.Services.RecordingServices.AI;

public sealed class ContactCause
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string SupabaseAnonKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6ImxuaHV5c3V3c3d2ZmpieXlmY21pIiwicm9sZSI6ImFub24iLCJpYXQiOjE3NjU1MzU4MzEsImV4cCI6MjA4MTExMTgzMX0.F5vcuCt0Pc3MzslWaxj8SXon-ZV5KWjfvIZBMhkHYPc";
	private const string SupabaseFunctionUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co/functions/v1/voizy-contact-cause";
	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromMinutes(5)
	};

    private const string SystemPrompt = @"Din uppgift är att extrahera anledningen till att en patient har ringt till vårdcentralen från ett samtal mellan sjuksköterska och patient.
    -Lista inte alla symptom som patienten och sjuksköterska diskuterar. Det du svarar ska användas som rubrik till en patient journalanteckning.
    -Formulera alltid svaret i substantiverade form.
    -Svara alltid med patientens anledning till varför patienten ringer, inte symptom som framkommer under samtalet.
    -Svara alltid med endast anledning till att patienten ringt.
    -Svara alltid utan specialtecken och radbyte.
    -Svara alltid punkt och stor bokstav.";

    private const string SystemPromptPatientvisit = @"Din uppgift är att extrahera anledningen till att en patient är på besök på vårdcentralen från ett samtal mellan sjuksköterska och patient.
        -Lista inte alla symptom som patienten och sjuksköterska diskuterar. Det du svarar ska användas som rubrik till en patient journalanteckning.
        -Formulera alltid svaret i substantiverade form.
        -Svara med patientens anledning till varför patienten ringer, inte symptom som framkommer under besöket.
        -Svara alltid med endast anledning till att patienten besöker vårdcentralen.
        -Svara alltid utan specialtecken och radbyte.
        -Svara alltid punkt och stor bokstav.";

	private sealed class ContactCauseRequest
	{
		[JsonPropertyName("transcriptionText")] public string? TranscriptionText { get; set; }
		[JsonPropertyName("recordingTemplate")] public string? RecordingTemplate { get; set; }
	}

	private sealed class ContactCauseResponse
	{
		[JsonPropertyName("result")] public string? Result { get; set; }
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

	public async Task<string?> ExtractContactCauseAsync(string transcriptionText, string? recordingTemplate = null, CancellationToken cancellationToken = default)
	{
		if (string.IsNullOrWhiteSpace(transcriptionText))
		{
			Log.Warning("ContactCause: Empty transcription text provided");
			return null;
		}

		try
		{
			Log.Information("Start contact cause extraction");
			var sw = Stopwatch.StartNew();

			var requestData = new ContactCauseRequest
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
				Log.Error(ex, "Failed to serialize contact cause request. TranscriptionLength: {Length}", transcriptionText.Length);
				return null;
			}

			Log.Debug("Supabase function contact cause request - URL: {Url}, TranscriptionLength: {Length}, Template: {Template}",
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
				Log.Error("Contact cause extraction failed. Status: {Status}, Body: {Body}, Headers: {Headers}",
					response.StatusCode, content, string.Join(", ", response.Headers.Select(h => $"{h.Key}: {string.Join(", ", h.Value)}")));
				return null;
			}

			ContactCauseResponse? parsed;
			try
			{
				parsed = JsonSerializer.Deserialize<ContactCauseResponse>(content);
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

			string result;
			try
			{
				result = parsed?.Result ?? string.Empty;
				if (string.IsNullOrEmpty(result))
				{
					Log.Warning("Supabase function contact cause extraction returned empty result");
				}
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to extract result from Supabase function response. HasParsedResponse: {HasResponse}", parsed != null);
				return null;
			}

			Log.Information("Done contact cause extraction {ElapsedMs}ms", sw.ElapsedMilliseconds);

			return result;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Contact cause extraction cancelled");
			return null;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Contact cause extraction error");
			return null;
		}
	}
}