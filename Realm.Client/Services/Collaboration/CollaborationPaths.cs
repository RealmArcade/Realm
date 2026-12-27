using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Realm.Client.Services.Collaboration;

public static class CollaborationPaths
{
	public const string RootDirectoryName = "collaboration";
	public const string LastGoodScriptsDirectoryName = "last_good_scripts";
	public const string AuthorName = "Realm Map Collaborator";
	public const string AuthorEmail = "collaboration@realm.local";

	public static string LocalApplicationDataDirectory()
	{
		string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		if (string.IsNullOrEmpty(localAppData))
		{
			localAppData = Path.GetTempPath();
		}

		return Path.Combine(localAppData, "Realm");
	}

	public static string CollaborationRootDirectory()
	{
		return Path.Combine(LocalApplicationDataDirectory(), RootDirectoryName);
	}

	public static string MapKey(string mapDirectory)
	{
		string normalized = Path.GetFullPath(mapDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
		if (OperatingSystem.IsWindows()) normalized = normalized.ToLowerInvariant();

		byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
		return Convert.ToHexStringLower(hash).Substring(0, 20);
	}

	public static string RepositoryRoot(string mapDirectory)
	{
		return Path.Combine(CollaborationRootDirectory(), MapKey(mapDirectory));
	}

	public static string IdentityFilePath()
	{
		return Path.Combine(CollaborationRootDirectory(), "local-identity.txt");
	}

	public static string LastGoodScriptPath(string mapDirectory, bool isDebug)
	{
		string fileName = isDebug ? "MapScript.debug.wasm" : "MapScript.wasm";
		return Path.Combine(LocalApplicationDataDirectory(), LastGoodScriptsDirectoryName, MapKey(mapDirectory), fileName);
	}

	public static bool IsSafeRelativePath(string relativePath)
	{
		if (string.IsNullOrWhiteSpace(relativePath)) return false;

		string normalized = relativePath.Replace('\\', '/');
		if (normalized.StartsWith('/') || normalized.Contains(':')) return false;

		string[] segments = normalized.Split('/');
		for (int index = 0; index < segments.Length; index++)
		{
			string segment = segments[index];
			if (segment.Length == 0 || segment == "." || segment == "..") return false;
		}

		return true;
	}
}
