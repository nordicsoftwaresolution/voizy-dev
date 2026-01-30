using Serilog;
using System.Net.Http.Headers;

namespace maui_blazor_template.Services.MeetingRecordingServices.Database;

public sealed class MeetingDatabaseDelete
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string RestPath = "/rest/v1/saved-meetings";
	private const string ApiKey = "sb_publishable_P5hB0ipmWznvgZpxSz8uKw_43jnz_lx";

	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromSeconds(10)
	};

	private readonly Authentication _authentication;

	public MeetingDatabaseDelete(Authentication authentication)
	{
		_authentication = authentication;
	}

	public async Task<bool> DeleteByIdAsync(string id, CancellationToken cancellationToken = default)
	{
		Log.Information("Start Meeting Delete Query");

		if (string.IsNullOrWhiteSpace(id))
		{
			Log.Warning("Meeting delete aborted - empty id provided");
			return false;
		}

		// Get authenticated access token for RLS
		var accessToken = await _authentication.GetAccessTokenAsync();
		if (string.IsNullOrEmpty(accessToken))
		{
			Log.Warning("No authenticated session available for meeting delete");
			return false;
		}

		try
		{
			var url = $"{SupabaseUrl}{RestPath}?id=eq.{Uri.EscapeDataString(id)}";

			using var request = new HttpRequestMessage(HttpMethod.Delete, url);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
			request.Headers.Add("apikey", ApiKey);
			request.Headers.Add("Prefer", "return=minimal");

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode)
			{
				var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
				Log.Warning("Meeting delete failed. Id: {Id}, Status: {Status}, Body: {Body}", id, response.StatusCode, body);
				return false;
			}

			Log.Information("Done Meeting Delete Query");
			return true;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Meeting delete canceled. Id: {Id}", id);
			return false;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Meeting delete error. Id: {Id}", id);
			return false;
		}
	}
}