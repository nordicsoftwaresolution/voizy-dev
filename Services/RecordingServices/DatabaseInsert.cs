using Serilog;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace maui_blazor_template.Services.RecordingServices;

public sealed class DatabaseInsert
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string RpcPath = "/rest/v1/rpc/insert_saved_recordings";
	private const string ApiKey = "sb_publishable_P5hB0ipmWznvgZpxSz8uKw_43jnz_lx";

	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromSeconds(10)
	};

	private readonly Authentication _authentication;
	private readonly UserData _userData;
	private readonly ProfileData _profileData;

	public DatabaseInsert(Authentication authentication, UserData userData, ProfileData profileData)
	{
		_authentication = authentication;
		_userData = userData;
		_profileData = profileData;
	}

	public async Task InsertRecordingAsync(string transcriptionText, string? contactCause = null, string? patientSymptoms = null, string? patientPlan = null, string? recordingLength = null, string? recordingName = null, string? recordingTemplate = null, Action? onSuccess = null, CancellationToken cancellationToken = default)
	{
		// Start timing the database insert
		var insertStopwatch = System.Diagnostics.Stopwatch.StartNew();

		Log.Information("Start recording database insert");

		try
		{
			// Get authenticated access token and user ID for RLS
			string? accessToken;
			string? userId;
			try
			{
				accessToken = await _authentication.GetAccessTokenAsync();
				userId = await _authentication.GetUserIdAsync();
			}
			catch (Exception ex)
			{
				insertStopwatch.Stop();
				Log.Error(ex, "Failed to get authentication credentials for recording insert after {ElapsedMs}ms", insertStopwatch.ElapsedMilliseconds);
				return;
			}

			if (string.IsNullOrEmpty(accessToken) || string.IsNullOrEmpty(userId))
			{
				insertStopwatch.Stop();
				Log.Warning("No authenticated session available for recording insert after {ElapsedMs}ms - user may not be logged in. HasAccessToken: {HasAccessToken}, HasUserId: {HasUserId}",
					insertStopwatch.ElapsedMilliseconds, !string.IsNullOrEmpty(accessToken), !string.IsNullOrEmpty(userId));
				return;
			}

			// Use full timestamp with offset for timestamp with time zone column.
			var dateTime = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ");

			var payload = new
			{
				p_raw_transcription = transcriptionText,
				p_contact_cause = contactCause,
				p_patient_symptoms = patientSymptoms,
				p_patient_plan = patientPlan,
				p_recording_lenght = recordingLength,
				p_recording_name = recordingName,
				p_recording_template = recordingTemplate,
				p_date_time = dateTime,
				p_user_id = userId,
				p_device_id = _userData.DeviceId,
				p_call_handler = _profileData.GetUserName()
			};

			HttpRequestMessage request;
			try
			{
				var jsonContent = JsonSerializer.Serialize(payload);
				request = new HttpRequestMessage(HttpMethod.Post, $"{SupabaseUrl}{RpcPath}");
				request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
				request.Headers.Add("apikey", ApiKey);
				request.Headers.Add("Prefer", "return=minimal");
				request.Content = new StringContent(jsonContent, Encoding.UTF8, "application/json");
			}
			catch (Exception ex)
			{
				insertStopwatch.Stop();
				Log.Error(ex, "Failed to create database insert request after {ElapsedMs}ms. TranscriptionLength: {Length}",
					insertStopwatch.ElapsedMilliseconds, transcriptionText.Length);
				return;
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
						insertStopwatch.Stop();
						Log.Error(ex, "Failed to read database insert error response after {ElapsedMs}ms. StatusCode: {StatusCode}",
							insertStopwatch.ElapsedMilliseconds, response.StatusCode);
						return;
					}
					insertStopwatch.Stop();
					Log.Error("Recording database insert failed after {ElapsedMs}ms. Status: {Status}, Body: {Body}", insertStopwatch.ElapsedMilliseconds, response.StatusCode, body);
				}
				else
				{
					insertStopwatch.Stop();
					Log.Information("Done Recording database insert {ElapsedMs}ms", insertStopwatch.ElapsedMilliseconds);
					onSuccess?.Invoke();
				}
			}
		}
		catch (OperationCanceledException)
		{
			insertStopwatch.Stop();
			Log.Warning("Recording database insert canceled after {ElapsedMs}ms.", insertStopwatch.ElapsedMilliseconds);
		}
		catch (Exception ex)
		{
			insertStopwatch.Stop();
			Log.Error(ex,"Recording database insert error after {ElapsedMs}ms.", insertStopwatch.ElapsedMilliseconds);
		}
	}
}
