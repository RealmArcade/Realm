using System;
using System.Text;

namespace Realm.Shared.Steam;

public static class SteamScriptNames
{
	private const string Prefix = "realm_";

	private const int MaximumIdentifierCharacters = 96;

	public static string ForMap(string? mapSlug, string? identifier)
	{
		string mapPart = Sanitize(mapSlug, MaximumIdentifierCharacters);
		string identifierPart = Sanitize(identifier, MaximumIdentifierCharacters);
		if (identifierPart.Length == 0) return string.Empty;

		return mapPart.Length == 0 ? Prefix + identifierPart : Prefix + mapPart + "_" + identifierPart;
	}

	public static string CloudFolder(string? mapSlug)
	{
		string mapPart = Sanitize(mapSlug, MaximumIdentifierCharacters);
		return mapPart.Length == 0 ? "maps/unstated/" : "maps/" + mapPart + "/";
	}

	private static string Sanitize(string? value, int maximumCharacters)
	{
		if (string.IsNullOrWhiteSpace(value)) return string.Empty;

		var builder = new StringBuilder(Math.Min(value.Length, maximumCharacters));
		for (int index = 0; index < value.Length && builder.Length < maximumCharacters; index++)
		{
			char character = char.ToLowerInvariant(value[index]);
			bool kept = character is >= 'a' and <= 'z' or >= '0' and <= '9';
			if (kept)
			{
				builder.Append(character);
				continue;
			}

			if (builder.Length > 0 && builder[^1] != '_') builder.Append('_');
		}

		return builder.ToString().Trim('_');
	}
}
