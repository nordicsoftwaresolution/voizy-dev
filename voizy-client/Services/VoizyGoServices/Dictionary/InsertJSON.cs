using Serilog;
using System.Text.Json;
using Microsoft.Maui.Storage;

namespace maui_blazor_template.Services;

public sealed class DictionaryInsertJson
{
	private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
	{
		PropertyNameCaseInsensitive = true,
		WriteIndented = true
	};

	public async Task<bool> AddOrUpdateAsync(string misheard, string correct, CancellationToken cancellationToken = default)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(misheard) || string.IsNullOrWhiteSpace(correct))
			{
				Log.Warning("Dictionary JSON add failed: empty values");
				return false;
			}

			var path = DictionaryReadJson.ResolvePath();

			var map = await DictionaryReadJson.ReadMapAsync(path, cancellationToken).ConfigureAwait(false);
			map[misheard.Trim()] = correct.Trim();

			await using var stream = File.Create(path);
			await JsonSerializer.SerializeAsync(stream, map, JsonOptions, cancellationToken).ConfigureAwait(false);

			Log.Information("Dictionary JSON wrote entry '{Misheard}' -> '{Correct}' to {Path}", misheard, correct, path);
			return true;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Dictionary JSON add canceled.");
			return false;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Failed to write Dictionary JSON: {Message}", ex.Message);
			return false;
		}
	}
}
