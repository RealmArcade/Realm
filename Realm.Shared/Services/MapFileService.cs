using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Realm.Shared.Distribution;
using Realm.Shared.Metadata;
using Realm.Shared.Terrain;

namespace Realm.Shared.Services;

public static class MapFileService
{
	public const string ScriptOutputDirectoryName = "script";

	public const string RetiredBuildFlavorFileName = ".build-flavor";

	public const string DebugBuildFlavor = "Debug";
	public const string ReleaseBuildFlavor = "Release";

	public const string DebugScriptNameInfix = ".debug";

	public static Action<string>? FileWritten { get; set; }

	public static string ResolveScriptOutputDirectory(string mapFolder) => Path.Combine(mapFolder, "bin", ScriptOutputDirectoryName);

	public const string ScriptStagingDirectoryNamePrefix = ".build-";

	public static string ResolveScriptStagingDirectory(string mapFolder, bool isDebug) => Path.Combine(mapFolder, "bin", ScriptStagingDirectoryNamePrefix + (isDebug ? DebugBuildFlavor : ReleaseBuildFlavor).ToLowerInvariant());

	public static string ScriptFileNameForFlavor(string scriptFileName, bool isDebug)
	{
		return isDebug ? Path.GetFileNameWithoutExtension(scriptFileName) + DebugScriptNameInfix + ".wasm" : scriptFileName;
	}

	public static bool IsDebugScriptFileName(string scriptFileName)
	{
		return scriptFileName.EndsWith(DebugScriptNameInfix + ".wasm", StringComparison.OrdinalIgnoreCase);
	}

	private static readonly JsonSerializerOptions ManifestJsonOptions = new()
	{
		AllowTrailingCommas = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		WriteIndented = true,
		PropertyNameCaseInsensitive = true,
		UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
		Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
	};

	private static readonly JsonSerializerOptions MetadataJsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		IncludeFields = true,
		WriteIndented = true,
		UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
		Converters = { new JsonStringEnumConverter() },
		Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
	};

	private static readonly JsonSerializerOptions TerrainJsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		IncludeFields = true,
		WriteIndented = true,
		UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
		Converters = { new JsonStringEnumConverter() },
		Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
	};

	public static string ResolvePath(string? pathOrDirectory, string targetFileName)
	{
		if (string.IsNullOrWhiteSpace(pathOrDirectory))
		{
			return targetFileName;
		}

		if (Directory.Exists(pathOrDirectory) || !pathOrDirectory.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
		{
			return Path.Combine(pathOrDirectory, targetFileName);
		}

		return pathOrDirectory;
	}

	public static MapManifest LoadManifest(string pathOrDirectory)
	{
		string targetPath = ResolvePath(pathOrDirectory, "manifest.json");
		if (!File.Exists(targetPath))
		{
			return new MapManifest();
		}

		string json = File.ReadAllText(targetPath);
		return DeserializeOrExplain<MapManifest>(json, ManifestJsonOptions, targetPath) ?? new MapManifest();
	}

	public static MapManifest LoadManifestFromJson(string json)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			return new MapManifest();
		}

		return JsonSerializer.Deserialize<MapManifest>(json, ManifestJsonOptions) ?? new MapManifest();
	}

	public static void SaveManifest(string pathOrDirectory, MapManifest manifest)
	{
		if (manifest == null) return;
		string targetPath = ResolvePath(pathOrDirectory, "manifest.json");
		string? dir = Path.GetDirectoryName(targetPath);
		if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
		{
			Directory.CreateDirectory(dir);
		}

		string json = SaveManifestToJson(manifest);
		WriteAllTextAtomically(targetPath, json);
	}

	public static string SaveManifestToJson(MapManifest manifest)
	{
		return JsonSerializer.Serialize(manifest, ManifestJsonOptions);
	}

	public static MapMetadata LoadMetadata(string? pathOrDirectory)
	{
		string targetPath = ResolvePath(pathOrDirectory, "metadata.json");
		if (!File.Exists(targetPath))
		{
			return new MapMetadata();
		}

		string json = File.ReadAllText(targetPath);
		return DeserializeOrExplain<MapMetadata>(json, MetadataJsonOptions, targetPath) ?? new MapMetadata();
	}

	public static MapMetadata LoadMetadataFromJson(string json)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			return new MapMetadata();
		}

		return JsonSerializer.Deserialize<MapMetadata>(json, MetadataJsonOptions) ?? new MapMetadata();
	}

	public static void SaveMetadata(string pathOrDirectory, MapMetadata metadata)
	{
		if (metadata == null) return;
		metadata.Signature = null;
		string targetPath = ResolvePath(pathOrDirectory, "metadata.json");
		string? dir = Path.GetDirectoryName(targetPath);
		if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
		{
			Directory.CreateDirectory(dir);
		}

		string json = SaveMetadataToJson(metadata);
		WriteAllTextAtomically(targetPath, json);
	}

	public static string SaveMetadataToJson(MapMetadata metadata)
	{
		return JsonSerializer.Serialize(metadata, MetadataJsonOptions);
	}

	public static string SaveUnsignedMetadataToJson(MapMetadata metadata)
	{
		if (metadata == null) return string.Empty;
		string? signature = metadata.Signature;
		metadata.Signature = null;
		try
		{
			return SaveMetadataToJson(metadata);
		}
		finally
		{
			metadata.Signature = signature;
		}
	}

	public static void SaveSignedMetadata(string pathOrDirectory, MapMetadata metadata, string signatureBase64)
	{
		if (metadata == null || string.IsNullOrWhiteSpace(signatureBase64)) return;
		metadata.Signature = signatureBase64;
		string targetPath = ResolvePath(pathOrDirectory, "metadata.json");
		string? dir = Path.GetDirectoryName(targetPath);
		if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
		{
			Directory.CreateDirectory(dir);
		}

		WriteAllTextAtomically(targetPath, SaveMetadataToJson(metadata));
	}

	public static MapSaveData LoadTerrain(string pathOrDirectory)
	{
		string targetPath = ResolvePath(pathOrDirectory, "terrain.json");
		if (!File.Exists(targetPath))
		{
			return new MapSaveData();
		}

		string json = File.ReadAllText(targetPath);
		return DeserializeOrExplain<MapSaveData>(json, TerrainJsonOptions, targetPath) ?? new MapSaveData();
	}

	public static MapSaveData LoadTerrainFromJson(string json)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			return new MapSaveData();
		}

		return JsonSerializer.Deserialize<MapSaveData>(json, TerrainJsonOptions) ?? new MapSaveData();
	}

	public static void SaveTerrain(string pathOrDirectory, MapSaveData terrain)
	{
		if (terrain == null) return;
		string targetPath = ResolvePath(pathOrDirectory, "terrain.json");
		string? dir = Path.GetDirectoryName(targetPath);
		if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
		{
			Directory.CreateDirectory(dir);
		}

		string json = SaveTerrainToJson(terrain);
		WriteAllTextAtomically(targetPath, json);
	}

	public static string SaveTerrainToJson(MapSaveData terrain)
	{
		return JsonSerializer.Serialize(terrain, TerrainJsonOptions);
	}

	private static T? DeserializeOrExplain<T>(string json, JsonSerializerOptions options, string targetPath) where T : class
	{
		try
		{
			return JsonSerializer.Deserialize<T>(json, options);
		}
		catch (JsonException exception)
		{
			throw new JsonException(ExplainFailure(targetPath, exception), exception.Path, exception.LineNumber, exception.BytePositionInLine, exception);
		}
	}

	private static string ExplainFailure(string targetPath, JsonException exception)
	{
		string location = string.IsNullOrEmpty(exception.Path) ? "" : $" at {exception.Path}";
		string line = exception.LineNumber is long lineNumber ? $" (line {lineNumber + 1})" : "";
		return $"{Path.GetFileName(targetPath)} in '{targetPath}' cannot be read by this build{location}{line}: {exception.Message} " +
			"Oopen it in the map editor to upgrade its file formats before playing.";
	}

	public static void WriteAllTextAtomically(string targetPath, string contents)
	{
		AtomicFileWriter.WriteAllText(targetPath, contents);
		NotifyFileWritten(targetPath);
	}

	public static void NotifyFileWritten(string targetPath)
	{
		FileWritten?.Invoke(targetPath);
	}
}