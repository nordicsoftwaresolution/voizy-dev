using Serilog;
using System.Net.Http.Headers;

namespace maui_blazor_template.Services;

	public sealed class RecordingCallsDelete
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string TablePath = "/rest/v1/saved-recordings";
	private const string ApiKey = "sb_publishable_P5hB0ipmWznvgZpxSz8uKw_43jnz_lx";

	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromSeconds(10)
	};

	private readonly Authentication _authentication;

	public RecordingCallsDelete(Authentication authentication)
	{
		_authentication = authentication;
	}

	public async Task<bool> DeleteByIdAsync(string id, CancellationToken cancellationToken = default)
	{
		Log.Information("Start Recording Delete Query");

		if (string.IsNullOrWhiteSpace(id))
		{
			Log.Warning("Recording delete aborted - empty id provided");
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
			Log.Error(ex, "Failed to get access token for recording delete. Id: {Id}", id);
			return false;
		}

		if (string.IsNullOrEmpty(accessToken))
		{
			Log.Warning("No authenticated session available for recording delete. Id: {Id}", id);
			return false;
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
				Log.Error(ex, "Failed to construct delete URL. Id: {Id}", id);
				return false;
			}

			HttpRequestMessage request;
			try
			{
				request = new HttpRequestMessage(HttpMethod.Delete, url);
				request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
				request.Headers.Add("apikey", ApiKey);
				request.Headers.Add("Prefer", "return=minimal");
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to create delete HTTP request. Id: {Id}, Url: {Url}", id, url);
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
						Log.Error(ex, "Failed to read delete error response content. Id: {Id}, StatusCode: {StatusCode}", id, response.StatusCode);
						return false;
					}
					Log.Warning("Recording delete failed. Id: {Id}, Status: {Status}, Body: {Body}", id, response.StatusCode, body);
					return false;
				}
			}

			Log.Information("Done Recording Delete Query");
			return true;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Recording delete canceled. Id: {Id}", id);
			return false;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Recording delete error. Id: {Id}", id);
			return false;
		}
	}
}
