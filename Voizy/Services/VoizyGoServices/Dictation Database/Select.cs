using Serilog;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace maui_blazor_template.Services;

public sealed class DictationSelect
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string TablePath = "/rest/v1/saved-dictations";
	private const string ApiKey = "sb_publishable_P5hB0ipmWznvgZpxSz8uKw_43jnz_lx";

	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromSeconds(10)
	};

	private readonly Authentication _authentication;

	public DictationSelect(Authentication authentication)
	{
		_authentication = authentication;
	}

	private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
	{
		PropertyNameCaseInsensitive = true
	};

	public async Task<IReadOnlyList<DictationRow>> GetRecentAsync(int limit = 20, CancellationToken cancellationToken = default)
	{
		Log.Information("Start Select Query");

		try
		{
			// Get authenticated access token for RLS
			var accessToken = await _authentication.GetAccessTokenAsync();
			if (string.IsNullOrEmpty(accessToken))
			{
				Log.Warning("No authenticated session available for dictation select - user may not be logged in");
				return Array.Empty<DictationRow>();
			}

			// Keep the payload small; order newest first.
			var url = $"{SupabaseUrl}{TablePath}?select=id,date_time,dictation_text&order=date_time.desc.nullslast&limit={limit}";

			using var request = new HttpRequestMessage(HttpMethod.Get, url);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
			request.Headers.Add("apikey", ApiKey);

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode)
			{
				var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
				Log.Warning("Dictation select failed. Status: {Status}, Body: {Body}", response.StatusCode, body);
				return Array.Empty<DictationRow>();
			}

			await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
			var rows = await JsonSerializer.DeserializeAsync<List<SupabaseDictationRow>>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
			if (rows is null || rows.Count == 0)
			{
				return Array.Empty<DictationRow>();
			}

			var swedishCulture = CultureInfo.GetCultureInfo("sv-SE");
			var stockholm = GetStockholmTimeZone();
			var nowInStockholm = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, stockholm);

			var result = rows
				.Select(r =>
				{
					var created = TryParseDateTimeWithOffset(r.DateTime, out var createdAtUtc)
						? TimeZoneInfo.ConvertTime(createdAtUtc, stockholm)
						: (DateTimeOffset?)null;

					var dayChip = created.HasValue
						? FormatDayChip(created.Value, nowInStockholm, swedishCulture)
						: "Okänd dag";

					var time = created.HasValue
						? created.Value.ToString("HH:mm", swedishCulture)
						: "--:--";

					return new DictationRow(
						Id: r.Id ?? string.Empty,
						DayChip: dayChip,
						Time: time,
						Text: r.DictationText ?? string.Empty,
						Length: null
					);
				})
				.ToList();

			Log.Information("Done Select Query");
			return result;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Dictation select canceled.");
			return Array.Empty<DictationRow>();
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Dictation select error.");
			return Array.Empty<DictationRow>();
		}
	}

	public async Task<IReadOnlyList<string>> GetAllDictationTextsAsync(CancellationToken cancellationToken = default)
	{
		Log.Information("Start GetAllDictationTexts Query");

		try
		{
			// Get authenticated access token for RLS
			var accessToken = await _authentication.GetAccessTokenAsync();
			if (string.IsNullOrEmpty(accessToken))
			{
				Log.Warning("No authenticated session available for dictation select - user may not be logged in");
				return Array.Empty<string>();
			}

			// Get all dictation texts without limit
			var url = $"{SupabaseUrl}{TablePath}?select=dictation_text";

			using var request = new HttpRequestMessage(HttpMethod.Get, url);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
			request.Headers.Add("apikey", ApiKey);

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode)
			{
				var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
				Log.Warning("Dictation select failed. Status: {Status}, Body: {Body}", response.StatusCode, body);
				return Array.Empty<string>();
			}

			await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
			var rows = await JsonSerializer.DeserializeAsync<List<SupabaseDictationRow>>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
			if (rows is null || rows.Count == 0)
			{
				return Array.Empty<string>();
			}

			var result = rows
				.Where(r => !string.IsNullOrWhiteSpace(r.DictationText))
				.Select(r => r.DictationText!)
				.ToList();

			Log.Information("Done GetAllDictationTexts Query - found {Count} dictations", result.Count);
			return result;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("GetAllDictationTexts select canceled.");
			return Array.Empty<string>();
		}
		catch (Exception ex)
		{
			Log.Error(ex, "GetAllDictationTexts select error.");
			return Array.Empty<string>();
		}
	}

	private static bool TryParseDateTimeWithOffset(string? value, out DateTimeOffset createdAtUtc)
	{
		createdAtUtc = default;
		if (string.IsNullOrWhiteSpace(value))
		{
			return false;
		}

		// Expect timestamp with offset, e.g. "2025-12-14T15:20:33.123Z"
		if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
		{
			return false;
		}

		createdAtUtc = dto.ToUniversalTime();
		return true;
	}

	private static string FormatDayChip(DateTimeOffset createdLocal, DateTimeOffset nowLocal, CultureInfo culture)
	{
		if (createdLocal.Date == nowLocal.Date)
		{
			return "Idag";
		}

		if (createdLocal.Date == nowLocal.Date.AddDays(-1))
		{
			return "Igår";
		}

		// Example: "27 aug 2025"
		return createdLocal.ToString("d MMM yyyy", culture);
	}

	private static TimeZoneInfo GetStockholmTimeZone()
	{
		// Windows vs iOS/Android/macOS use different IDs.
		try
		{
			return TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");
		}
		catch
		{
			return TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time");
		}
	}

	private sealed class SupabaseDictationRow
	{
		[JsonPropertyName("id")]
		public string? Id { get; init; }

		[JsonPropertyName("date_time")]
		public string? DateTime { get; init; }

		[JsonPropertyName("dictation_text")]
		public string? DictationText { get; init; }

	}
}

public sealed record DictationRow(
	string Id,
	string DayChip,
	string Time,
	string Text,
	int? Length
);
