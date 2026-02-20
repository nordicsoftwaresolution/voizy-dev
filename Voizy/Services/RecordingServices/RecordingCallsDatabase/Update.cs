using Serilog;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace maui_blazor_template.Services;

	public sealed class RecordingCallsUpdate
{
    private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
    private const string TablePath = "/rest/v1/saved-recordings";
    private const string ApiKey = "sb_publishable_P5hB0ipmWznvgZpxSz8uKw_43jnz_lx";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private readonly Authentication _authentication;

    public RecordingCallsUpdate(Authentication authentication)
    {
        _authentication = authentication;
    }

    public async Task<bool> UpdateRecordingFieldsAsync(
        string id,
        string? title = null,
        string? contactCause = null,
        string? patientSymptoms = null,
        string? patientPlan = null,
        string? rawTranscription = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            Log.Warning("Update skipped because id is missing.");
            return false;
        }

        // Get authenticated access token for RLS
        string? accessToken;
        try
        {
            accessToken = await _authentication.GetAccessTokenAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to get access token for recording update. Id: {Id}", id);
            return false;
        }

        if (string.IsNullOrEmpty(accessToken))
        {
            Log.Warning("No authenticated session available for recording update. Id: {Id}", id);
            return false;
        }

        var payload = new Dictionary<string, object?>();
        if (title is not null) payload["recording_name"] = title;
        if (contactCause is not null) payload["contact_cause"] = contactCause;
        if (patientSymptoms is not null) payload["patient_symptoms"] = patientSymptoms;
        if (patientPlan is not null) payload["patient_plan"] = patientPlan;
        if (rawTranscription is not null) payload["raw_transcription"] = rawTranscription;

        if (payload.Count == 0)
        {
            Log.Information("No fields provided to update for id {Id}", id);
            return true;
        }

        try
        {
            string url;
            try
            {
                url = $"{SupabaseUrl}{TablePath}?id=eq.{Uri.EscapeDataString(id)}";
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to construct update URL. Id: {Id}", id);
                return false;
            }

            HttpRequestMessage request;
            string jsonContent;
            try
            {
                jsonContent = JsonSerializer.Serialize(payload);
                request = new HttpRequestMessage(HttpMethod.Patch, url);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                request.Headers.Add("apikey", ApiKey);
                request.Headers.Add("Prefer", "return=minimal");
                request.Content = new StringContent(jsonContent, Encoding.UTF8, "application/json");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to create update HTTP request. Id: {Id}, Url: {Url}", id, url);
                return false;
            }

            using (request)
            {
                using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    string body;
                    try
                    {
                        body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "Failed to read update error response content. Id: {Id}, StatusCode: {StatusCode}", id, response.StatusCode);
                        return false;
                    }
                    Log.Warning("Recording update failed. Status: {Status}, Body: {Body}", response.StatusCode, body);
                    return false;
                }
            }

            Log.Information("Recording update succeeded for id {Id}", id);
            return true;
        }
        catch (OperationCanceledException)
        {
            Log.Warning("Recording update canceled for id {Id}", id);
            return false;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Recording update error for id {Id}", id);
            return false;
        }
    }
}

