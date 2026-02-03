using Serilog;
using System.Diagnostics;
using System.Linq;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace maui_blazor_template.Services.MeetingRecordingServices.AI;

public sealed class MeetingOpenAiDiscussionPoints
{
	private const string SupabaseUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co";
	private const string SupabaseAnonKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6ImxuaHV5c3V3c3d2ZmpieXlmY21pIiwicm9sZSI6ImFub24iLCJpYXQiOjE3NjU1MzU4MzEsImV4cCI6MjA4MTExMTgzMX0.F5vcuCt0Pc3MzslWaxj8SXon-ZV5KWjfvIZBMhkHYPc";
	private const string SupabaseFunctionUrl = "https://lnhuysuwswvfjbyyfcmi.supabase.co/functions/v1/voizy-discussion-points";
	private static readonly HttpClient Http = new()
	{
		Timeout = TimeSpan.FromMinutes(5)
	};

    private const string SystemPrompt = @"#Roll 
        Din uppgift är att extrahera diskussionspunkter från en transkribering av ett möte hos vårdcentralen Hierta.

    ##Instruktioner
- Extrahera endast viktiga diskussionspunkter, frågor och ämnen som diskuterades.
- Lista varje diskussionspunkt på en separat rad.
- Håll dit svar så kort som möjligt.
- Svara endast med listan av diskussionspunkter, inget annat.";

	private sealed class DiscussionPointsRequest
	{
		[JsonPropertyName("transcriptionText")] public string? TranscriptionText { get; set; }
		[JsonPropertyName("recordingTemplate")] public string? RecordingTemplate { get; set; }
	}

	private sealed class DiscussionPointsResponse
	{
		[JsonPropertyName("discussionPoints")] public string? DiscussionPoints { get; set; }
		[JsonPropertyName("error")] public string? Error { get; set; }
	}


	public async Task<string?> ExtractDiscussionPointsAsync(string transcriptionText, string? recordingTemplate = null, CancellationToken cancellationToken = default)
	{
		if (string.IsNullOrWhiteSpace(transcriptionText))
		{
			Log.Warning("MeetingOpenAiDiscussionPoints: Empty transcription text provided");
			return null;
		}

		try
		{
			Log.Information("Start meeting discussion points extraction");
			var sw = Stopwatch.StartNew();

			var requestData = new DiscussionPointsRequest
			{
				TranscriptionText = transcriptionText,
				RecordingTemplate = recordingTemplate
			};

			string requestJson;
			try
			{
				requestJson = JsonSerializer.Serialize(requestData);
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to serialize discussion points request. TranscriptionLength: {Length}", transcriptionText.Length);
				return null;
			}

			Log.Debug("Supabase function discussion points request - URL: {Url}, TranscriptionLength: {Length}, Template: {Template}",
				SupabaseFunctionUrl, transcriptionText.Length, recordingTemplate);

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
				Log.Error("Meeting discussion points extraction failed. Status: {Status}, Body: {Body}, Headers: {Headers}",
					response.StatusCode, content, string.Join(", ", response.Headers.Select(h => $"{h.Key}: {string.Join(", ", h.Value)}")));
				return null;
			}

			DiscussionPointsResponse? parsed;
			try
			{
				parsed = JsonSerializer.Deserialize<DiscussionPointsResponse>(content);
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

			string discussionPoints;
			try
			{
				discussionPoints = parsed?.DiscussionPoints ?? string.Empty;
				if (string.IsNullOrEmpty(discussionPoints))
				{
					Log.Warning("Supabase function discussion points extraction returned empty result");
				}
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to extract discussion points from Supabase function response. HasParsedResponse: {HasResponse}", parsed != null);
				return null;
			}

			Log.Information("Done meeting discussion points extraction {ElapsedMs}ms", sw.ElapsedMilliseconds);

			return discussionPoints;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Meeting discussion points extraction cancelled");
			return null;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Meeting discussion points extraction error");
			return null;
		}
	}
}