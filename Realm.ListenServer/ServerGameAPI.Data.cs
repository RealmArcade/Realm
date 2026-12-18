using Realm.MapAPI;
using Realm.Shared.Distribution;

namespace Realm.ListenServer;

public partial class ServerGameAPI
{
	public void WriteSavedData(string fileName, string content) => _savedData.Write(_paths.MapName, _paths.MapKey, fileName, content);

	public string ReadSavedData(string fileName, string sourceMapName = "")
	{
		if (string.IsNullOrWhiteSpace(sourceMapName))
		{
			return _savedData.Read(_paths.MapName, _paths.MapKey, fileName);
		}

		string sourceKey = MapSaveStorage.ResolveMapKey(_paths.DataDirectory, sourceMapName);
		return _savedData.Read(sourceMapName, sourceKey, fileName);
	}

	public string GetMapKey(string sourceMapName = "")
	{
		if (string.IsNullOrWhiteSpace(sourceMapName)) return _paths.MapKey;
		if (string.Equals(sourceMapName, _paths.MapName, StringComparison.OrdinalIgnoreCase)) return _paths.MapKey;
		return MapSaveStorage.ResolveMapKey(_paths.DataDirectory, sourceMapName);
	}

	public string SavedDataDirectory => _savedData.DirectoryFor(_paths.MapName, _paths.MapKey);

	public void GenerateMapDirectory(string mapName, string? targetDirectory = null)
	{
		_log.Write($"a map asked the authority to generate a map folder for '{mapName}', which is an editor operation the authority does not perform");
	}
}
