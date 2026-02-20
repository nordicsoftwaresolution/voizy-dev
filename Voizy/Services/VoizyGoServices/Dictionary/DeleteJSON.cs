using Serilog;
using System.Text.Json;
using Microsoft.Maui.Storage;

namespace maui_blazor_template.Services;

public sealed class DictionaryDeleteJson
{
	private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
	{
		PropertyNameCaseInsensitive = true,
		WriteIndented = true
	};

	public async Task<bool> DeleteAsync(string misheard, CancellationToken cancellationToken = default)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(misheard))
			{
				Log.Warning("Dictionary JSON delete failed: empty misheard value");
				return false;
			}

			var path = DictionaryReadJson.ResolvePath();

			var map = await DictionaryReadJson.ReadMapAsync(path, cancellationToken).ConfigureAwait(false);
			var key = misheard.Trim();

			if (!map.ContainsKey(key))
			{
				Log.Warning("Dictionary JSON delete failed: key '{Key}' not found", key);
				return false;
			}

			map.Remove(key);

			await using var stream = File.Create(path);
			await JsonSerializer.SerializeAsync(stream, map, JsonOptions, cancellationToken).ConfigureAwait(false);

			Log.Information("Dictionary JSON deleted entry '{Misheard}' from {Path}", misheard, path);
			return true;
		}
		catch (OperationCanceledException)
		{
			Log.Warning("Dictionary JSON delete canceled.");
			return false;
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Failed to delete from Dictionary JSON: {Message}", ex.Message);
			return false;
		}
	}
}