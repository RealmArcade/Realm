using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;

namespace Realm.Client.Services.Collaboration;

public readonly record struct CollaborationIdentity(string Id, string DisplayName);

public class CollaborationIdentityProvider
{
	public CollaborationIdentity Resolve()
	{
		ulong steamId = GameContext.Steam.SteamId;
		if (steamId != 0)
		{
			string steamIdentity = steamId.ToString(CultureInfo.InvariantCulture);
			string displayName = GameContext.Steam.UserName;
			return new CollaborationIdentity(
				CollaborationBranchNaming.SanitizeIdentity(steamIdentity),
				string.IsNullOrWhiteSpace(displayName) ? steamIdentity : displayName);
		}

		string identityPath = CollaborationPaths.IdentityFilePath();
		string? directory = Path.GetDirectoryName(identityPath);
		if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

		if (File.Exists(identityPath))
		{
			string existing = File.ReadAllText(identityPath).Trim();
			if (CollaborationBranchNaming.TryValidateLocalIdentity(existing))
			{
				return new CollaborationIdentity(existing, existing);
			}
		}

		string generated = "local-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));
		File.WriteAllText(identityPath, generated);
		return new CollaborationIdentity(generated, generated);
	}
}
