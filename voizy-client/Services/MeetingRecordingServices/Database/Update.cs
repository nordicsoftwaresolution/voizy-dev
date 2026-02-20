using Serilog;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace maui_blazor_template.Services.MeetingRecordingServices.Database;

public sealed class MeetingDatabaseUpdate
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

	public MeetingDatabaseUpdate(Authentication authentication, UserData userData, ProfileData profileData)
	{
		_authentication = authentication;
		_userData = userData;
		_profileData = profileData;
	}

	public async Task UpdateMeetingAsync(string id, string? summary = null, string? discussionPoints = null, string? actionsDecisions = null, string? meetingTitle = null, string? meetingLength = null, CancellationToken cancellationToken = default)
	{
		if (string.IsNullOrWhiteSpace(id))
		{
			Log.Warning("Meeting database update skipped due to missing id");
			return;
		}

		var updateStopwatch = System.Diagnostics.Stopwatch.StartNew();

		Log.Information("Start meeting database update");

		try
		{
			var accessToken = await _authentication.GetAccessTokenAsync();
			if (string.IsNullOrEmpty(accessToken))
			{
				updateStopwatch.Stop();
				Log.Warning("No authenticated session available for meeting update after {ElapsedMs}ms - user may not be logged in", updateStopwatch.ElapsedMilliseconds);
				return;
			}

			var payload = new
			{
				summary = summary,
				discussion_points = discussionPoints,
				actions_decisions = actionsDecisions,
				meeting_title = meetingTitle,
				meeting_lenght = meetingLength
			};

			Log.Information(
				"Meeting database update payload (id: {MeetingId}):\n" +
				"  meeting_title: {MeetingTitle}\n" +
				"  meeting_lenght: {MeetingLength}\n" +
				"  summary: {Summary}\n" +
				"  discussion_points: {DiscussionPoints}\n" +
				"  actions_decisions: {ActionsDecisions}",
				id,
				payload.meeting_title,
				payload.meeting_lenght,
				payload.summary,
				payload.discussion_points,
				payload.actions_decisions
			);

			using var request = new HttpRequestMessage(HttpMethod.Patch, $"{SupabaseUrl}{RestPath}?id=eq.{id}");
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
			request.Headers.Add("apikey", ApiKey);
			request.Headers.Add("Prefer", "return=minimal");
			request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode)
			{
				var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
				updateStopwatch.Stop();
				Log.Error("Meeting database update failed after {ElapsedMs}ms. Status: {Status}, Body: {Body}", updateStopwatch.ElapsedMilliseconds, response.StatusCode, body);
				return;
			}

			updateStopwatch.Stop();
			Log.Information("Done meeting database update {ElapsedMs}ms", updateStopwatch.ElapsedMilliseconds);
		}
		catch (OperationCanceledException)
		{
			updateStopwatch.Stop();
			Log.Warning("Meeting database update canceled after {ElapsedMs}ms.", updateStopwatch.ElapsedMilliseconds);
		}
		catch (Exception ex)
		{
			updateStopwatch.Stop();
			Log.Error(ex, "Meeting database update error after {ElapsedMs}ms.", updateStopwatch.ElapsedMilliseconds);
		}
	}
}
