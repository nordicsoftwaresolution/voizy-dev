using Serilog;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace maui_blazor_template.Services.MeetingRecordingServices.Database;

public sealed class MeetingDatabaseInsert
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string RestPath = "/rest/v1/saved-meetings";
	private const string ApiKey = "sb_publishable_P5hB0ipmWznvgZpxSz8uKw_43jnz_lx";

	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromSeconds(10)
	};

	private readonly Authentication _authentication;
	private readonly UserData _userData;
	private readonly ProfileData _profileData;

	public MeetingDatabaseInsert(Authentication authentication, UserData userData, ProfileData profileData)
	{
		_authentication = authentication;
		_userData = userData;
		_profileData = profileData;
	}

	public async Task<string?> InsertMeetingAsync(string? summary = null, string? discussionPoints = null, string? actionsDecisions = null, string? meetingTitle = null, string? meetingLength = null, string? meetingRawTranscription = null, Action? onSuccess = null, CancellationToken cancellationToken = default)
	{
		// Start timing the database insert
		var insertStopwatch = System.Diagnostics.Stopwatch.StartNew();

		Log.Information("Start meeting database insert");

		try
		{
			var accessToken = await _authentication.GetAccessTokenAsync();
			var userId = await _authentication.GetUserIdAsync();

			if (string.IsNullOrEmpty(accessToken) || string.IsNullOrEmpty(userId))
			{
				insertStopwatch.Stop();
				Log.Warning("No authenticated session available for meeting insert after {ElapsedMs}ms - user may not be logged in", insertStopwatch.ElapsedMilliseconds);
				return null;
			}

			var payload = new
			{
				summary = summary,
				discussion_points = discussionPoints,
				actions_decisions = actionsDecisions,
				meeting_title = meetingTitle,
				meeting_lenght = meetingLength,
				meeting_raw_transcripton = meetingRawTranscription,
				user_id = userId
			};

			using var request = new HttpRequestMessage(HttpMethod.Post, $"{SupabaseUrl}{RestPath}");
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
			request.Headers.Add("apikey", ApiKey);
			request.Headers.Add("Prefer", "return=representation");
			request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode)
			{
				var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
				insertStopwatch.Stop();
				Log.Error("Meeting database insert failed after {ElapsedMs}ms. Status: {Status}, Body: {Body}", insertStopwatch.ElapsedMilliseconds, response.StatusCode, body);
				return null;
			}
			else
			{
				var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
				string? insertedId = null;
				try
				{
					var rows = JsonSerializer.Deserialize<List<InsertedMeetingRow>>(body);
					insertedId = rows?.FirstOrDefault()?.Id;
				}
				catch (Exception ex)
				{
					Log.Error(ex, "Failed to parse inserted meeting id");
				}

				insertStopwatch.Stop();
				Log.Information("Done meeting database insert {ElapsedMs}ms", insertStopwatch.ElapsedMilliseconds);
				onSuccess?.Invoke();
				return insertedId;
			}
		}
		catch (OperationCanceledException)
		{
			insertStopwatch.Stop();
			Log.Warning("Meeting database insert canceled after {ElapsedMs}ms.", insertStopwatch.ElapsedMilliseconds);
			return null;
		}
		catch (Exception ex)
		{
			insertStopwatch.Stop();
			Log.Error(ex,"Meeting database insert error after {ElapsedMs}ms.", insertStopwatch.ElapsedMilliseconds);
			return null;
		}
	}


	private sealed class InsertedMeetingRow
	{
		[JsonPropertyName("id")] public string? Id { get; set; }
	}
}