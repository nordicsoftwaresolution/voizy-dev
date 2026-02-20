using Serilog;
using System.Text.Json;
using Microsoft.Maui.Storage;

namespace maui_blazor_template.Services;

public sealed class DictionaryReadJson
{
	private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
	{
		PropertyNameCaseInsensitive = true,
		WriteIndented = true
	};

	private const string FileName = "dictionary.json";

	public async Task<IReadOnlyList<DictionaryRow>> GetAsync(CancellationToken cancellationToken = default)
	{
		try
		{
			var path = ResolvePath();
			await EnsureFileExistsAsync(path, cancellationToken).ConfigureAwait(false);

			await using var stream = File.OpenRead(path);
			var map = await JsonSerializer.DeserializeAsync<Dictionary<string, string>>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);

			if (map is null || map.Count == 0)
			{
				Log.Warning("Dictionary JSON loaded but contained no entries.");
				return Array.Empty<DictionaryRow>();
			}

			var rows = map
				.Select((pair, index) => new DictionaryRow(
					Id: (index + 1).ToString(),
					Misheard: pair.Key?.Trim() ?? string.Empty,
					Correct: pair.Value?.Trim() ?? string.Empty
				))
				.ToList();

			Log.Information("Start Dictionary");

			return rows;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Dictionary JSON load canceled.");
			return Array.Empty<DictionaryRow>();
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Failed to read Dictionary JSON: {Message}", ex.Message);
			return Array.Empty<DictionaryRow>();
		}
	}

	internal static string ResolvePath()
	{
		return Path.Combine(FileSystem.AppDataDirectory, FileName);
	}

	internal static async Task<Dictionary<string, string>> ReadMapAsync(string path, CancellationToken cancellationToken)
	{
		await EnsureFileExistsAsync(path, cancellationToken).ConfigureAwait(false);

		await using var stream = File.OpenRead(path);
		var map = await JsonSerializer.DeserializeAsync<Dictionary<string, string>>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);

		return map is null
			? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
			: new Dictionary<string, string>(map, StringComparer.OrdinalIgnoreCase);
	}

	private static async Task EnsureFileExistsAsync(string path, CancellationToken cancellationToken)
	{
		var directory = Path.GetDirectoryName(path);
		if (!string.IsNullOrEmpty(directory))
		{
			Directory.CreateDirectory(directory);
		}

		if (!File.Exists(path))
		{
			await File.WriteAllTextAsync(path, "{}", cancellationToken).ConfigureAwait(false);
		}
	}
}