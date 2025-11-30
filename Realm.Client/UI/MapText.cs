using System;
using System.Text;
using Godot;

namespace Realm.Client.UI;

public static class MapText
{
	private static readonly char[] s_roleTagRejected = { '[', ']', '=', '/', ' ' };

	public static string Translate(string? text)
	{
		if (string.IsNullOrEmpty(text)) return string.Empty;

		TryLookup(text, out string translated);
		return MapStringTable.Resolve(translated);
	}

	public static string TranslateTemplate(string? template)
	{
		if (string.IsNullOrEmpty(template)) return string.Empty;

		if (TryLookup(template, out string translated)) return MapStringTable.Resolve(translated);

		return MapStringTable.Resolve(TranslateRolePrefix(template));
	}

	public static string TranslateName(string? name)
	{
		if (string.IsNullOrEmpty(name)) return string.Empty;

		int open = name.IndexOf('[');
		if (open < 0)
		{
			TryLookup(name, out string whole);
			return MapStringTable.Resolve(whole);
		}

		var builder = new StringBuilder(name.Length);
		int index = 0;

		while (index < name.Length)
		{
			int nextTag = name.IndexOf('[', index);
			if (nextTag < 0)
			{
				AppendTranslatedRun(builder, name, index, name.Length);
				break;
			}

			if (nextTag > index) AppendTranslatedRun(builder, name, index, nextTag);

			int close = name.IndexOf(']', nextTag + 1);
			if (close < 0)
			{
				AppendTranslatedRun(builder, name, nextTag, name.Length);
				break;
			}

			builder.Append(name, nextTag, close - nextTag + 1);
			index = close + 1;
		}

		return MapStringTable.Resolve(builder.ToString());
	}

	private static void AppendTranslatedRun(StringBuilder builder, string text, int start, int end)
	{
		string run = text[start..end];
		if (string.IsNullOrWhiteSpace(run))
		{
			builder.Append(run);
			return;
		}

		TryLookup(run, out string translated);
		builder.Append(translated);
	}

	private static string TranslateRolePrefix(string template)
	{
		if (template[0] != '[') return template;

		int close = template.IndexOf(']', 1);
		if (close < 2 || close + 1 >= template.Length || template[close + 1] != ' ') return template;

		string role = template[1..close];
		if (role.IndexOfAny(s_roleTagRejected) >= 0) return template;

		string body = template[(close + 2)..];

		TryLookup(role, out string translatedRole);
		TryLookup(body, out string translatedBody);

		if (string.Equals(translatedRole, role, StringComparison.Ordinal) &&
			string.Equals(translatedBody, body, StringComparison.Ordinal))
		{
			return template;
		}

		return $"[{translatedRole}] {translatedBody}";
	}

	private static bool TryLookup(string text, out string translated)
	{
		translated = TranslationServer.Translate(text);
		if (string.IsNullOrEmpty(translated))
		{
			translated = text;
			return false;
		}

		return !string.Equals(translated, text, StringComparison.Ordinal);
	}
}
