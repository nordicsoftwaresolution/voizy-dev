using Serilog;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace maui_blazor_template.Services;

public sealed class DictionarySelect
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string TablePath = "/rest/v1/dictionary";
	private const string ApiKey = "sb_publishable_P5hB0ipmWznvgZpxSz8uKw_43jnz_lx";

	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromSeconds(10)
	};

	private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
	{
		PropertyNameCaseInsensitive = true
	};

	public async Task<IReadOnlyList<DictionaryRow>> GetAsync(int limit = 50, CancellationToken cancellationToken = default)
	{
		try
		{
			var url = $"{SupabaseUrl}{TablePath}?select=id,misheard_word,correct_word&order=id.desc&limit={limit}";

			using var request = new HttpRequestMessage(HttpMethod.Get, url);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);
			request.Headers.Add("apikey", ApiKey);

			Log.Information("Dictionary select: GET {Url} (limit {Limit})", url, limit);

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode)
			{
				var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
				Log.Warning("Dictionary select failed. Status: {Status}, Body: {Body}", response.StatusCode, body);
				return Array.Empty<DictionaryRow>();
			}

			await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
			var rows = await JsonSerializer.DeserializeAsync<List<SupabaseDictionaryRow>>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
			if (rows is null || rows.Count == 0)
			{
				Log.Warning("Dictionary select returned no rows.");
				return Array.Empty<DictionaryRow>();
			}

			var mapped = rows
				.Select(r => new DictionaryRow(
					Id: r.Id?.ToString() ?? string.Empty,
					Misheard: r.MisheardWord?.Trim() ?? string.Empty,
					Correct: r.CorrectWord?.Trim() ?? string.Empty
				))
				.ToList();

			Log.Information("Dictionary select succeeded. Rows: {Count}", mapped.Count);

			return mapped;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Dictionary select canceled.");
			return Array.Empty<DictionaryRow>();
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Dictionary select error: {Message}", ex.Message);
			return Array.Empty<DictionaryRow>();
		}
	}

	private sealed class SupabaseDictionaryRow
	{
		[JsonPropertyName("id")]
		public long? Id { get; init; }

		[JsonPropertyName("misheard_word")]
		public string? MisheardWord { get; init; }

		[JsonPropertyName("correct_word")]
		public string? CorrectWord { get; init; }
	}
}

public sealed record DictionaryRow(
	string Id,
	string Misheard,
	string Correct
);
