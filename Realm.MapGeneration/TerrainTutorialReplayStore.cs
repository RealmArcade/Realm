using System.IO;
using System.Text.Json;

namespace Realm.MapGeneration;

public static class TerrainTutorialReplayStore
{
	private static readonly JsonSerializerOptions SerializerOptions = new()
	{
		WriteIndented = false
	};

	public static void Save(string path, TerrainTutorialReplay replay)
	{
		string? directory = Path.GetDirectoryName(path);
		if (!string.IsNullOrEmpty(directory))
		{
			Directory.CreateDirectory(directory);
		}

		File.WriteAllText(path, JsonSerializer.Serialize(replay, SerializerOptions));
	}

	public static TerrainTutorialReplay Load(string path)
	{
		return JsonSerializer.Deserialize<TerrainTutorialReplay>(File.ReadAllText(path), SerializerOptions)
		       ?? new TerrainTutorialReplay();
	}
}
