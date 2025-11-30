using System.Text.Json;

namespace Realm.Shared.Distribution;

public static class MapFirstUsePinStore
{
	private const string FileName = "map_first_use_pins.json";

	private static readonly object Gate = new();
	private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

	public static bool IsPinnedToDifferentKey(string dataDirectory, string mapName, string mapDirectory, string mapKey)
	{
		if (string.IsNullOrWhiteSpace(dataDirectory)) return false;

		string normalizedName = MapNameNormalizer.Normalize(mapName);
		if (normalizedName.Length == 0) return false;

		lock (Gate)
		{
			string path = PinFilePath(dataDirectory);
			PinDocument document = Load(path);
			Prune(document);
			PinRecord? active = Find(document, normalizedName);
			if (active == null) return false;

			return !string.Equals(active.MapKey, mapKey.Trim(), StringComparison.Ordinal);
		}
	}

	public static bool PinIfUnpinned(string dataDirectory, string mapName, string mapDirectory, string mapKey)
	{
		if (string.IsNullOrWhiteSpace(dataDirectory)) return false;

		string normalizedName = MapNameNormalizer.Normalize(mapName);
		if (normalizedName.Length == 0) return false;

		string fullDirectory = NormalizeDirectory(mapDirectory);
		string trimmedKey = mapKey.Trim();

		lock (Gate)
		{
			string path = PinFilePath(dataDirectory);
			PinDocument document = Load(path);
			bool pruned = Prune(document);
			PinRecord? active = Find(document, normalizedName);
			if (active != null)
			{
				if (pruned) Save(path, document);
				return string.Equals(active.MapKey, trimmedKey, StringComparison.Ordinal);
			}

			document.Pins.Add(new PinRecord
			{
				MapName = normalizedName,
				MapKey = trimmedKey,
				MapDirectory = fullDirectory,
				FirstSeenUtc = DateTimeOffset.UtcNow
			});
			Save(path, document);
			return true;
		}
	}

	public static string? TryGetPinnedKey(string dataDirectory, string mapName)
	{
		if (string.IsNullOrWhiteSpace(dataDirectory)) return null;

		string normalizedName = MapNameNormalizer.Normalize(mapName);
		if (normalizedName.Length == 0) return null;

		lock (Gate)
		{
			string path = PinFilePath(dataDirectory);
			PinDocument document = Load(path);
			bool pruned = Prune(document);
			if (pruned) Save(path, document);

			return Find(document, normalizedName)?.MapKey;
		}
	}

	public static void RemoveForDirectory(string dataDirectory, string mapDirectory)
	{
		if (string.IsNullOrWhiteSpace(dataDirectory)) return;

		string fullDirectory = NormalizeDirectory(mapDirectory);
		lock (Gate)
		{
			string path = PinFilePath(dataDirectory);
			PinDocument document = Load(path);
			int removed = document.Pins.RemoveAll(pin => string.Equals(NormalizeDirectory(pin.MapDirectory), fullDirectory, StringComparison.OrdinalIgnoreCase));
			if (removed > 0 || Prune(document)) Save(path, document);
		}
	}

	private static bool Prune(PinDocument document)
	{
		var kept = new List<PinRecord>(document.Pins.Count);
		var indexByName = new Dictionary<string, int>(StringComparer.Ordinal);
		foreach (PinRecord pin in document.Pins)
		{
			if (string.IsNullOrWhiteSpace(pin.MapName) || string.IsNullOrWhiteSpace(pin.MapKey) || string.IsNullOrWhiteSpace(pin.MapDirectory)) continue;
			if (!Directory.Exists(pin.MapDirectory)) continue;
			if (!File.Exists(Path.Combine(pin.MapDirectory, "manifest.json"))) continue;

			string normalizedName = MapNameNormalizer.Normalize(pin.MapName);
			if (normalizedName.Length == 0) continue;

			if (indexByName.TryGetValue(normalizedName, out int existingIndex))
			{
				if (pin.FirstSeenUtc < kept[existingIndex].FirstSeenUtc)
				{
					kept[existingIndex] = pin;
				}

				continue;
			}

			indexByName[normalizedName] = kept.Count;
			kept.Add(pin);
		}

		bool changed = kept.Count != document.Pins.Count;
		if (changed) document.Pins = kept;
		return changed;
	}

	private static PinRecord? Find(PinDocument document, string normalizedName)
	{
		return document.Pins.FirstOrDefault(pin => string.Equals(MapNameNormalizer.Normalize(pin.MapName), normalizedName, StringComparison.Ordinal));
	}

	private static PinDocument Load(string path)
	{
		try
		{
			if (File.Exists(path))
			{
				PinDocument? document = JsonSerializer.Deserialize<PinDocument>(File.ReadAllText(path), JsonOptions);
				if (document != null)
				{
					document.Pins ??= new List<PinRecord>();
					return document;
				}
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
		{
		}

		return new PinDocument();
	}

	private static void Save(string path, PinDocument document)
	{
		try
		{
			string? directory = Path.GetDirectoryName(path);
			if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
			File.WriteAllText(path, JsonSerializer.Serialize(document, JsonOptions));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
		}
	}

	private static string PinFilePath(string dataDirectory) => Path.Combine(dataDirectory, FileName);

	private static string NormalizeDirectory(string mapDirectory)
	{
		if (string.IsNullOrWhiteSpace(mapDirectory)) return string.Empty;
		try
		{
			return Path.GetFullPath(mapDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
		}
		catch (Exception)
		{
			return mapDirectory;
		}
	}

	private class PinDocument
	{
		public List<PinRecord> Pins { get; set; } = new();
	}

	private class PinRecord
	{
		public string MapName { get; set; } = string.Empty;
		public string MapKey { get; set; } = string.Empty;
		public string MapDirectory { get; set; } = string.Empty;
		public DateTimeOffset FirstSeenUtc { get; set; }
	}
}
