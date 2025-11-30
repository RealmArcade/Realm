using Realm.Shared.Services;

namespace Realm.Shared.Distribution;

public static class MapSaveStorage
{
	public const string SavedDataFolderName = "saved_data";
	public const string BackupsFolderName = "saved_data_backups";

	public static string EncodeMapKey(string? mapKey)
	{
		string key = mapKey?.Trim() ?? string.Empty;
		if (key.Length == 0) return "unsigned";

		return key.Replace('+', '-').Replace('/', '_').TrimEnd('=');
	}

	public static string SanitizeMapName(string? mapName)
	{
		string name = Path.GetFileNameWithoutExtension((mapName ?? string.Empty).Replace('\\', '/'));
		foreach (char invalid in Path.GetInvalidFileNameChars())
		{
			name = name.Replace(invalid, '_');
		}

		name = name.Trim().TrimEnd('.');
		if (string.IsNullOrWhiteSpace(name) || name == "." || name == "..") return "DefaultMap";
		return name;
	}

	public static string FolderName(string mapName, string? mapKey)
	{
		return $"{SanitizeMapName(mapName)}_{EncodeMapKey(mapKey)}";
	}

	public static string DirectoryFor(string rootDataDirectory, string mapName, string? mapKey)
	{
		return Path.Combine(rootDataDirectory, SavedDataFolderName, FolderName(mapName, mapKey));
	}

	public static string BackupsDirectoryFor(string rootDataDirectory, string mapName, string? mapKey)
	{
		return Path.Combine(rootDataDirectory, BackupsFolderName, FolderName(mapName, mapKey));
	}

	public static string ReadMapKey(string mapDirectory)
	{
		if (string.IsNullOrWhiteSpace(mapDirectory)) return string.Empty;

		string manifestPath = Path.Combine(mapDirectory, "manifest.json");
		if (!File.Exists(manifestPath)) return string.Empty;

		try
		{
			byte[] bytes = File.ReadAllBytes(manifestPath);
			string json = System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
			MapManifest manifest = MapFileService.LoadManifestFromJson(json);
			return manifest.AuthorKey?.Trim() ?? string.Empty;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
		{
			return string.Empty;
		}
	}

	public static string ResolveMapKey(string rootDataDirectory, string mapName)
	{
		if (string.IsNullOrWhiteSpace(rootDataDirectory) || string.IsNullOrWhiteSpace(mapName)) return string.Empty;

		string? pinnedKey = MapFirstUsePinStore.TryGetPinnedKey(rootDataDirectory, mapName);
		if (!string.IsNullOrEmpty(pinnedKey)) return pinnedKey;

		string normalizedName = MapNameNormalizer.Normalize(mapName);
		if (normalizedName.Length == 0) return string.Empty;

		string mapsRoot = Path.Combine(rootDataDirectory, "maps");
		if (!Directory.Exists(mapsRoot)) return string.Empty;

		try
		{
			string[] manifestPaths = Directory.GetFiles(mapsRoot, "manifest.json", SearchOption.AllDirectories);
			Array.Sort(manifestPaths, StringComparer.OrdinalIgnoreCase);
						foreach (string manifestPath in manifestPaths)
			{
				try
				{
					byte[] bytes = File.ReadAllBytes(manifestPath);
					string json = System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
					MapManifest manifest = MapFileService.LoadManifestFromJson(json);
					if (MapNameNormalizer.Normalize(manifest.MapName) != normalizedName) continue;

					string key = manifest.AuthorKey?.Trim() ?? string.Empty;
					if (key.Length > 0) return key;
				}
				catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
				{
				}
			}

		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
		}

		return string.Empty;
	}
}
