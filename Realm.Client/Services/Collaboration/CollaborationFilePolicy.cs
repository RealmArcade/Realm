using System;
using System.Collections.Generic;
using System.IO;
using Realm.Shared.Distribution;
using Realm.Shared.Maps;

namespace Realm.Client.Services.Collaboration;

public static class CollaborationFilePolicy
{
	public const string MetadataFileName = "metadata.json";
	public const string TerrainFileName = "terrain.json";
	public const string ManifestFileName = "manifest.json";

	private static readonly HashSet<string> ExcludedDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
	{
		".git",
		".vs",
		".godot",
		".vscode",
		".agent",
		"bin",
		"obj",
		"lib",
		".wasi",
		".sidecarcache"
	};

	private static readonly HashSet<string> ExcludedFileSuffixes = new(StringComparer.OrdinalIgnoreCase)
	{
		".rmap",
		".tmp",
		".log",
		".bak",
		".elf",
		".wasm",
		".dll",
		".pdb",
		".pem",
		".rkey",
		".user",
		".suo",
		".pid",
		".template.cs"
	};

	private static readonly HashSet<string> TextFileExtensions = new(StringComparer.OrdinalIgnoreCase)
	{
		".cs",
		".csproj",
		".sln",
		".slnx",
		".json",
		".md",
		".txt",
		".xml",
		".props",
		".targets",
		".config",
		".gdshader",
		".gdshaderinc",
		".wit",
		".py",
		".yml",
		".yaml",
		".toml",
		".gitignore"
	};

	private static readonly HashSet<string> TextFileNames = new(StringComparer.OrdinalIgnoreCase)
	{
		"LICENSE",
		"LICENSE.md",
		"NuGet.config",
		"global.json",
		".gitignore",
		"AGENTS.md"
	};

	public static string NormalizeRelativePath(string relativePath)
	{
		return (relativePath ?? string.Empty).Replace('\\', '/').TrimStart('/');
	}

	public static bool IsSynchronizedPath(string relativePath)
	{
		string normalized = NormalizeRelativePath(relativePath);
		if (!CollaborationPaths.IsSafeRelativePath(normalized)) return false;

		string fileName = Path.GetFileName(normalized);
		if (string.IsNullOrEmpty(fileName)) return false;
		if (fileName.StartsWith("~", StringComparison.OrdinalIgnoreCase)) return false;
		if (fileName.Equals("WasmEntryPoint.cs", StringComparison.OrdinalIgnoreCase)) return false;
		if (MapManifest.IsGeneratedWorkspaceFile(normalized)) return false;
		if (fileName.EndsWith(".realm-save.tmp", StringComparison.OrdinalIgnoreCase)) return false;

		foreach (string suffix in ExcludedFileSuffixes)
		{
			if (fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return false;
		}

		string[] segments = normalized.Split('/');
		for (int index = 0; index < segments.Length - 1; index++)
		{
			if (ExcludedDirectoryNames.Contains(segments[index])) return false;
		}

		return true;
	}

	public static bool IsExcludedDirectoryName(string directoryName)
	{
		return ExcludedDirectoryNames.Contains(directoryName);
	}

	public static CollaborationFileClass Classify(string relativePath)
	{
		string normalized = NormalizeRelativePath(relativePath);
		if (!IsSynchronizedPath(normalized)) return CollaborationFileClass.Ignored;

		string fileName = Path.GetFileName(normalized);
		if (fileName.Equals(MetadataFileName, StringComparison.OrdinalIgnoreCase))
		{
			return CollaborationFileClass.MetadataJson;
		}

		if (IsTerrainSetPath(normalized))
		{
			return CollaborationFileClass.TerrainSet;
		}

		string extension = Path.GetExtension(fileName);
		if (extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
		{
			return CollaborationFileClass.JsonData;
		}

		if (IsTextPath(normalized))
		{
			return CollaborationFileClass.CodeText;
		}

		return CollaborationFileClass.Binary;
	}

	public static bool IsTerrainSetPath(string relativePath)
	{
		string normalized = NormalizeRelativePath(relativePath);
		string fileName = Path.GetFileName(normalized);
		return fileName.Equals(TerrainFileName, StringComparison.OrdinalIgnoreCase) ||
		       MapTerrainFiles.IsTerrainDataFileName(fileName);
	}

	public static bool IsTextPath(string relativePath)
	{
		string normalized = NormalizeRelativePath(relativePath);
		string fileName = Path.GetFileName(normalized);
		if (TextFileNames.Contains(fileName)) return true;
		if (fileName.Equals("Directory.Build.targets", StringComparison.OrdinalIgnoreCase)) return true;
		if (fileName.Equals("Directory.Build.props", StringComparison.OrdinalIgnoreCase)) return true;
		return TextFileExtensions.Contains(Path.GetExtension(fileName));
	}
}
