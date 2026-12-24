using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Client.Services.Steam;
using Realm.Shared;

namespace Realm.Client.Services;

public static class LobbyMapCompatibilityService
{
	public static async Task<string> EvaluateAsync(string mapName, ulong advertisedWorkshopId, string advertisedHash, string advertisedGeneration)
	{
		if (string.IsNullOrWhiteSpace(mapName)) return string.Empty;

		if (int.TryParse(advertisedGeneration, out int lobbyGeneration) && lobbyGeneration > RealmVersion.EngineGeneration)
		{
			return TranslationServer.Translate("This map needs a newer version of Realm. Update the game and try again.");
		}

		if (advertisedWorkshopId != 0) return await EvaluateAdvertisedItemAsync(mapName, advertisedWorkshopId, advertisedHash);

		string? installedDirectory = GameHost.ResolveMapDirectory(mapName);
		if (string.IsNullOrEmpty(installedDirectory))
		{
			GameLog.LogToConsole($"[LobbyMapCompatibility] '{mapName}' is not on this machine and the lobby states no Workshop item, so the host will send its copy.");
			return string.Empty;
		}

		MapSessionCopyService.MapSessionIdentity identity = MapSessionCopyService.ReadIdentity(installedDirectory);
		if (identity.EngineGeneration > RealmVersion.EngineGeneration)
		{
			return TranslationServer.Translate("This map needs a newer version of Realm. Update the game and try again.");
		}

		string localHash = MapSessionCopyService.ReadStatedPackageHash(installedDirectory);
		if (advertisedHash.Length > 0 && localHash.Length > 0 && !string.Equals(advertisedHash, localHash, StringComparison.OrdinalIgnoreCase))
		{
			GameLog.LogToConsole($"[LobbyMapCompatibility] this machine holds a different package of '{mapName}' than the lobby runs, and the lobby states no Workshop item, so the host's copy will replace it.");
			return string.Empty;
		}

		return PrepareForPlay(installedDirectory);
	}

	private static async Task<string> EvaluateAdvertisedItemAsync(string mapName, ulong advertisedWorkshopId, string advertisedHash)
	{
		string? itemDirectory = await EnsureAdvertisedItemAsync(advertisedWorkshopId, advertisedHash);
		if (itemDirectory == null)
		{
			GameLog.LogToConsole($"[LobbyMapCompatibility] Workshop item {advertisedWorkshopId} no longer carries the package lobby '{mapName}' plays, so this screen takes the host's copy instead.");
			return string.Empty;
		}

		return PrepareForPlay(itemDirectory);
	}

	public static bool AdvertisedItemCarriesLobby(ulong advertisedWorkshopId, string advertisedHash)
	{
		if (advertisedWorkshopId == 0) return false;
		return InstalledItemFolder(advertisedWorkshopId, advertisedHash) != null;
	}

	public static bool HasLocalMapCopy(string mapName, string mapVersion, ulong advertisedWorkshopId, string advertisedHash)
	{
		if (string.IsNullOrWhiteSpace(mapName)) return true;

		if (advertisedWorkshopId != 0)
		{
			string? itemDirectory = SteamWorkshopService.GetInstalledFolder(advertisedWorkshopId);
			if (string.IsNullOrEmpty(itemDirectory) || !Directory.Exists(itemDirectory)) return false;

			if (advertisedHash.Length == 0) return true;
			string itemHash = MapSessionCopyService.ReadStatedPackageHash(itemDirectory);
			return itemHash.Length > 0 && string.Equals(itemHash, advertisedHash, StringComparison.OrdinalIgnoreCase);
		}

		string? installedDirectory = GameHost.ResolveMapDirectory(mapName, mapVersion);
		if (string.IsNullOrEmpty(installedDirectory) || !Directory.Exists(installedDirectory)) return false;

		if (advertisedHash.Length == 0) return true;
		string localHash = MapSessionCopyService.ReadStatedPackageHash(installedDirectory);
		return localHash.Length > 0 && string.Equals(localHash, advertisedHash, StringComparison.OrdinalIgnoreCase);
	}

	private static async Task<string?> EnsureAdvertisedItemAsync(ulong advertisedWorkshopId, string advertisedHash)
	{
		string? installedDirectory = InstalledItemFolder(advertisedWorkshopId, advertisedHash);
		if (installedDirectory != null) return installedDirectory;

		if (!await SteamWorkshopService.InstallAsync(advertisedWorkshopId, null, CancellationToken.None))
		{
			GameLog.LogToConsole($"[LobbyMapCompatibility] Workshop item {advertisedWorkshopId} could not be installed, so this screen takes the host's copy instead.");
			return null;
		}

		return InstalledItemFolder(advertisedWorkshopId, advertisedHash);
	}

	private static string? InstalledItemFolder(ulong advertisedWorkshopId, string advertisedHash)
	{
		string? itemDirectory = SteamWorkshopService.GetInstalledFolder(advertisedWorkshopId);
		if (string.IsNullOrEmpty(itemDirectory) || !Directory.Exists(itemDirectory)) return null;

		if (advertisedHash.Length == 0) return itemDirectory;

		string itemHash = MapSessionCopyService.ReadStatedPackageHash(itemDirectory);
		if (itemHash.Length == 0 || !string.Equals(itemHash, advertisedHash, StringComparison.OrdinalIgnoreCase)) return null;

		return itemDirectory;
	}

	private static string PrepareForPlay(string installedDirectory)
	{
		string verificationFailure = MapPackageVerifier.VerifyDirectory(installedDirectory);
		if (verificationFailure.Length > 0) return verificationFailure;

		string? sessionDirectory = GameContext.MapSessionCopy.TryPrepare(installedDirectory);
		if (string.IsNullOrEmpty(sessionDirectory)) return GameContext.MapSessionCopy.LastRefusal;

		if (GameContext.Lobby != null) GameContext.Lobby.ActiveMapSessionDirectory = sessionDirectory;
		return string.Empty;
	}
}
