using Serilog;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace maui_blazor_template.Services.MeetingRecordingServices.Database;

public sealed class MeetingSelect
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string TablePath = "/rest/v1/saved-meetings";
	private const string ApiKey = "sb_publishable_P5hB0ipmWznvgZpxSz8uKw_43jnz_lx";

	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromSeconds(10)
	};

	private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
	{
		PropertyNameCaseInsensitive = true
	};

	private readonly Authentication _authentication;
	private readonly UserData _userData;

	public MeetingSelect(Authentication authentication, UserData userData)
	{
		_authentication = authentication;
		_userData = userData;
	}

	public async Task<(IReadOnlyList<MeetingRow> Records, int TotalCount)> GetRecentAsync(int limit = 50, int offset = 0, CancellationToken cancellationToken = default)
	{
		Log.Information("Start Meeting Select Query");

		try
		{
			var accessToken = await _authentication.GetAccessTokenAsync();
			if (string.IsNullOrEmpty(accessToken))
			{
				Log.Warning("No authenticated session available for meeting select - user may not be logged in");
				return (Array.Empty<MeetingRow>(), 0);
			}

			var url = $"{SupabaseUrl}{TablePath}?select=id,created_at,meeting_title,meeting_lenght,summary,discussion_points,actions_decisions,meeting_handler&order=created_at.desc.nullslast&limit={limit}&offset={offset}";

			using var request = new HttpRequestMessage(HttpMethod.Get, url);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
			request.Headers.Add("apikey", ApiKey);
			request.Headers.Add("Prefer", "count=exact");

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode)
			{
				var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
				Log.Warning("Meeting select failed. Status: {Status}, Body: {Body}", response.StatusCode, body);
				return (Array.Empty<MeetingRow>(), 0);
			}

			await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
			List<SupabaseMeetingRow>? rows;
			try
			{
				rows = await JsonSerializer.DeserializeAsync<List<SupabaseMeetingRow>>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to parse meeting records JSON response in GetRecentAsync");
				return (Array.Empty<MeetingRow>(), 0);
			}

			var totalCount = 0;
			// Try to get count from content-range header
			if (response.Headers.TryGetValues("content-range", out var contentRangeValues))
			{
				var contentRange = contentRangeValues.FirstOrDefault();
				Log.Information("Content-Range header: {ContentRange}", contentRange);
				if (!string.IsNullOrEmpty(contentRange))
				{
					// Format: "0-9/100" where 100 is the total count
					var parts = contentRange.Split('/');
					if (parts.Length == 2 && int.TryParse(parts[1], out var count))
					{
						totalCount = count;
						Log.Information("Parsed total count: {TotalCount}", totalCount);
					}
					else
					{
						Log.Warning("Failed to parse content-range: {ContentRange}", contentRange);
					}
				}
			}
			else
			{
				// No content-range header found - this is normal for some API responses
			}

			if (rows is null || rows.Count == 0)
			{
				return (Array.Empty<MeetingRow>(), totalCount);
			}

			var swedishCulture = CultureInfo.GetCultureInfo("sv-SE");
			var stockholm = GetStockholmTimeZone();
			var nowInStockholm = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, stockholm);

			var result = new List<MeetingRow>();
			foreach (var row in rows)
			{
				try
				{
					var dateTime = DateTimeOffset.Parse(row.CreatedAt).UtcDateTime;
					var stockholmTime = TimeZoneInfo.ConvertTimeFromUtc(dateTime, stockholm);

					var formattedDate = stockholmTime.ToString("yyyy-MM-dd HH:mm", swedishCulture);

					result.Add(new MeetingRow
					{
						Id = row.Id,
						Date = formattedDate,
						MeetingTitle = row.MeetingTitle ?? string.Empty,
						MeetingLength = row.MeetingLength ?? "Okänd längd",
						Summary = row.Summary ?? "Ingen sammanfattning tillgänglig",
						DiscussionPoints = row.DiscussionPoints ?? "Inga diskussionspunkter tillgängliga",
						ActionsDecisions = row.ActionsDecisions ?? "Inga åtgärder/beslut tillgängliga",
						CallHandler = row.CallHandler ?? string.Empty
					});
				}
				catch (Exception ex)
				{
					Log.Warning(ex, "Failed to parse meeting row {Id}", row.Id);
					// Add with default values but keep the ID for potential deletion
					result.Add(new MeetingRow
					{
						Id = row.Id,
						Date = "Okänt datum",
						MeetingTitle = string.Empty,
						MeetingLength = "Okänd längd",
						Summary = "Fel vid hämtning",
						DiscussionPoints = "Fel vid hämtning",
						ActionsDecisions = "Fel vid hämtning",
						CallHandler = string.Empty
					});
				}
			}

			Log.Information("Done Meeting Select Query {Count} records", result.Count);
			return (result, totalCount);
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Meeting select cancelled");
			return (Array.Empty<MeetingRow>(), 0);
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Meeting select error");
			return (Array.Empty<MeetingRow>(), 0);
		}
	}

	public async Task<MeetingDetail?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
	{
		Log.Information("Start Get Meeting By ID Query - ID: {Id}", id);

		try
		{
			var accessToken = await _authentication.GetAccessTokenAsync();
			if (string.IsNullOrEmpty(accessToken))
			{
				Log.Warning("No authenticated session available for meeting by ID - user may not be logged in");
				return null;
			}

			var url = $"{SupabaseUrl}{TablePath}?select=id,created_at,meeting_title,meeting_lenght,summary,discussion_points,actions_decisions,meeting_handler&id=eq.{id}&limit=1";

			using var request = new HttpRequestMessage(HttpMethod.Get, url);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
			request.Headers.Add("apikey", ApiKey);

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode)
			{
				var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
				Log.Warning("Get meeting by ID failed. Status: {Status}, Body: {Body}", response.StatusCode, body);
				return null;
			}

			await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
			List<SupabaseMeetingRow>? rows;
			try
			{
				rows = await JsonSerializer.DeserializeAsync<List<SupabaseMeetingRow>>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to parse meeting record JSON response in GetByIdAsync for ID: {Id}", id);
				return null;
			}

			if (rows is null || rows.Count == 0)
			{
				Log.Warning("No meeting found with ID: {Id}", id);
				return null;
			}

			var row = rows[0];
			var swedishCulture = CultureInfo.GetCultureInfo("sv-SE");
			var stockholm = GetStockholmTimeZone();
			var nowInStockholm = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, stockholm);

			string formattedDate;
			try
			{
				var dateTime = DateTimeOffset.Parse(row.CreatedAt).UtcDateTime;
				var stockholmTime = TimeZoneInfo.ConvertTimeFromUtc(dateTime, stockholm);
				formattedDate = stockholmTime.ToString("yyyy-MM-dd HH:mm", swedishCulture);
			}
			catch (Exception ex)
			{
				Log.Warning(ex, "Failed to parse meeting date for ID {Id}, using fallback", row.Id);
				formattedDate = "Okänt datum";
			}

			var result = new MeetingDetail(
				Id: row.Id,
				Title: row.MeetingTitle ?? string.Empty,
				DateTime: formattedDate,
				Duration: row.MeetingLength ?? string.Empty,
				Summary: row.Summary ?? string.Empty,
				DiscussionPoints: row.DiscussionPoints ?? string.Empty,
				ActionsDecisions: row.ActionsDecisions ?? string.Empty,
				CallHandler: row.CallHandler ?? string.Empty
			);

			Log.Information("Done Get Meeting By ID Query");
			return result;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Get meeting by ID canceled.");
			return null;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Get meeting by ID error");
			return null;
		}
	}

	public async Task<int> GetTotalCountAsync(CancellationToken cancellationToken = default)
	{
		Log.Information("Start Meeting Count Query");

		try
		{
			var accessToken = await _authentication.GetAccessTokenAsync();
			if (string.IsNullOrEmpty(accessToken))
			{
				Log.Warning("No authenticated session available for meeting count query - user may not be logged in");
				return 0;
			}

			var url = $"{SupabaseUrl}{TablePath}?select=id&limit=1";

			using var request = new HttpRequestMessage(HttpMethod.Get, url);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
			request.Headers.Add("apikey", ApiKey);
			request.Headers.Add("Prefer", "count=exact");

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode)
			{
				var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
				Log.Warning("Meeting count query failed. Status: {Status}, Body: {Body}", response.StatusCode, body);
				return 0;
			}

			// Get count from content-range header
			if (response.Headers.TryGetValues("content-range", out var contentRangeValues))
			{
				var contentRange = contentRangeValues.FirstOrDefault();
				if (!string.IsNullOrEmpty(contentRange))
				{
					var parts = contentRange.Split('/');
					if (parts.Length == 2 && int.TryParse(parts[1], out var count))
					{
						Log.Information("Done Meeting Count Query - {Count} total records", count);
						return count;
					}
					else
					{
						Log.Warning("Failed to parse content-range header for count: {ContentRange}", contentRange);
					}
				}
			}

			Log.Information("Done Meeting Count Query - no count available");
			return 0;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Meeting count query cancelled");
			return 0;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Meeting count query error");
			return 0;
		}
	}

	private static TimeZoneInfo GetStockholmTimeZone()
	{
		try
		{
			return TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time");
		}
		catch
		{
			// Fallback for systems without the specific timezone
			return TimeZoneInfo.Local;
		}
	}
}

public sealed record MeetingDetail(
	string Id,
	string Title,
	string DateTime,
	string Duration,
	string Summary,
	string DiscussionPoints,
	string ActionsDecisions,
	string CallHandler
);

public sealed class SupabaseMeetingRow
{
	[JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
	[JsonPropertyName("created_at")] public string CreatedAt { get; set; } = string.Empty;
	[JsonPropertyName("meeting_title")] public string? MeetingTitle { get; set; }
	[JsonPropertyName("meeting_lenght")] public string? MeetingLength { get; set; }
	[JsonPropertyName("summary")] public string? Summary { get; set; }
	[JsonPropertyName("discussion_points")] public string? DiscussionPoints { get; set; }
	[JsonPropertyName("actions_decisions")] public string? ActionsDecisions { get; set; }
	[JsonPropertyName("meeting_handler")] public string? CallHandler { get; set; }
}

public sealed class MeetingRow
{
	public string Id { get; set; } = string.Empty;
	public string Date { get; set; } = string.Empty;
	public string MeetingTitle { get; set; } = string.Empty;
	public string MeetingLength { get; set; } = string.Empty;
	public string Summary { get; set; } = string.Empty;
	public string DiscussionPoints { get; set; } = string.Empty;
	public string ActionsDecisions { get; set; } = string.Empty;
	public string CallHandler { get; set; } = string.Empty;

	// Computed property for display title
	public string Title
	{
		get
		{
			// Use meeting_title if available, otherwise fallback to first line of summary, or date
			if (!string.IsNullOrEmpty(MeetingTitle))
			{
				return MeetingTitle;
			}

			if (!string.IsNullOrEmpty(Summary))
			{
				var firstLine = Summary.Split('\n').FirstOrDefault()?.Trim();
				if (!string.IsNullOrEmpty(firstLine) && firstLine.Length > 50)
				{
					return firstLine.Substring(0, 47) + "...";
				}
				return firstLine ?? $"Möte {Date}";
			}
			return $"Möte {Date}";
		}
	}
}