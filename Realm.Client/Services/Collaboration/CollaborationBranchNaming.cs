using System;
using System.Text;

namespace Realm.Client.Services.Collaboration;

public static class CollaborationBranchNaming
{
	public const string RemoteBranchPrefix = "main-";
	public const string LocalParticipantPrefix = "refs/collaboration/participants/";
	public const string LocalSessionPrefix = "refs/collaboration/sessions/";

	public static bool TryValidateSessionId(string? candidate, out string sessionId, out string errorMessage)
	{
		sessionId = (candidate ?? string.Empty).Trim();
		errorMessage = string.Empty;

		if (sessionId.Length == 0)
		{
			errorMessage = "A collaboration session id is required.";
			return false;
		}

		if (sessionId.Length > 64)
		{
			errorMessage = "A collaboration session id can have at most 64 characters.";
			return false;
		}

		for (int index = 0; index < sessionId.Length; index++)
		{
			char character = sessionId[index];
			bool allowed = (character >= 'a' && character <= 'z') ||
			               (character >= 'A' && character <= 'Z') ||
			               (character >= '0' && character <= '9') ||
			               character == '-' ||
			               character == '_';
			if (!allowed || (index == 0 && character == '-'))
			{
				errorMessage = "A collaboration session id can use only letters, digits, '-' and '_' and cannot start with '-'.";
				return false;
			}
		}

		return true;
	}

	public static string GenerateSessionId()
	{
		string timestamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
		string suffix = Guid.NewGuid().ToString("N").Substring(0, 6);
		return $"{timestamp}-{suffix}";
	}

	public static string SanitizeIdentity(string? identity)
	{
		var builder = new StringBuilder();
		string raw = (identity ?? string.Empty).Trim().ToLowerInvariant();
		for (int index = 0; index < raw.Length && builder.Length < 48; index++)
		{
			char character = raw[index];
			bool allowed = (character >= 'a' && character <= 'z') ||
			               (character >= '0' && character <= '9') ||
			               character == '-' ||
			               character == '_';
			builder.Append(allowed ? character : '-');
		}

		string sanitized = builder.ToString().Trim('-');
		return sanitized.Length == 0 ? "editor" : sanitized;
	}

	public static bool TryValidateLocalIdentity(string? candidate)
	{
		string value = (candidate ?? string.Empty).Trim();
		if (value.Length == 0 || value.Length > 48) return false;
		return string.Equals(value, SanitizeIdentity(value), StringComparison.Ordinal);
	}

	public static string SessionBranch(string sessionId) => RemoteBranchPrefix + sessionId;

	public static string ParticipantBranch(string sessionId, string identity) => SessionBranch(sessionId) + "-" + SanitizeIdentity(identity);

	public static string LocalParticipantBranch(string identity) => LocalParticipantPrefix + SanitizeIdentity(identity);

	public static string LocalSessionBranch(string sessionId) => LocalSessionPrefix + sessionId;

	public static string RemoteTrackingReference(string remoteBranch) => "refs/remotes/origin/" + remoteBranch;

	public static string RemoteBranchReference(string remoteBranch) => "refs/heads/" + remoteBranch;

	public static bool TryDescribeParticipantBranch(string sessionId, string remoteBranch, out string identity)
	{
		identity = string.Empty;
		string sessionBranch = SessionBranch(sessionId);
		if (!remoteBranch.StartsWith(sessionBranch + "-", StringComparison.Ordinal)) return false;
		identity = remoteBranch.Substring(sessionBranch.Length + 1);
		return identity.Length > 0;
	}
}
