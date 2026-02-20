using Serilog;
using System.Net.Http.Headers;

namespace maui_blazor_template.Services;

public sealed class DictationDelete
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string TablePath = "/rest/v1/saved-dictations";
	private const string ApiKey = "sb_publishable_P5hB0ipmWznvgZpxSz8uKw_43jnz_lx";

	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromSeconds(10)
	};

	private readonly Authentication _authentication;

	public DictationDelete(Authentication authentication)
	{
		_authentication = authentication;
	}

	public async Task<bool> DeleteByIdAsync(string id, CancellationToken cancellationToken = default)
	{
		Log.Information("Start Delete Query");

		if (string.IsNullOrWhiteSpace(id))
		{
			Log.Warning("Delete Query aborted - empty id provided");
			return false;
		}

		try
		{
			// Get authenticated access token for RLS
			var accessToken = await _authentication.GetAccessTokenAsync();
			if (string.IsNullOrEmpty(accessToken))
			{
				Log.Warning("No authenticated session available for dictation delete - user may not be logged in");
				return false;
			}

			var url = $"{SupabaseUrl}{TablePath}?id=eq.{Uri.EscapeDataString(id)}";

			using var request = new HttpRequestMessage(HttpMethod.Delete, url);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
			request.Headers.Add("apikey", ApiKey);
			request.Headers.Add("Prefer", "return=minimal");

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode)
			{
				var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
				Log.Warning("Dictation delete failed. Id: {Id}, Status: {Status}, Body: {Body}", id, response.StatusCode, body);
				return false;
			}

			Log.Information("Done Delete Query");
			return true;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Dictation delete canceled. Id: {Id}", id);
			return false;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Dictation delete error. Id: {Id}", id);
			return false;
		}
	}
}
