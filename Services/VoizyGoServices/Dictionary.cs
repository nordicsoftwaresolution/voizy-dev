using Serilog;
using System.Text.RegularExpressions;

namespace maui_blazor_template.Services;

public sealed class Dictionary
{
    private readonly DictionaryReadJson _dictionaryReadJson;

    public Dictionary(DictionaryReadJson dictionaryReadJson)
    {
        _dictionaryReadJson = dictionaryReadJson ?? throw new ArgumentNullException(nameof(dictionaryReadJson));
    }

    /// <summary>
    /// Processes the transcription text and replaces words based on the dictionary.
    /// Performs case-insensitive whole-word matching and replacement.
    /// </summary>
    /// <param name="transcriptionText">The text from transcription correction to process</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>The processed text with dictionary replacements applied</returns>
    public async Task<string> ProcessTextAsync(string transcriptionText, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(transcriptionText))
        {
            return transcriptionText;
        }

        var startTime = DateTime.UtcNow;

        try
        {
            // Get the dictionary from the JSON service
            var dictionaryRows = await _dictionaryReadJson.GetAsync(cancellationToken).ConfigureAwait(false);

            if (dictionaryRows.Count == 0)
            {
                Log.Information("No dictionary entries found, returning original text");
                return transcriptionText;
            }

            // Create a case-insensitive dictionary for lookups
            var replacementDictionary = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in dictionaryRows)
            {
                if (!string.IsNullOrWhiteSpace(row.Misheard) && !string.IsNullOrWhiteSpace(row.Correct))
                {
                    replacementDictionary[row.Misheard.Trim()] = row.Correct.Trim();
                }
            }

            if (replacementDictionary.Count == 0)
            {
                Log.Information("No valid dictionary replacements found, returning original text");
                return transcriptionText;
            }

            var processedText = transcriptionText;

            // Sort by length descending to handle longer matches first (avoid partial replacements)
            var sortedReplacements = replacementDictionary
                .OrderByDescending(kvp => kvp.Key.Length)
                .ToList();

            foreach (var replacement in sortedReplacements)
            {
                var misheardWord = Regex.Escape(replacement.Key);
                var correctWord = replacement.Value;

                // Use word boundaries to ensure whole word matching only
                var pattern = $@"\b{Regex.Escape(replacement.Key)}\b";

                // Perform case-insensitive replacement
                processedText = Regex.Replace(processedText, pattern, correctWord, RegexOptions.IgnoreCase);
            }

            var elapsedMs = (int)(DateTime.UtcNow - startTime).TotalMilliseconds;
            Log.Information("Done Dictionary Applied {Count} entries in {ElapsedMs}ms",
                replacementDictionary.Count, elapsedMs);

            return processedText;
        }
        catch (OperationCanceledException)
        {
            Log.Warning("Dictionary text processing was canceled");
            return transcriptionText;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to process transcription text with dictionary: {Message}", ex.Message);
            return transcriptionText; // Return original text on error
        }
    }
}