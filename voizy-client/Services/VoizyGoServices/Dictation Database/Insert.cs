using Serilog;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace maui_blazor_template.Services;

/// <summary>
/// Persists dictations to Supabase without blocking the main pipeline.
/// </summary>
public sealed class DictationInsert
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string TablePath = "/rest/v1/saved-dictations";
	private const string ApiKey = "sb_publishable_P5hB0ipmWznvgZpxSz8uKw_43jnz_lx";

	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromSeconds(10)
	};

	private readonly Authentication _authentication;

	public DictationInsert(Authentication authentication)
	{
		_authentication = authentication;
	}

	public async Task InsertAsync(string dictationText, CancellationToken cancellationToken = default)
	{
		Log.Information("Start Insert Query");

		try
		{
			// Get authenticated access token and user ID for RLS
			var accessToken = await _authentication.GetAccessTokenAsync();
			var userId = await _authentication.GetUserIdAsync();

			if (string.IsNullOrEmpty(accessToken) || string.IsNullOrEmpty(userId))
			{
				Log.Warning("No authenticated session available for dictation insert - user may not be logged in");
				return;
			}

			// Use full timestamp with offset for timestamp with time zone column.
			var dateTime = DateTimeOffset.UtcNow.ToString("O");

			var payload = new
			{
				dictation_text = dictationText,
				date_time = dateTime,
				user_id = userId
			};

			using var request = new HttpRequestMessage(HttpMethod.Post, $"{SupabaseUrl}{TablePath}");
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
			request.Headers.Add("apikey", ApiKey);
			request.Headers.Add("Prefer", "return=minimal");
			request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode)
			{
				var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
				Log.Error("Dictation insert failed. Status: {Status}, Body: {Body}", response.StatusCode, body);
			}
			else
			{
				Log.Information("----->Done Insert Query<-----");
			}
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Dictation insert canceled.");
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Dictation insert error.");
		}
	}
}
