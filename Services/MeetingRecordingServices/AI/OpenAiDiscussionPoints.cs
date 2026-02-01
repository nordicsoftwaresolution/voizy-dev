using Serilog;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Maui.Storage;

namespace maui_blazor_template.Services.MeetingRecordingServices.AI;

public sealed class MeetingOpenAiDiscussionPoints
{
    private const string OpenAIBaseUrl = "https://api.openai.com/v1";
    private const string ChatCompletionsEndpoint = "/chat/completions";
    private const string ModelName = "gpt-4o-mini";
    private const int MaxTokens = 1000;
    private const int RequestTimeoutMinutes = 5;
    private const double Temperature = 0;
    private const double TopP = 1;
    private const string OpenAiKeyStorageKey = "openai_key";
    private static readonly string OpenAIEndpoint = $"{OpenAIBaseUrl}{ChatCompletionsEndpoint}";
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromMinutes(RequestTimeoutMinutes)
    };

    private const string SystemPrompt = @"#Roll 
        Din uppgift är att extrahera diskussionspunkter från en transkribering av ett möte hos vårdcentralen Hierta.

    ##Instruktioner
- Extrahera endast viktiga diskussionspunkter, frågor och ämnen som diskuterades.
- Lista varje diskussionspunkt på en separat rad.
- Håll dit svar så kort som möjligt.
- Svara endast med listan av diskussionspunkter, inget annat.";

    private sealed class ChatCompletionRequest
    {
        [JsonPropertyName("model")] public string Model { get; set; } = string.Empty;
        [JsonPropertyName("messages")] public List<ChatMessage> Messages { get; set; } = new();
        [JsonPropertyName("max_tokens")] public int MaxTokens { get; set; }
        [JsonPropertyName("temperature")] public double Temperature { get; set; }
        [JsonPropertyName("top_p")] public double TopP { get; set; }
    }

    private sealed class ChatMessage
    {
        [JsonPropertyName("role")] public string Role { get; set; } = string.Empty;
        [JsonPropertyName("content")] public string Content { get; set; } = string.Empty;
    }

    private sealed class ChatCompletionResponse
    {
        [JsonPropertyName("choices")] public List<Choice> Choices { get; set; } = new();
        [JsonPropertyName("usage")] public Usage? Usage { get; set; }
    }

    private sealed class Usage
    {
        [JsonPropertyName("total_tokens")] public int? TotalTokens { get; set; }
    }

    private sealed class Choice
    {
        [JsonPropertyName("message")] public ChatMessage Message { get; set; } = new();
    }

    private static async Task<string?> GetOpenAiKeyAsync()
    {
        try
        {
            return await SecureStorage.GetAsync(OpenAiKeyStorageKey);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to retrieve OpenAI key from SecureStorage");
            return null;
        }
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

            var request = new ChatCompletionRequest
            {
                Model = ModelName,
                Messages = new List<ChatMessage>
                {
                    new() { Role = "system", Content = SystemPrompt },
                    new() { Role = "user", Content = transcriptionText }
                },
                MaxTokens = MaxTokens,
                Temperature = Temperature,
                TopP = TopP
            };

            var apiKey = await GetOpenAiKeyAsync();
            if (string.IsNullOrEmpty(apiKey))
            {
                Log.Error("OpenAI key not available from SecureStorage");
                return null;
            }

            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, OpenAIEndpoint);
            httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            httpRequest.Content = new StringContent(JsonSerializer.Serialize(request), Encoding.UTF8, "application/json");

            using var response = await Http.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
            var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                Log.Error("Meeting discussion points extraction failed. Status: {Status}, Body: {Body}", response.StatusCode, content);
                return null;
            }

            ChatCompletionResponse? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<ChatCompletionResponse>(content);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to parse OpenAI response JSON. Content length: {Length}", content?.Length ?? 0);
                return null;
            }

            var result = parsed?.Choices?.FirstOrDefault()?.Message?.Content?.Trim();
            var totalTokens = parsed?.Usage?.TotalTokens ?? 0;

            if (parsed?.Choices == null || !parsed.Choices.Any())
            {
                Log.Warning("OpenAI response contained no choices. Response may be incomplete");
            }

            Log.Information("Done meeting discussion points extraction {ElapsedMs}ms {TotalTokens} tokens", sw.ElapsedMilliseconds, totalTokens);

            return result;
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