using System;

namespace Realm.Shared.Metadata;

public static class DiscordInvite
{
	public const int MaximumLength = 200;

	private const string ShortHost = "discord.gg";
	private const string LongHost = "discord.com";
	private const string LegacyLongHost = "discordapp.com";

	public static bool TryNormalize(string? candidate, out string normalized)
	{
		normalized = string.Empty;
		if (string.IsNullOrWhiteSpace(candidate)) return false;

		string trimmed = candidate.Trim();
		if (trimmed.Length > MaximumLength) return false;

		string withScheme = trimmed.StartsWith("http", StringComparison.OrdinalIgnoreCase)
			? trimmed
			: $"https://{trimmed}";

		if (!Uri.TryCreate(withScheme, UriKind.Absolute, out Uri? uri)) return false;
		if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
		if (uri.UserInfo.Length > 0) return false;

		string host = uri.Host.ToLowerInvariant();
		string path = uri.AbsolutePath.TrimEnd('/');

		if (string.Equals(host, ShortHost, StringComparison.Ordinal))
		{
			if (!IsInviteCode(path.TrimStart('/'))) return false;
			normalized = $"https://{ShortHost}{path}";
			return true;
		}

		if (string.Equals(host, LongHost, StringComparison.Ordinal) || string.Equals(host, LegacyLongHost, StringComparison.Ordinal))
		{
			string invitePath = path.StartsWith("/invite/", StringComparison.OrdinalIgnoreCase) ? path["/invite/".Length..] : string.Empty;
			if (!IsInviteCode(invitePath)) return false;

			normalized = $"https://{host}/invite/{invitePath}";
			return true;
		}

		return false;
	}

	public static bool IsValid(string? stored) => TryNormalize(stored, out _);

	private static bool IsInviteCode(string code)
	{
		if (code.Length == 0 || code.Length > 64) return false;

		foreach (char character in code)
		{
			if (char.IsAsciiLetterOrDigit(character) || character == '-' || character == '_') continue;
			return false;
		}

		return true;
	}
}
