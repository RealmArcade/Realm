using System;
using System.Collections.Generic;
using System.Text;

namespace Realm.Shared.Metadata;

public static class MapStringTable
{
	private const string ScopePrefix = "strings.";

	private static readonly Dictionary<string, string> Empty = new(StringComparer.OrdinalIgnoreCase);

	private static IReadOnlyDictionary<string, string> s_strings = Empty;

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
