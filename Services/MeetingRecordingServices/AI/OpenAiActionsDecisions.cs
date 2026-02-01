using Serilog;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Maui.Storage;

namespace maui_blazor_template.Services.MeetingRecordingServices.AI;

public sealed class MeetingOpenAiActionsDecisions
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
        Din uppgift är att extrahera åtgärder och beslut från en transkribering av ett möte hos vårdcentralen Hierta.

    ##Instruktioner
- Extrahera endast åtgärder, beslut och konkreta slutsatser från mötet.
- Lista varje åtgärd eller beslut på en separat rad.
- Håll dit svar så kort som möjligt.
- Om inga åtgärder eller beslut nämns, svara ""Inga åtgärder eller beslut tagna"".
- Svara endast med listan av åtgärder och beslut, inget annat.";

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

    public async Task<string?> ExtractActionsDecisionsAsync(string transcriptionText, string? recordingTemplate = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(transcriptionText))
        {
            Log.Warning("MeetingOpenAiActionsDecisions: Empty transcription text provided");
            return null;
        }

        try
        {
            Log.Information("Start meeting actions/decisions extraction");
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
                Log.Error("Meeting actions/decisions extraction failed. Status: {Status}, Body: {Body}", response.StatusCode, content);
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

            Log.Information("Done meeting actions/decisions extraction {ElapsedMs}ms {TotalTokens} tokens", sw.ElapsedMilliseconds, totalTokens);

            return result;
        }
        catch (OperationCanceledException)
        {
            Log.Warning("Meeting actions/decisions extraction cancelled");
            return null;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Meeting actions/decisions extraction error");
            return null;
        }
    }
}