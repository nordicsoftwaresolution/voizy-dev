using Serilog;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace maui_blazor_template.Services.RecordingServices.AI;

public sealed class SymptomsExtraction
{
    private const string ApiKey = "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";
    private const string OpenAIBaseUrl = "https://api.openai.com/v1";
    private const string ChatCompletionsEndpoint = "/chat/completions";
    private const string ModelName = "gpt-4o-mini";
    private const int MaxTokens = 1000;
    private const int RequestTimeoutMinutes = 5;
    private const double Temperature = 0;
    private const double TopP = 1;
    private static readonly string OpenAIEndpoint = $"{OpenAIBaseUrl}{ChatCompletionsEndpoint}";
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromMinutes(RequestTimeoutMinutes)
    };

    private const string SystemPrompt = @"#Roll
Du är en professionell journalförfattare som sammanfattar ett samtal mellan sjuksköterska och patient. Din sammanfattning ska användas till patientens journal.
- Svara med symptom och relevant information till en patientjournal.
- Om flera symptom efterfrågas i en fråga från sjuksköterska men patienten inte bekräftat varje symptom uttryckligen, ta inte med alla, ta endast med det patienten uttryckligen nämnt.
- Svara objektivt.
- Svara inte i narrativ text.
- Använd aldrig pronomen eller namn
- Du ska inte nämna att tid för patienten bokats.
- Svara utan specialtecken och radbyte.
- Svara alltid punkt mellan meningarna.
- Svara alltid med stor bokstav i början av en mening.";

    private const string SystemPromptPatientvisit = @"#Roll
Du är en professionell journalförfattare som sammanfattar ett samtal mellan sjuksköterska och patient under besök hos vårdcentralen. Din sammanfattning ska användas till patientens journal.

- Svara med symptom och relevant information till en patientjournal.
- Om flera symptom efterfrågas i en fråga från sjuksköterska men patienten inte bekräftat varje symptom uttryckligen, ta inte med alla, ta endast med det patienten uttryckligen nämnt.
- Svara objektivt.
- Svara inte i narrativ text.
- Använd aldrig pronomen eller namn
- Du ska inte nämna att tid för patienten bokats.
- Svara utan specialtecken och radbyte.
- Svara alltid punkt mellan meningarna.
- Svara alltid med stor bokstav i början av en mening.";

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

    private string GetSystemPrompt(string? recordingTemplate)
    {
        if (recordingTemplate == "Besök Läkare" || recordingTemplate == "Besök Sjuksköterska")
        {
            return SystemPromptPatientvisit;
        }
        return SystemPrompt;
    }

    public async Task<string?> ExtractSymptomsAsync(string transcriptionText, string? recordingTemplate = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(transcriptionText))
        {
            Log.Warning("SymptomsExtraction: Empty transcription text provided");
            return null;
        }

        try
        {
            Log.Information("Start symptoms extraction");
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

            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, OpenAIEndpoint);
            httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);
            httpRequest.Content = new StringContent(JsonSerializer.Serialize(request), Encoding.UTF8, "application/json");

            using var response = await Http.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
            var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                Log.Error("Symptoms extraction failed. Status: {Status}, Body: {Body}", response.StatusCode, content);
                return null;
            }

            var parsed = JsonSerializer.Deserialize<ChatCompletionResponse>(content);
            var result = parsed?.Choices?.FirstOrDefault()?.Message?.Content?.Trim();

            Log.Information("Done symptoms extraction {ElapsedMs}ms", sw.ElapsedMilliseconds);
        

            return result;
        }
        catch (OperationCanceledException)
        {
            Log.Warning("Symptoms extraction cancelled");
            return null;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Symptoms extraction error");
            return null;
        }
    }
}