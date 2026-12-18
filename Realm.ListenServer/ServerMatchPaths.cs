using Realm.Shared.Distribution;
using Realm.Shared.Maps;
using Realm.Shared.Services;

namespace Realm.ListenServer;

public record ServerMatchPaths(string MapPath, string MapName, string DataDirectory, string LogDirectory, string MapKey = "")
{
	public string BaseLocaleDirectory => Path.Combine(AppContext.BaseDirectory, "locale");

	public string MapLocaleDirectory => Path.Combine(MapPath, "locale");

	public static ServerMatchPaths From(ServerArguments arguments)
	{
		string mapName = ResolveMapName(arguments);
		string? logDirectory = Path.GetDirectoryName(Path.GetFullPath(arguments.LogPath));
		return new ServerMatchPaths(arguments.MapPath, mapName, arguments.DataPath, logDirectory ?? string.Empty, ReadMapKey(arguments.MapPath));
	}

	private static string ResolveMapName(ServerArguments arguments)
	{
		if (!string.IsNullOrWhiteSpace(arguments.MapName)) return arguments.MapName.Trim();

		try
		{
			string manifestName = MapFileService.LoadManifest(arguments.MapPath).MapName?.Trim() ?? string.Empty;
			if (manifestName.Length > 0) return manifestName;
		}
		catch (Exception)
		{
		}

		string folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(arguments.MapPath));
		return string.IsNullOrEmpty(folderName) ? "map" : folderName;
	}

	public static ServerMatchPaths ForMap(LoadedMap map, string mapPath, string dataDirectory = "", string logDirectory = "")
	{
		string mapName = string.IsNullOrEmpty(map.Metadata.MapProperties?.MapName)
			? Path.GetFileName(Path.TrimEndingDirectorySeparator(mapPath))
			: map.Metadata.MapProperties!.MapName!;
		return new ServerMatchPaths(mapPath, string.IsNullOrEmpty(mapName) ? "map" : mapName, dataDirectory, logDirectory, ReadMapKey(mapPath));
	}

	private static string ReadMapKey(string mapPath)
	{
		if (string.IsNullOrWhiteSpace(mapPath)) return string.Empty;
		string directory = File.Exists(mapPath) ? Path.GetDirectoryName(mapPath) ?? string.Empty : mapPath;
		return MapSaveStorage.ReadMapKey(directory);
	}
}
