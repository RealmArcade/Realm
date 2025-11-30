using System.IO;
using Realm.Shared.Metadata;

namespace Realm.Shared.Distribution;

public static class MapPackageHash
{
	public const int DisplayLength = 4;

	public static string Short(string? hash)
	{
		string normalized = ContentAddressableStorage.NormalizeBlake3Hash(hash ?? string.Empty);
		if (normalized.Length == 0) return string.Empty;
		return normalized.Length <= DisplayLength ? normalized : normalized.Substring(0, DisplayLength);
	}

	public static string ReadManifestHash(string mapDirectory)
	{
		string manifestPath = Path.Combine(mapDirectory, "manifest.json");
		if (!File.Exists(manifestPath)) return string.Empty;

		byte[] bytes;
		try
		{
			bytes = File.ReadAllBytes(manifestPath);
		}
		catch (IOException)
		{
			return string.Empty;
		}

		if (bytes.Length == 0) return string.Empty;
		return RealmMetadataHelper.ComputeBlake3(bytes, ".json");
	}
}
