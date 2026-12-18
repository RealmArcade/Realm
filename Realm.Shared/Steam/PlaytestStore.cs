using System;
using System.Security.Cryptography;
using System.Text;

namespace Realm.Shared.Steam;

public static class PlaytestStore
{
	public const string RootDirectoryName = "playtest";

	private const int KeyHashLength = 8;

	private const int MaximumReadableKeyLength = 48;

	public static string GetRootDirectory()
	{
		string localDataDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		if (string.IsNullOrEmpty(localDataDirectory)) localDataDirectory = AppContext.BaseDirectory;

		return System.IO.Path.Combine(localDataDirectory, "Realm", RootDirectoryName);
	}

	public static string BuildMapKey(string? mapName, ulong authorSteamId, string? mapVersion)
	{
		string exactName = ExactName(mapName);
		string version = NormalizeVersion(mapVersion);
		string readable = Sanitize(exactName);
		string identity = exactName + "\n" + version + "\n" + authorSteamId.ToString(System.Globalization.CultureInfo.InvariantCulture);
		string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..KeyHashLength];
		return readable + "-" + authorSteamId.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-" + hash;
	}

	public static string BuildNameKey(string? mapName, string? mapVersion)
	{
		string exactName = ExactName(mapName);
		string version = NormalizeVersion(mapVersion);
		string readable = Sanitize(exactName);
		string identity = exactName + "\n" + version;
		string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..KeyHashLength];
		return readable + "-" + hash;
	}

	public static string NormalizeVersion(string? mapVersion) => string.IsNullOrWhiteSpace(mapVersion) ? "1.0.0" : mapVersion.Trim();

	private static string ExactName(string? mapName) => string.IsNullOrWhiteSpace(mapName) ? "Untitled Map" : mapName.Trim();

	private static string Sanitize(string name)
	{
		var builder = new StringBuilder(name.Length);
		foreach (char character in name)
		{
			builder.Append(char.IsLetterOrDigit(character) || character is '-' or '_' ? character : '_');
		}

		string cleaned = builder.ToString().Trim('_');
		if (cleaned.Length == 0) cleaned = "map";
		return cleaned.Length <= MaximumReadableKeyLength ? cleaned : cleaned[..MaximumReadableKeyLength];
	}
}

public static class PlaytestGreenlightRules
{
	public const int TesterThreshold = 5;
}
