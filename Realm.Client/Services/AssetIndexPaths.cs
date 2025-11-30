using System.IO;

namespace Realm.Client.Services;

public static class AssetIndexPaths
{
	public static string Normalize(string path)
	{
		return Path.GetFullPath(path).Replace('\\', '/').TrimEnd('/');
	}

	public static bool IsForbidden(string path)
	{
		if (string.IsNullOrWhiteSpace(path)) return true;
		string norm = path.Replace('\\', '/').ToLowerInvariant();
		return norm.Contains("maptemplate");
	}
}
