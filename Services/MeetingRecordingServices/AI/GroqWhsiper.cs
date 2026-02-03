using Serilog;
using System.Diagnostics;
using System.Linq;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace maui_blazor_template.Services.MeetingRecordingServices.AI;

public sealed class MeetingGroqWhisper
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string SupabaseAnonKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6ImxuaHV5c3V3c3d2ZmpieXlmY21pIiwicm9sZSI6ImFub24iLCJpYXQiOjE3NjU1MzU4MzEsImV4cCI6MjA4MTExMTgzMX0.F5vcuCt0Pc3MzslWaxj8SXon-ZV5KWjfvIZBMhkHYPc";
	private const string SupabaseFunctionUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co/functions/v1/voizy-meeting-groq";
	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromMinutes(5)
	};
	private sealed class TranscriptionRequest
	{
		[JsonPropertyName("audioUrl")] public string? AudioUrl { get; set; }
	}

	private sealed class TranscriptionResponse
	{
		[JsonPropertyName("text")] public string? Text { get; set; }
		[JsonPropertyName("error")] public string? Error { get; set; }
	}


	public async Task<string?> TranscribeAsync(string audioUrl, CancellationToken cancellationToken = default)
	{
		if (string.IsNullOrWhiteSpace(audioUrl))
		{
			Log.Error("Meeting transcription: audio URL is null or empty");
			return null;
		}

		try
		{
			Log.Information("Start meeting transcription");
			var sw = Stopwatch.StartNew();

			var requestData = new TranscriptionRequest
			{
				AudioUrl = audioUrl
			};

			string requestJson;
			try
			{
				requestJson = JsonSerializer.Serialize(requestData);
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to serialize transcription request. AudioUrl: {AudioUrl}", audioUrl);
				return null;
			}

			Log.Debug("Supabase function transcription request - URL: {Url}, Audio URL: {AudioUrl}", SupabaseFunctionUrl, audioUrl);

			using var request = new HttpRequestMessage(HttpMethod.Post, SupabaseFunctionUrl)
			{
				Content = new StringContent(requestJson, System.Text.Encoding.UTF8, "application/json")
			};
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", SupabaseAnonKey);

			using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			string content;
			try
			{
				content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to read Supabase function response content. StatusCode: {StatusCode}", response.StatusCode);
				return null;
			}

			if (!response.IsSuccessStatusCode)
			{
				Log.Error("Meeting transcription failed. Status: {Status}, Body: {Body}, Headers: {Headers}",
					response.StatusCode, content, string.Join(", ", response.Headers.Select(h => $"{h.Key}: {string.Join(", ", h.Value)}")));
				return null;
			}

			TranscriptionResponse? parsed;
			try
			{
				parsed = JsonSerializer.Deserialize<TranscriptionResponse>(content);
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to parse Supabase function response JSON. ContentLength: {Length}", content?.Length ?? 0);
				return null;
			}

			if (!string.IsNullOrEmpty(parsed?.Error))
			{
				Log.Error("Supabase function returned error: {Error}", parsed.Error);
				return null;
			}

			string transcriptionText;
			try
			{
				transcriptionText = parsed?.Text ?? string.Empty;
				if (string.IsNullOrEmpty(transcriptionText))
				{
					Log.Warning("Supabase function transcription returned empty text");
				}
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to extract transcription text from response. HasParsedResponse: {HasResponse}", parsed != null);
				return null;
			}

			Log.Information("Done meeting transcription {ElapsedMs}ms", sw.ElapsedMilliseconds);

			return transcriptionText;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Meeting transcription cancelled for URL: {Url}", audioUrl);
			return null;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Meeting transcription error for URL: {Url}", audioUrl);
			return null;
		}
	}

}