using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Realm.Shared.Distribution;

public class MapReference
{
	public string MapName { get; set; } = string.Empty;
	public string Version { get; set; } = "1.0.0";

	public string ManifestBlake3 { get; set; } = string.Empty;

	public ulong SourceAuthorSteamId { get; set; }

	public ulong SourceWorkshopId { get; set; }

	public string FolderPath { get; set; } = string.Empty;
}

public class MapReferences
{
	public const string FileName = "references.json";

	public const int CurrentFormatVersion = 1;

	private static readonly JsonSerializerOptions JsonOptions = new()
	{
		AllowTrailingCommas = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		WriteIndented = true,
		PropertyNameCaseInsensitive = true,
		Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
	};

	public int FormatVersion { get; set; } = CurrentFormatVersion;

	public List<MapReference> References { get; set; } = new();

	[JsonIgnore(Condition = JsonIgnoreCondition.Never)]
	public Dictionary<string, string?> ConflictPriorities { get; set; } = new(StringComparer.OrdinalIgnoreCase);

	[JsonIgnore]
	public bool IsEmpty => References == null || References.Count == 0;

	public static MapReferences? Load(string mapFolder)
	{
		if (string.IsNullOrWhiteSpace(mapFolder))
		{
			return null;
		}

		string path = Path.Combine(mapFolder, FileName);
		if (!File.Exists(path))
		{
			return null;
		}

		return LoadFromJson(File.ReadAllText(path));
	}

	public static MapReferences? LoadFromJson(string json)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			return null;
		}

		try
		{
			MapReferences? references = JsonSerializer.Deserialize<MapReferences>(json, JsonOptions);
			if (references == null)
			{
				return null;
			}

			references.References ??= new List<MapReference>();
			references.ConflictPriorities ??= new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
			return references;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	public string ToJson()
	{
		return JsonSerializer.Serialize(this, JsonOptions);
	}

	public string ToDistributionJson()
	{
		var portable = new MapReferences
		{
			FormatVersion = FormatVersion,
			ConflictPriorities = new Dictionary<string, string?>(ConflictPriorities ?? new(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase)
		};

		foreach (MapReference reference in References ?? new List<MapReference>())
		{
			portable.References.Add(new MapReference
			{
				MapName = reference.MapName,
				Version = reference.Version,
				ManifestBlake3 = reference.ManifestBlake3,
				SourceAuthorSteamId = reference.SourceAuthorSteamId,
				SourceWorkshopId = reference.SourceWorkshopId,
				FolderPath = string.Empty
			});
		}

		return portable.ToJson();
	}

	public void Save(string mapFolder)
	{
		if (string.IsNullOrWhiteSpace(mapFolder))
		{
			return;
		}

		Directory.CreateDirectory(mapFolder);
		string path = Path.Combine(mapFolder, FileName);
		byte[] bytes = Encoding.UTF8.GetBytes(ToJson());
		if (File.Exists(path))
		{
			File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
			if (File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
			{
				return;
			}
		}

		File.WriteAllBytes(path, bytes);
	}

	public (bool IsValid, string ErrorMessage) Validate()
	{
		if (FormatVersion != CurrentFormatVersion)
		{
			return (false, $"The references file uses format version {FormatVersion}; this build reads version {CurrentFormatVersion}.");
		}

		if (References == null || References.Count == 0)
		{
			return (false, "The references file names no map.");
		}

		var identities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (MapReference reference in References)
		{
			if (reference == null)
			{
				return (false, "The references file holds an empty entry.");
			}

			if (string.IsNullOrWhiteSpace(reference.MapName))
			{
				return (false, "A reference has no map name.");
			}

			if (!IsSafePathSegment(reference.MapName))
			{
				return (false, $"The referenced map name '{reference.MapName}' cannot be used as a folder name.");
			}

			if (string.IsNullOrWhiteSpace(reference.Version) || !IsSafePathSegment(reference.Version))
			{
				return (false, $"The referenced map '{reference.MapName}' has no usable version.");
			}

			if (string.IsNullOrWhiteSpace(reference.ManifestBlake3))
			{
				return (false, $"The referenced map '{reference.MapName}' has no pinned manifest hash.");
			}

			if (!string.IsNullOrWhiteSpace(reference.FolderPath) && !IsSafeFolderPath(reference.FolderPath))
			{
				return (false, $"The referenced map '{reference.MapName}' declares an unusable helper folder '{reference.FolderPath}'.");
			}

			string identity = $"{reference.MapName}\n{reference.Version}\n{ContentAddressableStorage.NormalizeBlake3Hash(reference.ManifestBlake3)}";
			if (!identities.Add(identity))
			{
				return (false, $"The referenced map '{reference.MapName}' v{reference.Version} is listed more than once.");
			}
		}

		foreach (KeyValuePair<string, string?> priority in ConflictPriorities)
		{
			if (string.IsNullOrWhiteSpace(priority.Key))
			{
				return (false, "The references file states a conflict priority for an empty path.");
			}

			if (string.IsNullOrWhiteSpace(priority.Value))
			{
				continue;
			}

			bool namedMapExists = false;
			foreach (MapReference reference in References)
			{
				if (string.Equals(reference.MapName, priority.Value, StringComparison.OrdinalIgnoreCase))
				{
					namedMapExists = true;
					break;
				}
			}

			if (!namedMapExists)
			{
				return (false, $"The conflict priority for '{priority.Key}' names '{priority.Value}', which is not a referenced map.");
			}
		}

		return (true, string.Empty);
	}

	public bool TryGetConflictPriority(string relativePath, out string? mapName)
	{
		mapName = null;
		if (ConflictPriorities == null || ConflictPriorities.Count == 0)
		{
			return false;
		}

		string normalized = NormalizeRelativePath(relativePath);
		foreach (KeyValuePair<string, string?> priority in ConflictPriorities)
		{
			if (!string.Equals(NormalizeRelativePath(priority.Key), normalized, StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}

			mapName = string.IsNullOrWhiteSpace(priority.Value) ? null : priority.Value.Trim();
			return true;
		}

		return false;
	}

	public void SetConflictPriority(string relativePath, string? mapName)
	{
		ConflictPriorities ??= new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
		string normalized = NormalizeRelativePath(relativePath);

		List<string> existingKeys = ConflictPriorities.Keys
			.Where(existingKey => string.Equals(NormalizeRelativePath(existingKey), normalized, StringComparison.OrdinalIgnoreCase))
			.ToList();

		foreach (string existingKey in existingKeys)
		{
			ConflictPriorities.Remove(existingKey);
		}

		if (!string.IsNullOrWhiteSpace(mapName))
		{
			ConflictPriorities[normalized] = mapName.Trim();
		}
	}

	public MapReference FindReference(string mapName)
	{
		foreach (MapReference reference in References)
		{
			if (string.Equals(reference.MapName, mapName, StringComparison.OrdinalIgnoreCase))
			{
				return reference;
			}
		}

		return null;
	}

	public static string NormalizeRelativePath(string path)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			return string.Empty;
		}

		string normalized = path.Replace('\\', '/').Trim();
		if (normalized.StartsWith("res://", StringComparison.OrdinalIgnoreCase))
		{
			normalized = normalized.Substring(6);
		}

		normalized = normalized.TrimStart('/');
		var segments = new List<string>();
		foreach (string segment in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
		{
			if (segment == ".")
			{
				continue;
			}

			if (segment == "..")
			{
				continue;
			}

			segments.Add(segment);
		}

		return string.Join('/', segments);
	}

	public static bool IsSafePathSegment(string value)
	{
		return !string.IsNullOrWhiteSpace(value) &&
		       value != "." &&
		       value != ".." &&
		       value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
		       !value.Contains('/') &&
		       !value.Contains('\\');
	}

	public static bool IsSafeFolderPath(string path)
	{
		return !string.IsNullOrWhiteSpace(path) && path.IndexOfAny(Path.GetInvalidPathChars()) < 0;
	}
}
