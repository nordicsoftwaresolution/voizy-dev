using Serilog;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace maui_blazor_template.Services;

public sealed class GeneralParameters
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string TablePath = "/rest/v1/general-parameters";
	private const string ApiKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6ImxuaHV5c3V3c3d2ZmpieXlmY21pIiwicm9sZSI6ImFub24iLCJpYXQiOjE3NjU1MzU4MzEsImV4cCI6MjA4MTExMTgzMX0.F5vcuCt0Pc3MzslWaxj8SXon-ZV5KWjfvIZBMhkHYPc";

	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromSeconds(10)
	};

	private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
	{
		PropertyNameCaseInsensitive = true
	};

	public async Task InitializeAsync()
	{
		try
		{
			var url = $"{SupabaseUrl}{TablePath}?select=open_ai_key";

			using var request = new HttpRequestMessage(HttpMethod.Get, url);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);
			request.Headers.Add("apikey", ApiKey);

			Log.Information("GeneralParameters: GET {Url}", url);

			using var response = await Http.SendAsync(request);
			if (!response.IsSuccessStatusCode)
			{
				var body = await response.Content.ReadAsStringAsync();
				Log.Warning("GeneralParameters query failed. Status: {Status}, Body: {Body}", response.StatusCode, body);
				return;
			}

			await using var stream = await response.Content.ReadAsStreamAsync();
			var rows = await JsonSerializer.DeserializeAsync<List<SupabaseGeneralParametersRow>>(stream, JsonOptions);
			if (rows is null || rows.Count == 0)
			{
				Log.Warning("GeneralParameters query returned no rows.");
				return;
			}

			var openAiKey = rows[0].OpenAiKey;
			Log.Information("OpenAI Key retrieved: {Key}", openAiKey);
		}
		catch (Exception ex)
		{
			Log.Error(ex, "GeneralParameters initialization error: {Message}", ex.Message);
		}
	}

	private sealed class SupabaseGeneralParametersRow
	{
		[JsonPropertyName("open_ai_key")]
		public string? OpenAiKey { get; init; }
	}
}