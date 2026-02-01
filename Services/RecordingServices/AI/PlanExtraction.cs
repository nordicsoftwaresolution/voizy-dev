using Serilog;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Maui.Storage;

namespace maui_blazor_template.Services.RecordingServices.AI;

public sealed class PlanExtraction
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
        - Din uppgift är att extrahera vad patient och sjuksköterska kommit fram till för överenskommen åtgärd för patienten under samtalet.
        - Om tid bokas i samtal svara alltid så att tidpunkter återges exakt såsom de nämns i samtalet, inklusive om det gäller idag, imorgon eller annan specifik dag.
        - Använd aldrig pronomen eller namn.
        - Svara alltid med överenskommen åtgärd i kort objektiv form och ej narrativ text.
        - Svara alltid utan specialtecken och radbyte.
        - Svara alltid punkt och stor bokstav i början av mening.";

    private const string SystemPromptPatientvisit = @"#Roll
        - Din uppgift är att extrahera vad patient och sjuksköterska kommit fram till för överenskommen åtgärd för patienten under besök hos vårdcentralen.
        - Om tid bokas under besöket svara alltid så att tidpunkter återges exakt såsom de nämns i samtalet, inklusive om det gäller idag, imorgon eller annan specifik dag.
        - Använd aldrig pronomen eller namn.
        - Svara alltid med överenskommen åtgärd i kort objektiv form och ej narrativ text.
        - Svara alltid utan specialtecken och radbyte.
        - Svara alltid punkt och stor bokstav i början av mening.";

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

    private string GetSystemPrompt(string? recordingTemplate)
    {
        if (recordingTemplate == "Besök Läkare" || recordingTemplate == "Besök Sjuksköterska")
        {
            return SystemPromptPatientvisit;
        }
        return SystemPrompt;
    }

    public async Task<string?> ExtractPlanAsync(string transcriptionText, string? recordingTemplate = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(transcriptionText))
        {
            Log.Warning("PlanExtraction: Empty transcription text provided");
            return null;
        }

        try
        {
            Log.Information("Start plan extraction");
            var sw = Stopwatch.StartNew();

            var request = new ChatCompletionRequest
            {
                Model = ModelName,
                Messages = new List<ChatMessage>
                {
                    new() { Role = "system", Content = GetSystemPrompt(recordingTemplate) },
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
            string requestJson;
            try
            {
                requestJson = JsonSerializer.Serialize(request);
                httpRequest.Content = new StringContent(requestJson, Encoding.UTF8, "application/json");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to serialize OpenAI request. TranscriptionLength: {Length}", transcriptionText.Length);
                return null;
            }

            using var response = await Http.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
            string content;
            try
            {
                content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to read OpenAI response content. StatusCode: {StatusCode}", response.StatusCode);
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                Log.Error("Plan extraction failed. Status: {Status}, Body: {Body}", response.StatusCode, content);
                return null;
            }

            ChatCompletionResponse? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<ChatCompletionResponse>(content);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to parse OpenAI response JSON. ContentLength: {Length}", content?.Length ?? 0);
                return null;
            }

            string? result;
            try
            {
                result = parsed?.Choices?.FirstOrDefault()?.Message?.Content?.Trim();
                if (string.IsNullOrEmpty(result))
                {
                    Log.Warning("Plan extraction returned empty result. ResponseChoices: {ChoicesCount}",
                        parsed?.Choices?.Count ?? 0);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to extract result from OpenAI response. HasChoices: {HasChoices}, ChoicesCount: {Count}",
                    parsed?.Choices != null, parsed?.Choices?.Count ?? 0);
                return null;
            }

            Log.Information("Done plan extraction {ElapsedMs}ms", sw.ElapsedMilliseconds);

            return result;
        }
        catch (OperationCanceledException)
        {
            Log.Warning("Plan extraction cancelled");
            return null;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Plan extraction error");
            return null;
        }
    }
}