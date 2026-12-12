using System;
using System.Collections.Generic;
using System.Text;

namespace Realm.Shared.Metadata;

/// <summary>
///     The text a map writes once in its metadata's <c>Strings</c> table, and the lookup behind every <c>{{Token}}</c>
///     in the text that map authors. One sentence reaches a building, the ability its card shows and the entry that
///     builds it; when all three hold the token instead of a copy of the words, the wording cannot drift apart.
/// </summary>
/// <remarks>
///     A token is written <c>{{TOWER_WATCHTOWER}}</c> or <c>{{Strings.TOWER_WATCHTOWER}}</c>, and the key is matched
///     without regard to case. A token the table does not define is left exactly as it was, so the values the tooltip
///     resolver fills in for itself (<c>{{Ability.Damage}}</c>, <c>{{Source.Health}}</c>) still work, and an escaped
///     <c>\{{</c> is left for that same resolver to turn back into literal braces.
/// </remarks>
public static class MapStringTable
{
	private const string ScopePrefix = "strings.";

	private static readonly Dictionary<string, string> Empty = new(StringComparer.OrdinalIgnoreCase);

	private static IReadOnlyDictionary<string, string> s_strings = Empty;

	/// <summary>
	///     Takes the table a metadata document declares, so a later lookup reads that map's text rather than whatever
	///     map was loaded before. Keys are trimmed and matched without regard to case; a null or empty table clears it.
	/// </summary>
	/// <remarks>
	///     This one table answers every lookup in the process, and text is resolved when it is drawn rather than when the
	///     map is read. Only the place that makes a map the active one installs here - a match starting on it, or the
	///     editor opening or saving its workspace - so a map list, a history entry or another map's credits never changes
	///     how the active map's tokens read.
	/// </remarks>
	public static void Install(IReadOnlyDictionary<string, string>? strings)
	{
		if (strings == null || strings.Count == 0)
		{
			s_strings = Empty;
			return;
		}

		var copy = new Dictionary<string, string>(strings.Count, StringComparer.OrdinalIgnoreCase);
		foreach (KeyValuePair<string, string> entry in strings)
		{
			if (string.IsNullOrWhiteSpace(entry.Key)) continue;

			copy[entry.Key.Trim()] = entry.Value ?? string.Empty;
		}

		s_strings = copy;
	}

	/// <summary>Looks one token up, accepting it with or without the <c>Strings.</c> scope in front of the key.</summary>
	public static bool TryGet(string? token, out string value)
	{
		value = string.Empty;
		if (string.IsNullOrWhiteSpace(token)) return false;

		string key = token.Trim();
		IReadOnlyDictionary<string, string> table = s_strings;
		if (table.Count == 0) return false;

		if (table.TryGetValue(key, out string? found))
		{
			value = found ?? string.Empty;
			return true;
		}

		if (key.StartsWith(ScopePrefix, StringComparison.OrdinalIgnoreCase))
		{
			key = key[ScopePrefix.Length..].Trim();
			if (key.Length > 0 && table.TryGetValue(key, out found))
			{
				value = found ?? string.Empty;
				return true;
			}
		}

		return false;
	}

	/// <summary>
	///     Replaces every token the installed table defines and returns the text unchanged when none of them is in it,
	///     so this can run on any map-authored string without disturbing the tooltip tokens it does not own.
	/// </summary>
	public static string Resolve(string? text)
	{
		if (string.IsNullOrEmpty(text)) return string.Empty;
		if (text.IndexOf("{{", StringComparison.Ordinal) < 0) return text;

		IReadOnlyDictionary<string, string> table = s_strings;
		if (table.Count == 0) return text;

		var builder = new StringBuilder(text.Length + 32);
		int index = 0;

		while (index < text.Length)
		{
			// An escaped brace pair is literal markup for the tooltip resolver, so it is copied through untouched.
			if (text[index] == '\\' && index + 2 < text.Length && text[index + 1] == '{' && text[index + 2] == '{')
			{
				builder.Append(text, index, 3);
				index += 3;
				continue;
			}

			if (text[index] == '{' && index + 1 < text.Length && text[index + 1] == '{')
			{
				int end = text.IndexOf("}}", index + 2, StringComparison.Ordinal);
				if (end > index + 2 && TryGet(text[(index + 2)..end], out string value))
				{
					builder.Append(value);
					index = end + 2;
					continue;
				}
			}

			builder.Append(text[index]);
			index++;
		}

		return builder.ToString();
	}
}
