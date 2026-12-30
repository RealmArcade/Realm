using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using Realm.Shared.Distribution;

namespace Realm.Client.Services;

public class AlternateAiAssetGenerationsDocument
{
	[JsonPropertyName("reference_to_alternates")]
	public Dictionary<string, List<string>> ReferenceToAlternates { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class AlternateAssetBlake3Cluster
{
	private readonly Dictionary<string, string[]> _groups;

	private AlternateAssetBlake3Cluster(Dictionary<string, string[]> groups)
	{
		_groups = groups;
	}

	public int Count => _groups.Count;

	public bool Contains(string? blake3)
	{
		string normalized = NormalizeHash(blake3);
		return normalized.Length > 0 && _groups.ContainsKey(normalized);
	}

	public IReadOnlyList<string> FindCorrelated(string? blake3)
	{
		string normalized = NormalizeHash(blake3);
		if (normalized.Length == 0 || !_groups.TryGetValue(normalized, out string[]? group) || group.Length <= 1)
		{
			return Array.Empty<string>();
		}

		var result = new List<string>(group.Length - 1);
		for (int index = 0; index < group.Length; index++)
		{
			string member = group[index];
			if (!string.Equals(member, normalized, StringComparison.Ordinal)) result.Add(member);
		}

		return result;
	}

	public static AlternateAssetBlake3Cluster Build(IReadOnlyDictionary<string, List<string>> mappings)
	{
		if (mappings == null || mappings.Count == 0) return new AlternateAssetBlake3Cluster(new Dictionary<string, string[]>(StringComparer.Ordinal));

		var parent = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (KeyValuePair<string, List<string>> mapping in mappings)
		{
			string reference = NormalizeHash(mapping.Key);
			if (reference.Length == 0) continue;
			EnsureNode(parent, reference);
			if (mapping.Value == null) continue;

			foreach (string alternateValue in mapping.Value)
			{
				string alternate = NormalizeHash(alternateValue);
				if (alternate.Length == 0) continue;
				EnsureNode(parent, alternate);
				Union(parent, reference, alternate);
			}
		}

		var membersByRoot = new Dictionary<string, List<string>>(StringComparer.Ordinal);
		foreach (string node in parent.Keys)
		{
			string root = Find(parent, node);
			if (!membersByRoot.TryGetValue(root, out List<string>? members))
			{
				members = new List<string>();
				membersByRoot[root] = members;
			}

			members.Add(node);
		}

		var groups = new Dictionary<string, string[]>(parent.Count, StringComparer.Ordinal);
		foreach (List<string> members in membersByRoot.Values)
		{
			if (members.Count <= 1) continue;
			string[] sharedGroup = members.ToArray();
			for (int index = 0; index < sharedGroup.Length; index++)
			{
				groups[sharedGroup[index]] = sharedGroup;
			}
		}

		return new AlternateAssetBlake3Cluster(groups);
	}

	private static void EnsureNode(Dictionary<string, string> parent, string node)
	{
		if (!parent.ContainsKey(node)) parent[node] = node;
	}

	private static string Find(Dictionary<string, string> parent, string node)
	{
		string root = node;
		while (!string.Equals(parent[root], root, StringComparison.Ordinal))
		{
			root = parent[root];
		}

		string current = node;
		while (!string.Equals(parent[current], root, StringComparison.Ordinal))
		{
			string next = parent[current];
			parent[current] = root;
			current = next;
		}

		return root;
	}

	private static void Union(Dictionary<string, string> parent, string first, string second)
	{
		string firstRoot = Find(parent, first);
		string secondRoot = Find(parent, second);
		if (string.Equals(firstRoot, secondRoot, StringComparison.Ordinal)) return;
		parent[secondRoot] = firstRoot;
	}

	private static string NormalizeHash(string? value)
	{
		if (string.IsNullOrWhiteSpace(value)) return string.Empty;
		string normalized = ContentAddressableStorage.NormalizeBlake3Hash(value.Trim());
		return normalized.Length == 64 ? normalized : string.Empty;
	}
}

public static class AlternateAiAssetGenerationStore
{
	private static readonly object SyncRoot = new();
	private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };
	private static AlternateAssetBlake3Cluster? _cachedCluster;
	private static long _cachedWriteTicks = long.MinValue;

	public static string SidecarPath
	{
		get
		{
			string userDataDirectory = OS.GetUserDataDir();
			if (string.IsNullOrWhiteSpace(userDataDirectory))
			{
				userDataDirectory = Path.Combine(
					System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData),
					"Godot",
					"app_userdata",
					"Realm");
			}

			return Path.Combine(userDataDirectory, "AlternateAiAssetGenerations.json");
		}
	}

	public static void RecordAlternate(string referenceBlake3, string alternateBlake3)
	{
		string referenceHash = NormalizeHash(referenceBlake3);
		string alternateHash = NormalizeHash(alternateBlake3);
		if (referenceHash.Length == 0 || alternateHash.Length == 0 || string.Equals(referenceHash, alternateHash, StringComparison.Ordinal)) return;

		lock (SyncRoot)
		{
			AlternateAiAssetGenerationsDocument document = LoadDocument();
			if (!document.ReferenceToAlternates.TryGetValue(referenceHash, out List<string>? alternates) || alternates == null)
			{
				alternates = new List<string>();
				document.ReferenceToAlternates[referenceHash] = alternates;
			}

			if (!alternates.Contains(alternateHash, StringComparer.OrdinalIgnoreCase))
			{
				alternates.Add(alternateHash);
			}

			string path = SidecarPath;
			string directory = Path.GetDirectoryName(path) ?? string.Empty;
			if (directory.Length > 0)
			{
				Directory.CreateDirectory(directory);
			}

			string tempPath = path + ".tmp";
			File.WriteAllText(tempPath, JsonSerializer.Serialize(document, SerializerOptions));
			File.Move(tempPath, path, overwrite: true);
			_cachedCluster = null;
			_cachedWriteTicks = long.MinValue;
		}
	}

	public static Dictionary<string, List<string>> LoadMappings()
	{
		lock (SyncRoot)
		{
			return LoadDocument().ReferenceToAlternates;
		}
	}

	public static AlternateAssetBlake3Cluster BuildBlake3Cluster()
	{
		return AlternateAssetBlake3Cluster.Build(LoadMappings());
	}

	public static AlternateAssetBlake3Cluster GetBlake3Cluster()
	{
		lock (SyncRoot)
		{
			string path = SidecarPath;
			long writeTicks = File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : -1;
			if (_cachedCluster != null && _cachedWriteTicks == writeTicks)
			{
				return _cachedCluster;
			}

			_cachedCluster = BuildBlake3Cluster();
			_cachedWriteTicks = writeTicks;
			return _cachedCluster;
		}
	}

	public static void InvalidateClusterCache()
	{
		lock (SyncRoot)
		{
			_cachedCluster = null;
			_cachedWriteTicks = long.MinValue;
		}
	}

	private static AlternateAiAssetGenerationsDocument LoadDocument()
	{
		string path = SidecarPath;
		if (!File.Exists(path)) return new AlternateAiAssetGenerationsDocument();

		try
		{
			string json = File.ReadAllText(path);
			if (string.IsNullOrWhiteSpace(json)) return new AlternateAiAssetGenerationsDocument();
			AlternateAiAssetGenerationsDocument? document = JsonSerializer.Deserialize<AlternateAiAssetGenerationsDocument>(json);
			return NormalizeDocument(document);
		}
		catch
		{
			return new AlternateAiAssetGenerationsDocument();
		}
	}

	private static AlternateAiAssetGenerationsDocument NormalizeDocument(AlternateAiAssetGenerationsDocument? source)
	{
		var document = new AlternateAiAssetGenerationsDocument();
		if (source?.ReferenceToAlternates == null) return document;

		foreach (KeyValuePair<string, List<string>> mapping in source.ReferenceToAlternates)
		{
			string reference = NormalizeHash(mapping.Key);
			if (reference.Length == 0 || mapping.Value == null) continue;
			if (!document.ReferenceToAlternates.TryGetValue(reference, out List<string>? alternates) || alternates == null)
			{
				alternates = new List<string>();
				document.ReferenceToAlternates[reference] = alternates;
			}

			foreach (string alternateValue in mapping.Value)
			{
				string alternate = NormalizeHash(alternateValue);
				if (alternate.Length == 0 || string.Equals(reference, alternate, StringComparison.Ordinal)) continue;
				if (!alternates.Contains(alternate, StringComparer.OrdinalIgnoreCase)) alternates.Add(alternate);
			}
		}

		return document;
	}

	private static string NormalizeHash(string? value)
	{
		if (string.IsNullOrWhiteSpace(value)) return string.Empty;
		string normalized = ContentAddressableStorage.NormalizeBlake3Hash(value.Trim());
		return normalized.Length == 64 ? normalized : string.Empty;
	}
}
