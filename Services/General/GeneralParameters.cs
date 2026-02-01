using Serilog;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Maui.Storage;

namespace maui_blazor_template.Services;

public sealed class GeneralParameters
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string TablePath = "/rest/v1/general-parameters";
	private const string ApiKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6ImxuaHV5c3V3c3d2ZmpieXlmY21pIiwicm9sZSI6ImFub24iLCJpYXQiOjE3NjU1MzU4MzEsImV4cCI6MjA4MTExMTgzMX0.F5vcuCt0Pc3MzslWaxj8SXon-ZV5KWjfvIZBMhkHYPc";

	// SecureStorage keys
	private const string OpenAiKeyStorageKey = "openai_key";
	private const string GroqKeyStorageKey = "groq_key";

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
			var url = $"{SupabaseUrl}{TablePath}?select=open_ai_key,groq_key";

			using var request = new HttpRequestMessage(HttpMethod.Get, url);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);
			request.Headers.Add("apikey", ApiKey);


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
			if (!string.IsNullOrEmpty(openAiKey))
			{
				await SecureStorage.SetAsync(OpenAiKeyStorageKey, openAiKey);
			}
			else
			{
				Log.Warning("OpenAI Key retrieved but was empty or null");
			}

			var groqKey = rows[0].GroqKey;
			if (!string.IsNullOrEmpty(groqKey))
			{
				await SecureStorage.SetAsync(GroqKeyStorageKey, groqKey);
			}
			else
			{
				Log.Warning("Groq Key retrieved but was empty or null");
			}
		}
		catch (Exception ex)
		{
			Log.Error(ex, "GeneralParameters initialization error: {Message}", ex.Message);
		}
	}

	public async Task<string?> GetOpenAiKeyAsync()
	{
		try
		{
			var key = await SecureStorage.GetAsync(OpenAiKeyStorageKey);
			return key;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Failed to retrieve OpenAI key from SecureStorage");
			return null;
		}
	}

	public async Task<string?> GetGroqKeyAsync()
	{
		try
		{
			var key = await SecureStorage.GetAsync(GroqKeyStorageKey);
			return key;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Failed to retrieve Groq key from SecureStorage");
			return null;
		}
	}

	private sealed class SupabaseGeneralParametersRow
	{
		[JsonPropertyName("open_ai_key")]
		public string? OpenAiKey { get; init; }

		[JsonPropertyName("groq_key")]
		public string? GroqKey { get; init; }
	}
}