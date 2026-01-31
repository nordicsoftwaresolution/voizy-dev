using Serilog;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace maui_blazor_template.Services;

	public sealed class RecordingCallsSelect
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string TablePath = "/rest/v1/saved-recordings";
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

	public RecordingCallsSelect(Authentication authentication, UserData userData)
	{
		_authentication = authentication;
		_userData = userData;
	}

	public async Task<(IReadOnlyList<RecordingRow> Records, int TotalCount)> GetRecentAsync(int limit = 50, int offset = 0, CancellationToken cancellationToken = default)
	{
		Log.Information("Start Recording Calls Select Query");

		try
		{
			// Get authenticated access token for RLS
			string? accessToken;
			try
			{
				accessToken = await _authentication.GetAccessTokenAsync();
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to get access token for recording select");
				return (Array.Empty<RecordingRow>(), 0);
			}

			if (string.IsNullOrEmpty(accessToken))
			{
				Log.Warning("No authenticated session available for recording select");
				return (Array.Empty<RecordingRow>(), 0);
			}

			// Keep the payload small; order newest first. Filter for "Telefonbesök" template.
			var url = $"{SupabaseUrl}{TablePath}?select=id,date_time,recording_name,recording_lenght&recording_template=eq.Telefonbesök&order=date_time.desc.nullslast&limit={limit}&offset={offset}";

			using var request = new HttpRequestMessage(HttpMethod.Get, url);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
			request.Headers.Add("apikey", ApiKey);
			request.Headers.Add("Prefer", "count=exact");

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
					Log.Error(ex, "Failed to read recording select error response content. StatusCode: {StatusCode}", response.StatusCode);
					return (Array.Empty<RecordingRow>(), 0);
				}
				Log.Warning("Recording calls select failed. Status: {Status}, Body: {Body}", response.StatusCode, body);
				return (Array.Empty<RecordingRow>(), 0);
			}

			await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
			List<SupabaseRecordingRow>? rows;
			try
			{
				rows = await JsonSerializer.DeserializeAsync<List<SupabaseRecordingRow>>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to deserialize recording rows JSON");
				return (Array.Empty<RecordingRow>(), 0);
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
				return (Array.Empty<RecordingRow>(), totalCount);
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

					var formattedDate = created.HasValue
						? created.Value.ToString("yyyy-MM-dd HH:mm", swedishCulture)
						: "--:--";

					return new RecordingRow(
						Id: r.Id?.ToString() ?? string.Empty,
						Title: r.RecordingName ?? string.Empty,
						Date: formattedDate,
						Duration: r.RecordingLenght ?? string.Empty
					);
				})
				.ToList();

			Log.Information("Done Recording Calls Select Query");
			return (result, totalCount);
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Recording calls select canceled.");
			return (Array.Empty<RecordingRow>(), 0);
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Recording calls select error.");
			return (Array.Empty<RecordingRow>(), 0);
		}
	}

	public async Task<RecordingDetail?> GetRecordingByIdAsync(string id, CancellationToken cancellationToken = default)
	{
		Log.Information("Start Get Recording By ID Query - ID: {Id}", id);

		try
		{
			// Get authenticated access token for RLS
			string? accessToken;
			try
			{
				accessToken = await _authentication.GetAccessTokenAsync();
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to get access token for recording detail select. Id: {Id}", id);
				return null;
			}

			if (string.IsNullOrEmpty(accessToken))
			{
				Log.Warning("No authenticated session available for recording detail select. Id: {Id}", id);
				return null;
			}

			// Call the RPC function get_saved_recording
			var url = $"{SupabaseUrl}/rest/v1/rpc/get_saved_recording";
			var requestBody = new { p_recording_id = long.Parse(id), p_device_id = _userData.DeviceId };
			string jsonContent;
			try
			{
				jsonContent = JsonSerializer.Serialize(requestBody, JsonOptions);
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to serialize recording detail request body. Id: {Id}", id);
				return null;
			}

			using var request = new HttpRequestMessage(HttpMethod.Post, url);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
			request.Headers.Add("apikey", ApiKey);
			request.Content = new StringContent(jsonContent, System.Text.Encoding.UTF8, "application/json");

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
					Log.Error(ex, "Failed to read recording detail error response content. Id: {Id}, StatusCode: {StatusCode}", id, response.StatusCode);
					return null;
				}
				Log.Warning("Get recording by ID failed. Status: {Status}, Body: {Body}", response.StatusCode, body);
				return null;
			}

			await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
			SupabaseRecordingDetail? row;
			try
			{
				row = await JsonSerializer.DeserializeAsync<SupabaseRecordingDetail>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to deserialize recording detail JSON. Id: {Id}", id);
				return null;
			}

			if (row is null)
			{
				Log.Warning("No recording found with ID: {Id}", id);
				return null;
			}
			var swedishCulture = CultureInfo.GetCultureInfo("sv-SE");
			var stockholm = GetStockholmTimeZone();
			var created = TryParseDateTimeWithOffset(row.DateTime, out var createdAtUtc)
				? TimeZoneInfo.ConvertTime(createdAtUtc, stockholm)
				: (DateTimeOffset?)null;

			var formattedDate = created.HasValue
				? created.Value.ToString("yyyy-MM-dd HH:mm", swedishCulture)
				: "--:--";

			var result = new RecordingDetail(
				Id: row.Id?.ToString() ?? string.Empty,
				Title: row.RecordingName ?? string.Empty,
				DateTime: formattedDate,
				Duration: row.RecordingLenght ?? string.Empty,
				ContactCause: row.ContactCause ?? string.Empty,
				PatientSymptoms: row.PatientSymptoms ?? string.Empty,
				PatientPlan: row.PatientPlan ?? string.Empty,
				RawTranscription: row.RawTranscription ?? string.Empty,
				CallHandler: row.CallHandler ?? string.Empty
			);

			Log.Information("Done Get Recording By ID Query");
			return result;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Get recording by ID canceled.");
			return null;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Get recording by ID error.");
			return null;
		}
	}

	public async Task<(IReadOnlyList<RecordingRow> Records, int TotalCount)> GetPatientVisitsAsync(int limit = 50, int offset = 0, CancellationToken cancellationToken = default)
	{
		Log.Information("Start Patient Visits Select Query");

		try
		{
			// Get authenticated access token for RLS
			var accessToken = await _authentication.GetAccessTokenAsync();
			if (string.IsNullOrEmpty(accessToken))
			{
				Log.Warning("No authenticated session available for patient visits select");
				return (Array.Empty<RecordingRow>(), 0);
			}

			// First get all records (we'll filter in memory since Supabase query syntax with spaces is tricky)
			var url = $"{SupabaseUrl}{TablePath}?select=id,date_time,recording_name,recording_lenght,recording_template&order=date_time.desc.nullslast";

			using var request = new HttpRequestMessage(HttpMethod.Get, url);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
			request.Headers.Add("apikey", ApiKey);

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode)
			{
				var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
				Log.Warning("Patient visits select failed. Status: {Status}, Body: {Body}", response.StatusCode, body);
				return (Array.Empty<RecordingRow>(), 0);
			}

			await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
			var allRows = await JsonSerializer.DeserializeAsync<List<SupabaseRecordingRowWithTemplate>>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);

			// Filter for patient visits only
			var filteredRows = allRows?
				.Where(r => r.RecordingTemplate == "Besök Läkare" || r.RecordingTemplate == "Besök Sjuksköterska")
				.ToList() ?? new List<SupabaseRecordingRowWithTemplate>();

			var totalCount = filteredRows.Count;

			// Apply pagination
			var paginatedRows = filteredRows
				.Skip(offset)
				.Take(limit)
				.ToList();

			if (paginatedRows.Count == 0)
			{
				return (Array.Empty<RecordingRow>(), totalCount);
			}

			var swedishCulture = CultureInfo.GetCultureInfo("sv-SE");
			var stockholm = GetStockholmTimeZone();

			var result = paginatedRows
				.Select(r =>
				{
					var created = TryParseDateTimeWithOffset(r.DateTime, out var createdAtUtc)
						? TimeZoneInfo.ConvertTime(createdAtUtc, stockholm)
						: (DateTimeOffset?)null;

					var formattedDate = created.HasValue
						? created.Value.ToString("yyyy-MM-dd HH:mm", swedishCulture)
						: "--:--";

					return new RecordingRow(
						Id: r.Id?.ToString() ?? string.Empty,
						Title: r.RecordingName ?? string.Empty,
						Date: formattedDate,
						Duration: r.RecordingLenght ?? string.Empty
					);
				})
				.ToList();

			Log.Information("Done Patient Visits Select Query - Found {Count} patient visits", totalCount);
			return (result, totalCount);
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Patient visits select canceled.");
			return (Array.Empty<RecordingRow>(), 0);
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Patient visits select error.");
			return (Array.Empty<RecordingRow>(), 0);
		}
	}

	public async Task<int> GetPatientVisitsTotalCountAsync(CancellationToken cancellationToken = default)
	{
		Log.Information("Start Patient Visits Count Query");

		try
		{
			// Get authenticated access token for RLS
			var accessToken = await _authentication.GetAccessTokenAsync();
			if (string.IsNullOrEmpty(accessToken))
			{
				Log.Warning("No authenticated session available for patient visits count select");
				return 0;
			}

			// Get all records and filter in memory
			var url = $"{SupabaseUrl}{TablePath}?select=recording_template";

			using var request = new HttpRequestMessage(HttpMethod.Get, url);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
			request.Headers.Add("apikey", ApiKey);

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode)
			{
				var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
				Log.Warning("Patient visits count failed. Status: {Status}, Body: {Body}", response.StatusCode, body);
				return 0;
			}

			await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
			var rows = await JsonSerializer.DeserializeAsync<List<SupabaseRecordingRowWithTemplate>>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);

			var count = rows?.Count(r => r.RecordingTemplate == "Besök Läkare" || r.RecordingTemplate == "Besök Sjuksköterska") ?? 0;
			Log.Information("Done Patient Visits Count Query - Found {Count} patient visits", count);
			return count;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Patient visits count error.");
			return 0;
		}
	}

	public async Task<int> GetTotalCountAsync(CancellationToken cancellationToken = default)
	{
		Log.Information("Start Recording Calls Count Query");

		try
		{
			// Get authenticated access token for RLS
			var accessToken = await _authentication.GetAccessTokenAsync();
			if (string.IsNullOrEmpty(accessToken))
			{
				Log.Warning("No authenticated session available for recording count select");
				return 0;
			}

			// Use a count query to get the total number of "Telefonbesök" records
			var url = $"{SupabaseUrl}{TablePath}?select=id&recording_template=eq.Telefonbesök";

			using var request = new HttpRequestMessage(HttpMethod.Get, url);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
			request.Headers.Add("apikey", ApiKey);

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode)
			{
				var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
				Log.Warning("Recording calls count failed. Status: {Status}, Body: {Body}", response.StatusCode, body);
				return 0;
			}

			await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
			var rows = await JsonSerializer.DeserializeAsync<List<SupabaseRecordingRow>>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);

			var count = rows?.Count ?? 0;
			Log.Information("Done Recording Calls Count Query");
			return count;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Recording calls count error.");
			return 0;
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

	private sealed class SupabaseRecordingRow
	{
		[JsonPropertyName("id")]
		public long? Id { get; init; }

		[JsonPropertyName("date_time")]
		public string? DateTime { get; init; }

		[JsonPropertyName("recording_name")]
		public string? RecordingName { get; init; }

		[JsonPropertyName("recording_lenght")]
		public string? RecordingLenght { get; init; }
	}

	private sealed class SupabaseRecordingRowWithTemplate
	{
		[JsonPropertyName("id")]
		public long? Id { get; init; }

		[JsonPropertyName("date_time")]
		public string? DateTime { get; init; }

		[JsonPropertyName("recording_name")]
		public string? RecordingName { get; init; }

		[JsonPropertyName("recording_lenght")]
		public string? RecordingLenght { get; init; }

		[JsonPropertyName("recording_template")]
		public string? RecordingTemplate { get; init; }
	}
}

public sealed record RecordingRow(
	string Id,
	string Title,
	string Date,
	string Duration
);

public sealed record RecordingDetail(
	string Id,
	string Title,
	string DateTime,
	string Duration,
	string ContactCause,
	string PatientSymptoms,
	string PatientPlan,
	string RawTranscription,
	string CallHandler
);

sealed class SupabaseRecordingDetail
{
	[JsonPropertyName("id")]
	public long? Id { get; init; }

	[JsonPropertyName("date_time")]
	public string? DateTime { get; init; }

	[JsonPropertyName("recording_name")]
	public string? RecordingName { get; init; }

	[JsonPropertyName("recording_lenght")]
	public string? RecordingLenght { get; init; }

	[JsonPropertyName("contact_cause")]
	public string? ContactCause { get; init; }

	[JsonPropertyName("patient_symptoms")]
	public string? PatientSymptoms { get; init; }

	[JsonPropertyName("patient_plan")]
	public string? PatientPlan { get; init; }

	[JsonPropertyName("raw_transcription")]
	public string? RawTranscription { get; init; }

	[JsonPropertyName("call_handler")]
	public string? CallHandler { get; init; }
}
