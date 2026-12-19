using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Realm.Shared.Distribution;
using Realm.Shared.Metadata;
using Realm.Shared.Terrain;

namespace Realm.Shared.Services;

public static class MapFileService
{
	public const string ScriptOutputDirectoryName = "script";

	public const string ManifestSignatureFileName = "manifest.json.sig";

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
		MapManifest manifest = DeserializeManifestWithRepair(json, targetPath, out string? repairedJson);
		if (repairedJson != null)
		{
			try
			{
				WriteAllTextAtomically(targetPath, repairedJson);
				DeleteManifestSignature(targetPath);
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
			}
		}

		return manifest;
	}

	public static MapManifest LoadManifestFromJson(string json)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			return new MapManifest();
		}

		return DeserializeManifestWithRepair(json, "manifest.json", out _);
	}

	private static MapManifest DeserializeManifestWithRepair(string json, string targetPath, out string? repairedJson)
	{
		repairedJson = null;
		try
		{
			return JsonSerializer.Deserialize<MapManifest>(json, ManifestJsonOptions) ?? new MapManifest();
		}
		catch (JsonException originalException)
		{
			JsonObject? document;
			try
			{
				document = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions
				{
					AllowTrailingCommas = true,
					CommentHandling = JsonCommentHandling.Skip
				}) as JsonObject;
			}
			catch (JsonException)
			{
				throw CreateExplainedJsonException(targetPath, originalException);
			}

			if (document == null)
			{
				throw CreateExplainedJsonException(targetPath, originalException);
			}

			const int maximumRepairAttempts = 512;
			for (int attempt = 0; attempt < maximumRepairAttempts; attempt++)
			{
				try
				{
					MapManifest manifest = JsonSerializer.Deserialize<MapManifest>(document.ToJsonString(), ManifestJsonOptions) ?? new MapManifest();
					if (attempt > 0)
					{
						repairedJson = manifest.ToJson();
					}

					return manifest;
				}
				catch (JsonException exception)
				{
					if (!TryRemoveJsonProperty(document, exception.Path))
					{
						throw CreateExplainedJsonException(targetPath, exception);
					}
				}
			}

			throw CreateExplainedJsonException(targetPath, originalException);
		}
	}

	private static bool TryRemoveJsonProperty(JsonObject root, string? path)
	{
		if (string.IsNullOrEmpty(path) || path[0] != '$') return false;

		var segments = new List<JsonPathSegment>();
		int index = 1;
		while (index < path.Length)
		{
			char current = path[index];
			if (current == '.')
			{
				index++;
				int start = index;
				while (index < path.Length && path[index] != '.' && path[index] != '[') index++;
				if (index == start) return false;
				segments.Add(JsonPathSegment.ForProperty(path.Substring(start, index - start)));
				continue;
			}

			if (current == '[')
			{
				index++;
				if (index >= path.Length) return false;

				if (path[index] == '\'' || path[index] == '"')
				{
					char quote = path[index++];
					var propertyName = new StringBuilder();
					bool closed = false;
					while (index < path.Length)
					{
						char character = path[index++];
						if (character == '\\' && index < path.Length)
						{
							propertyName.Append(path[index++]);
							continue;
						}

						if (character == quote)
						{
							closed = true;
							break;
						}

						propertyName.Append(character);
					}

					if (!closed || index >= path.Length || path[index] != ']') return false;
					index++;
					segments.Add(JsonPathSegment.ForProperty(propertyName.ToString()));
					continue;
				}

				int numberStart = index;
				while (index < path.Length && char.IsDigit(path[index])) index++;
				if (index == numberStart || index >= path.Length || path[index] != ']') return false;
				if (!int.TryParse(path.AsSpan(numberStart, index - numberStart), out int arrayIndex)) return false;
				index++;
				segments.Add(JsonPathSegment.ForIndex(arrayIndex));
				continue;
			}

			return false;
		}

		if (segments.Count == 0) return false;

		JsonNode? node = root;
		for (int segmentIndex = 0; segmentIndex < segments.Count - 1; segmentIndex++)
		{
			JsonPathSegment segment = segments[segmentIndex];
			if (segment.IsIndex)
			{
				if (node is not JsonArray array || segment.Index >= array.Count) return false;
				node = array[segment.Index];
			}
			else
			{
				if (node is not JsonObject jsonObject || !jsonObject.TryGetPropertyValue(segment.Property!, out node)) return false;
			}

			if (node == null) return false;
		}

		JsonPathSegment lastSegment = segments[^1];
		if (lastSegment.IsIndex)
		{
			if (node is not JsonArray array || lastSegment.Index >= array.Count) return false;
			array.RemoveAt(lastSegment.Index);
			return true;
		}

		return node is JsonObject targetObject && targetObject.Remove(lastSegment.Property!);
	}

	private readonly struct JsonPathSegment
	{
		private JsonPathSegment(string? property, int index)
		{
			Property = property;
			Index = index;
		}

		public string? Property { get; }

		public int Index { get; }

		public bool IsIndex => Property == null;

		public static JsonPathSegment ForProperty(string property) => new(property, -1);

		public static JsonPathSegment ForIndex(int index) => new(null, index);
	}

	private static JsonException CreateExplainedJsonException(string targetPath, JsonException exception)
	{
		return new JsonException(ExplainFailure(targetPath, exception), exception.Path, exception.LineNumber, exception.BytePositionInLine, exception);
	}

	public static string GetManifestSignaturePath(string pathOrDirectory)
	{
		string manifestPath = ResolvePath(pathOrDirectory, "manifest.json");
		string? directory = Path.GetDirectoryName(manifestPath);
		return string.IsNullOrEmpty(directory) ? ManifestSignatureFileName : Path.Combine(directory, ManifestSignatureFileName);
	}

	public static string? ReadManifestSignature(string pathOrDirectory)
	{
		try
		{
			string signaturePath = GetManifestSignaturePath(pathOrDirectory);
			if (!File.Exists(signaturePath)) return null;
			string signature = File.ReadAllText(signaturePath).Trim();
			return signature.Length > 0 ? signature : null;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	public static void WriteManifestSignature(string pathOrDirectory, string signatureBase64)
	{
		if (string.IsNullOrWhiteSpace(signatureBase64)) return;

		string signaturePath = GetManifestSignaturePath(pathOrDirectory);
		string? directory = Path.GetDirectoryName(signaturePath);
		if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
		{
			Directory.CreateDirectory(directory);
		}

		WriteAllTextAtomically(signaturePath, signatureBase64.Trim());
	}

	public static void DeleteManifestSignature(string pathOrDirectory)
	{
		try
		{
			string signaturePath = GetManifestSignaturePath(pathOrDirectory);
			if (File.Exists(signaturePath)) File.Delete(signaturePath);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
		}
	}

	public static void SaveManifest(string pathOrDirectory, MapManifest manifest)
	{
		if (manifest == null) return;
		manifest.AuthorKey = null;
		string targetPath = ResolvePath(pathOrDirectory, "manifest.json");
		string? dir = Path.GetDirectoryName(targetPath);
		if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
		{
			Directory.CreateDirectory(dir);
		}

		string json = SaveManifestToJson(manifest);
		WriteAllTextAtomically(targetPath, json);
		DeleteManifestSignature(targetPath);
	}

	public static string SaveSignedManifest(string pathOrDirectory, MapManifest manifest, NSec.Cryptography.Key authorshipKey, string publicKeyBase64)
	{
		if (manifest == null) return string.Empty;

		manifest.AuthorKey = publicKeyBase64;
		string json = manifest.ToJson();
		string signature = AuthorSignatureHelper.SignManifestJson(authorshipKey, json);
		string targetPath = ResolvePath(pathOrDirectory, "manifest.json");
		string? dir = Path.GetDirectoryName(targetPath);
		if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
		{
			Directory.CreateDirectory(dir);
		}

		WriteAllTextAtomically(targetPath, json);
		WriteManifestSignature(targetPath, signature);
		return signature;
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
		return DeserializeOrExplain<MapMetadata>(StripRetiredMetadataProperties(json), MetadataJsonOptions, targetPath) ?? new MapMetadata();
	}

	public static MapMetadata LoadMetadataFromJson(string json)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			return new MapMetadata();
		}

		return JsonSerializer.Deserialize<MapMetadata>(StripRetiredMetadataProperties(json), MetadataJsonOptions) ?? new MapMetadata();
	}

	private static readonly string[] RetiredMapInfoProperties = { "PlayerSlots", "Teams" };

	private static string StripRetiredMetadataProperties(string json)
	{
		if (!json.Contains("PlayerSlots", StringComparison.OrdinalIgnoreCase) && !json.Contains("Teams", StringComparison.OrdinalIgnoreCase)) return json;

		try
		{
			var documentOptions = new JsonDocumentOptions
			{
				AllowTrailingCommas = true,
				CommentHandling = JsonCommentHandling.Skip
			};

			if (JsonNode.Parse(json.TrimStart('\uFEFF'), null, documentOptions) is not JsonObject root || root["MapProperties"] is not JsonObject mapProperties) return json;

			var keysToRemove = new List<string>();
			foreach (var pair in mapProperties)
			{
				foreach (string propertyName in RetiredMapInfoProperties)
				{
					if (string.Equals(pair.Key, propertyName, StringComparison.OrdinalIgnoreCase)) keysToRemove.Add(pair.Key);
				}
			}

			bool removed = false;
			foreach (string key in keysToRemove) removed |= mapProperties.Remove(key);

			return removed ? root.ToJsonString() : json;
		}
		catch (JsonException)
		{
			return json;
		}
	}

	public static void SaveMetadata(string pathOrDirectory, MapMetadata metadata)
	{
		if (metadata == null) return;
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
			throw CreateExplainedJsonException(targetPath, exception);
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