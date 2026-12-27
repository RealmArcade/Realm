using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Steamworks;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.Services.Steam;
using Realm.Client.UI;
using Realm.Client.Utils;
using Realm.Shared;
using Realm.Shared.Distribution;
using Realm.Shared.Maps;
using Realm.Shared.Metadata;
using Realm.Shared.Network;
using Realm.Shared.Services;
using Environment = System.Environment;
using FileAccess = System.IO.FileAccess;

namespace Realm.Client.Network;
public partial class LobbyManager
{
	public async Task<bool> HostSinglePlayerGame(string mapPathName, string mapDisplayName, string? mapVersion = null, bool debugMapScript = false, string scriptPathOverride = "")
	{
		IsSinglePlayer = true;
		IsHost = true;
		ActiveMapName = mapPathName;
		ActiveMapVersion = !string.IsNullOrWhiteSpace(mapVersion) ? mapVersion : "1.0.0";
		ActiveMapSessionDirectory = string.Empty;
		PlayerList.Clear();
		LastLobbyWarning = null;

		string? mapDirectory = GameHost.ResolveMapDirectory(mapPathName, ActiveMapVersion);

		MapMetadata metadata;
		try
		{
			metadata = MapFileService.LoadMetadata(mapDirectory ?? string.Empty);
		}
		catch (JsonException exception)
		{
			LastHostError = string.Format(Tr("The map cannot be loaded by this build: {0}"), exception.Message);
			GD.PushError($"[LobbyManager] {LastHostError}");
			IsGameStarted = false;
			return false;
		}

		MaxPlayers = metadata.MapProperties?.GetPlayablePlayerSlots() ?? MapInfoMetadata.DefaultPlayablePlayerSlots;
		int requestedAiCount = Math.Max(0, metadata.MapProperties?.TestAiPlayerCount ?? 1);
		int aiCount = Math.Min(requestedAiCount, Math.Max(0, MaxPlayers - 1));
		if (aiCount < requestedAiCount)
		{
			LastLobbyWarning = string.Format(Tr("Only {0} of {1} requested AI players fit into the {2} playable slots of this map."), aiCount, requestedAiCount, MaxPlayers);
			GD.PushWarning($"[LobbyManager] {LastLobbyWarning}");
		}

		int? testSeed = metadata.MapProperties?.TestRandomSeed;

		GameContext.RandomService.SetSeed(testSeed);
		MatchSeed = GameContext.RandomService.Seed;

		MapTestSeatingPlan seating = MapTestSeating.Plan(metadata.MapProperties, MaxPlayers);
		int humanSlot = seating.HumanSlot;
		var aiSlots = new List<int>(seating.ComputerSlots);

		var hostPlayer = new PlayerInfo
		{
			PeerId = 1,
			Slot = humanSlot,
			SteamId = GameContext.Steam.SteamId,
			Name = PlayerDisplayName,
			Faction = "HUMAN",
			Team = $"Team {humanSlot}",
			Color = PlayerColorConfig.GetColor(humanSlot),
			IsHost = true,
			Latency = "0 ms",
			Jitter = "0 ms",
			PacketLoss = "0%",
			BinaryVersion = RealmVersion.GameBinaryVersion,
		};
		PlayerList.Add(hostPlayer);

		for (int i = 0; i < aiSlots.Count; i++)
		{
			int slot = aiSlots[i];
			var botPlayer = new PlayerInfo
			{
				PeerId = -(slot + 100),
				Slot = slot,
				Name = $"Bot {slot}",
				Faction = "AI",
				Team = $"Team {slot}",
				Color = PlayerColorConfig.GetColor(slot),
				IsHost = false,
				IsComputer = true,
				Latency = "0 ms",
				Jitter = "0 ms",
				PacketLoss = "0%",
				BinaryVersion = RealmVersion.GameBinaryVersion
			};
			PlayerList.Add(botPlayer);
		}

		if (!await TryStartAuthority(mapDirectory, mapPathName, wasmDebug: debugMapScript, scriptPathOverride: scriptPathOverride)) return false;

		IsGameStarted = true;
		CallDeferred(nameof(EnterMatchScene), mapPathName, MatchSeed);
		return true;
	}

	private async Task<bool> TryStartAuthority(string? mapDirectory, string mapPathName, int authorityPort = 0, bool openToOthers = false, bool wasmDebug = false, string scriptPathOverride = "")
	{
		LastAuthorityLogPath = string.Empty;
		LastAuthorityConsoleLogPath = string.Empty;

		if (string.IsNullOrEmpty(mapDirectory))
		{
			LastHostError = $"The map folder for '{mapPathName}' could not be found.";
			GD.PushError($"[LobbyManager] {LastHostError}");
			IsGameStarted = false;
			return false;
		}

		var channel = GetNodeOrNull<ClientNetworkChannel>("/root/RealmNetwork");
		if (channel == null)
		{
			LastHostError = "This build has no channel to an authority.";
			GD.PushError($"[LobbyManager] {LastHostError}");
			IsGameStarted = false;
			return false;
		}

		GameContext.ServerSession?.Dispose();

		var session = new ClientServerSession(channel);
		var start = new ServerMatchStart(
			ProjectSettings.GlobalizePath(mapDirectory),
			mapPathName,
			MatchSeed,
			Path.Combine(OS.GetUserDataDir(), "logs"),
			OS.GetUserDataDir(),
			LocalizationManager.GetCurrentLanguageCode(),
			AllowsCheats,
			openToOthers,
			wasmDebug,
			BuildMatchRoster(),
			ShroudMode: ShroudMode > MatchShroudMode.FromMap ? ShroudMode : EffectiveShroudMode,
			Settings: BuildLobbySettingSet(),
			MapScriptPath: scriptPathOverride);

		MatchStartResult started = await session.TryStartAsync(start, authorityPort);
		LastAuthorityLogPath = started.LogPath;
		LastAuthorityConsoleLogPath = started.ConsoleLogPath;
		if (!started.Started)
		{
			LastHostError = started.Failure;
			GD.PushError($"[LobbyManager] {started.Failure}");
			IsGameStarted = false;
			session.Dispose();
			return false;
		}

		GameContext.AttachServerSession(session);

		_matchColorRevision = 0;
		session.LobbyStateReceived += OnLobbyState;
		return true;
	}

	public async Task<bool> HostLobbyAsync(string mapPathName, string mapDisplayName, string? explicitVersion = null)
	{
		return await PrepareHostedLobbyAsync(mapPathName, mapDisplayName, explicitVersion) && await PublishPreparedLobbyAsync();
	}

	public async Task<bool> PrepareHostedLobbyAsync(string mapPathName, string mapDisplayName, string? explicitVersion = null)
	{
		IsSinglePlayer = false;
		InitializeHostState(mapPathName, explicitVersion);
		LobbyPort = 0;
		HostedMapDisplayName = mapDisplayName;
		HostedMapVersion = string.IsNullOrWhiteSpace(explicitVersion) ? "1.0.0" : explicitVersion;

		string? installedMapDirectory = GameHost.ResolveMapDirectory(mapPathName, ActiveMapVersion);
		if (string.IsNullOrEmpty(installedMapDirectory))
		{
			LastHostError = $"The map folder for '{mapPathName}' could not be found.";
			return false;
		}

		string verificationFailure = MapPackageVerifier.VerifyDirectory(installedMapDirectory);
		if (verificationFailure.Length > 0)
		{
			LastHostError = verificationFailure;
			GameLog.LogError($"[LobbyManager] '{mapPathName}' cannot be hosted: {LastHostError}");
			return false;
		}

		string? mapDirectory = GameContext.MapSessionCopy.TryResolvePlayableDirectory(installedMapDirectory);
		if (string.IsNullOrEmpty(mapDirectory))
		{
			LastHostError = GameContext.MapSessionCopy.LastRefusal;
			GameLog.LogError($"[LobbyManager] '{mapPathName}' cannot be played: {LastHostError}");
			return false;
		}

		ActiveMapSessionDirectory = mapDirectory;

		var channel = GetNodeOrNull<ClientNetworkChannel>("/root/RealmNetwork");
		if (channel == null)
		{
			LastHostError = "This build has no channel to an authority.";
			return false;
		}

		GameContext.ServerSession?.Dispose();
		GameContext.DetachServerSession();

		var session = new ClientServerSession(channel);
		session.ConfigureLobbyIdentity(PlayerDisplayName, GameContext.Steam.SteamId);
		AttachLobbySession(session);

		GameContext.AttachServerSession(session);

		if (!GameContext.Steam.IsAvailable)
		{
			LastHostError = GameContext.Steam.UnavailableExplanation;
			GameLog.LogError($"[LobbyManager] {LastHostError}");
			TeardownHostedLobby(session);
			return false;
		}

		SteamLobbyId = await SteamLobbyDirectory.CreateAsync(HostedVisibility, MaxPlayers, !string.IsNullOrEmpty(JoinCode));
		if (SteamLobbyId == 0)
		{
			LastHostError = TranslationServer.Translate("Steam could not create this lobby. Try again in a moment.");
			GameLog.LogError($"[LobbyManager] {LastHostError}");
			TeardownHostedLobby(session);
			return false;
		}

		session.SteamLobbyId = SteamLobbyId;
		ActiveLobbyId = SteamLobbyId.ToString();
		AttachSteamLobbyEvents();

		var start = new ServerLobbyStart(
			ProjectSettings.GlobalizePath(mapDirectory),
			mapPathName,
			MaxPlayers,
			Path.Combine(OS.GetUserDataDir(), "logs"),
			OS.GetUserDataDir(),
			LocalizationManager.GetCurrentLanguageCode(),
			JoinCode: JoinCode);

		ReportHostLobbyStage(HostLobbyStage.LoadingMap);

		MatchStartResult lobbyStarted = _preferredLobbyPort is int preferredPort
			? await session.TryStartLobbyAsync(start, preferredPort)
			: await session.TryStartLobbyAsync(start);
		if (!lobbyStarted.Started && _preferredLobbyPort is int refusedPort)
		{
			GameLog.LogToConsole($"[LobbyManager] UDP port {refusedPort} could not be taken for this lobby ({lobbyStarted.Failure}), so the socket takes the port the system chooses.");
			lobbyStarted = await session.TryStartLobbyAsync(start);
			if (lobbyStarted.Started) _preferredLobbyPort = null;
		}
		LastAuthorityLogPath = lobbyStarted.LogPath;
		LastAuthorityConsoleLogPath = lobbyStarted.ConsoleLogPath;
		if (!lobbyStarted.Started)
		{
			LastHostError = lobbyStarted.Failure;
			GD.PushError($"[LobbyManager] {lobbyStarted.Failure}");
			TeardownHostedLobby(session);
			return false;
		}

		ReportHostLobbyStage(HostLobbyStage.AdmittingHost);
		string? admissionFailure = await WaitForLobbyAdmissionAsync(session);
		if (admissionFailure != null)
		{
			LastHostError = admissionFailure;
			GD.PushError($"[LobbyManager] {admissionFailure}");
			TeardownHostedLobby(session);
			return false;
		}

		if (!session.IsAdmin)
		{
			LastHostError = "The lobby's authority did not grant this client the capability that administers it.";
			GD.PushError($"[LobbyManager] {LastHostError}");
			TeardownHostedLobby(session);
			return false;
		}

		IsHost = true;

		LobbyPort = session.Port;

		PlayerListUpdated?.Invoke();
		return true;
	}

	private void RefreshHostedLobbyAdvertisement()
	{
		if (!IsHost || SteamLobbyId == 0) return;
		if (string.Equals(_publishedAdvertisementMap, ActiveMapName, StringComparison.Ordinal) && _publishedAdvertisementSeats == MaxPlayers) return;

		PublishHostedLobbyMetadata(!string.IsNullOrEmpty(JoinCode));
	}

	private void PublishHostedLobbyMetadata(bool requiresCode)
	{
		_publishedAdvertisementMap = ActiveMapName;
		_publishedAdvertisementSeats = MaxPlayers;
		ulong steamLobbyId = SteamLobbyId;
		if (steamLobbyId == 0) return;

		SteamLobbyDirectory.SetData(steamLobbyId, SteamLobbyDirectory.MapKey, ActiveMapName);
		SteamLobbyDirectory.SetData(steamLobbyId, SteamLobbyDirectory.MapVersionKey, HostedMapVersion);
		SteamLobbyDirectory.SetData(steamLobbyId, SteamLobbyDirectory.MapWorkshopIdKey, DeliverableMapWorkshopId().ToString(CultureInfo.InvariantCulture));
		SteamLobbyDirectory.SetData(steamLobbyId, SteamLobbyDirectory.MapHashKey, AdvertisedMapHash());
		SteamLobbyDirectory.SetData(steamLobbyId, SteamLobbyDirectory.EngineGenerationKey, RealmVersion.EngineGeneration.ToString(CultureInfo.InvariantCulture));
		SteamLobbyDirectory.SetData(steamLobbyId, SteamLobbyDirectory.GameBuildKey, RealmVersion.GameBuildNumber);
		SteamLobbyDirectory.SetData(steamLobbyId, SteamLobbyDirectory.ModeKey, "Melee RTS");
		SteamLobbyDirectory.SetData(steamLobbyId, SteamLobbyDirectory.TagsKey, string.Join(", ", AdvertisedMapTags()));
		SteamLobbyDirectory.SetData(steamLobbyId, SteamLobbyDirectory.SeatsKey, MaxPlayers.ToString(CultureInfo.InvariantCulture));
		SteamLobbyDirectory.SetData(steamLobbyId, SteamLobbyDirectory.RequiresCodeKey, requiresCode ? "1" : "0");
	}

	private string AdvertisedMapHash()
	{
		string? mapDirectory = GameHost.ResolveMapDirectory(ActiveMapName, ActiveMapVersion);
		return string.IsNullOrEmpty(mapDirectory) ? string.Empty : MapSessionCopyService.ReadStatedPackageHash(mapDirectory);
	}

	private List<string> AdvertisedMapTags()
	{
		string? mapDirectory = GameHost.ResolveMapDirectory(ActiveMapName, ActiveMapVersion);
		if (string.IsNullOrEmpty(mapDirectory)) return new List<string>();

		var tags = new List<string>();
		try
		{
			MapMetadata metadata = MapFileService.LoadMetadata(mapDirectory);
			if (metadata.MapProperties?.Tags != null) tags.AddRange(metadata.MapProperties.Tags);
			MapManifest manifest = MapFileService.LoadManifest(mapDirectory);
			if (manifest.Tags != null) tags.AddRange(manifest.Tags);
		}
		catch
		{
		}

		return MapTagCatalog.SortTags(tags);
	}

	private ulong DeliverableMapWorkshopId()
	{
		if (_publishedMapWorkshopId == 0) return 0;

		string? playedDirectory = GameHost.ResolveMapDirectory(ActiveMapName, ActiveMapVersion);
		string? itemFolder = SteamWorkshopService.GetInstalledFolder(_publishedMapWorkshopId);
		if (string.IsNullOrEmpty(playedDirectory) || string.IsNullOrEmpty(itemFolder) || !Directory.Exists(itemFolder))
		{
			GameLog.LogToConsole($"[LobbyManager] Workshop item {_publishedMapWorkshopId} for '{ActiveMapName}' is not installed on this machine, so joiners are given this lobby's copy instead of being told to subscribe.");
			return 0;
		}

		string playedPackage = MapSessionCopyService.ReadStatedPackageHash(playedDirectory);
		string itemPackage = MapSessionCopyService.ReadStatedPackageHash(itemFolder);
		if (playedPackage.Length == 0 || !string.Equals(playedPackage, itemPackage, StringComparison.OrdinalIgnoreCase))
		{
			GameLog.LogToConsole($"[LobbyManager] Workshop item {_publishedMapWorkshopId} does not carry the package this lobby plays, so joiners are given this lobby's copy instead of being told to subscribe.");
			return 0;
		}

		return _publishedMapWorkshopId;
	}

	private async Task ResolveHostedMapWorkshopIdAsync()
	{
		if (!SteamWorkshopService.IsAvailable) return;

		try
		{
			ulong workshopId = await LookupMapWorkshopIdAsync(ActiveMapName);
			if (workshopId == 0) return;

			_publishedMapWorkshopId = workshopId;
			ActiveMapWorkshopId = workshopId;
		}
		catch (Exception exception)
		{
			GameLog.LogToConsole($"[LobbyManager] the Workshop item for '{ActiveMapName}' could not be resolved: {exception.Message}");
		}
	}

	public async Task<ulong> ResolveActiveMapWorkshopIdAsync()
	{
		if (ActiveMapWorkshopId != 0) return ActiveMapWorkshopId;

		try
		{
			ulong workshopId = await LookupMapWorkshopIdAsync(ActiveMapName);
			if (workshopId != 0) ActiveMapWorkshopId = workshopId;
			return workshopId;
		}
		catch (Exception exception)
		{
			GameLog.LogToConsole($"[LobbyManager] the Workshop item for '{ActiveMapName}' could not be resolved: {exception.Message}");
			return 0;
		}
	}

	private static async Task<ulong> LookupMapWorkshopIdAsync(string mapName)
	{
		if (!SteamWorkshopService.IsAvailable || string.IsNullOrWhiteSpace(mapName)) return 0;

		WorkshopMapEntry? item = await SteamWorkshopService.FindOwnedByMapNameAsync(mapName, GameContext.Steam.SteamId, CancellationToken.None)
			?? await MapProvisioningService.FindLatestPublishedAsync(mapName);
		if (item == null || !item.Value.IsVisible) return 0;

		return item.Value.PublishedFileId;
	}

	public async Task<bool> PublishPreparedLobbyAsync()
	{
		ClientServerSession? prepared = _lobbySession;
		if (prepared == null || !prepared.IsRunning || !IsHost)
		{
			LastHostError = "There is no lobby waiting to be published.";
			GameLog.LogError($"[LobbyManager] {LastHostError}");
			return false;
		}

		if (!SteamLobbyDirectory.IsAvailable)
		{
			LastHostError = GameContext.Steam.UnavailableExplanation;
			GameLog.LogError($"[LobbyManager] {LastHostError}");
			TeardownHostedLobby(prepared);
			return false;
		}

		string mapDisplayName = string.IsNullOrEmpty(HostedMapDisplayName) ? ActiveMapName : HostedMapDisplayName;

		bool requiresCode = !string.IsNullOrEmpty(JoinCode);
		ulong steamLobbyId = SteamLobbyId;

		if (steamLobbyId == 0)
		{
			LastHostError = TranslationServer.Translate("This lobby has no Steam lobby behind it.");
			GameLog.LogError($"[LobbyManager] {LastHostError}");
			TeardownHostedLobby(prepared);
			return false;
		}

		IsUnlisted = HostedVisibility != ELobbyType.k_ELobbyTypePublic;
		SteamLobbyDirectory.SetVisibility(steamLobbyId, HostedVisibility);

		SteamLobbyDirectory.SetData(steamLobbyId, SteamLobbyDirectory.HostSteamIdKey, GameContext.Steam.SteamId.ToString(CultureInfo.InvariantCulture));
		await ResolveHostedMapWorkshopIdAsync();
		PublishHostedLobbyMetadata(requiresCode);

		LobbyPort = prepared.Port;

		NotifyHostLine(HostedVisibility == ELobbyType.k_ELobbyTypePublic
			? TranslationServer.Translate("This lobby is listed in Steam now; your friends can also join from their Steam friends list.")
			: TranslationServer.Translate("This lobby is open. Invite your Steam friends; they join from their friends list."));

		if (requiresCode) NotifyHostLine(TranslationServer.Translate("Players standing in this lobby need the join code before they can take a seat."));

		PlayerListUpdated?.Invoke();
		return true;
	}

	public Task<bool> SetLobbyUnlistedAsync(bool unlisted)
	{
		if (!IsHost || IsSinglePlayer) return Task.FromResult(false);

		HostedVisibility = unlisted ? ELobbyType.k_ELobbyTypePrivate : ELobbyType.k_ELobbyTypePublic;
		if (SteamLobbyId != 0) SteamLobbyDirectory.SetVisibility(SteamLobbyId, HostedVisibility);

		IsUnlisted = unlisted;
		NotifyHostLine(unlisted
			? TranslationServer.Translate("This lobby is private now, so it is not offered in the lobby browser. Players you invite can still join.")
			: TranslationServer.Translate("This lobby is offered in the lobby browser again."));
		PlayerListUpdated?.Invoke();
		return Task.FromResult(IsUnlisted == unlisted);
	}

	public async Task<bool> HostSinglePlayerLobbyAsync(string mapPathName, string? explicitVersion = null)
	{
		IsSinglePlayer = true;
		InitializeHostState(mapPathName, explicitVersion);
		LobbyPort = 0;

		SteamLobbyId = 0;
		ActiveLobbyId = string.Empty;

		string? installedMapDirectory = GameHost.ResolveMapDirectory(mapPathName, ActiveMapVersion);
		if (string.IsNullOrEmpty(installedMapDirectory))
		{
			LastHostError = $"The map folder for '{mapPathName}' could not be found.";
			GD.PushError($"[LobbyManager] {LastHostError}");
			return false;
		}

		string verificationFailure = MapPackageVerifier.VerifyDirectory(installedMapDirectory);
		if (verificationFailure.Length > 0)
		{
			LastHostError = verificationFailure;
			GD.PushError($"[LobbyManager] '{mapPathName}' cannot be hosted: {LastHostError}");
			return false;
		}

		string? mapDirectory = GameContext.MapSessionCopy.TryResolvePlayableDirectory(installedMapDirectory);
		if (string.IsNullOrEmpty(mapDirectory))
		{
			LastHostError = GameContext.MapSessionCopy.LastRefusal;
			GD.PushError($"[LobbyManager] {LastHostError}");
			return false;
		}

		ActiveMapSessionDirectory = mapDirectory;

		var channel = GetNodeOrNull<ClientNetworkChannel>("/root/RealmNetwork");
		if (channel == null)
		{
			LastHostError = "This build has no channel to an authority.";
			GD.PushError($"[LobbyManager] {LastHostError}");
			return false;
		}

		GameContext.ServerSession?.Dispose();
		GameContext.DetachServerSession();

		var session = new ClientServerSession(channel);
		session.ConfigureLobbyIdentity(PlayerDisplayName, GameContext.Steam.SteamId);
		AttachLobbySession(session);

		GameContext.AttachServerSession(session);

		var start = new ServerLobbyStart(
			ProjectSettings.GlobalizePath(mapDirectory),
			mapPathName,
			MaxPlayers,
			Path.Combine(OS.GetUserDataDir(), "logs"),
			OS.GetUserDataDir(),
			LocalizationManager.GetCurrentLanguageCode(),
			Cheats: true,
			LoopbackOnly: true);

		ReportHostLobbyStage(HostLobbyStage.LoadingMap);
		MatchStartResult lobbyStarted = await session.TryStartLobbyAsync(start);
		LastAuthorityLogPath = lobbyStarted.LogPath;
		LastAuthorityConsoleLogPath = lobbyStarted.ConsoleLogPath;
		if (!lobbyStarted.Started)
		{
			LastHostError = lobbyStarted.Failure;
			GD.PushError($"[LobbyManager] {lobbyStarted.Failure}");
			TeardownHostedLobby(session);
			return false;
		}

		ReportHostLobbyStage(HostLobbyStage.AdmittingHost);

		string? admissionFailure = await WaitForLobbyAdmissionAsync(session, Tr("The match did not start in time."));
		if (admissionFailure != null)
		{
			LastHostError = admissionFailure;
			GD.PushError($"[LobbyManager] {admissionFailure}");
			TeardownHostedLobby(session);
			return false;
		}

		if (!session.IsAdmin)
		{
			LastHostError = "The lobby's authority did not grant this client the capability that administers it.";
			GD.PushError($"[LobbyManager] {LastHostError}");
			TeardownHostedLobby(session);
			return false;
		}

		IsHost = true;
		LobbyPort = session.Port;
		await ResolveHostedMapWorkshopIdAsync();

		PlayerListUpdated?.Invoke();
		return true;
	}

	private void ReportHostLobbyStage(HostLobbyStage stage) => HostLobbyStageChanged?.Invoke(stage);

	private LobbySettingSet BuildLobbySettingSet()
	{
		var settings = new LobbySettingSet();
		for (int index = 0; index < MatchSettings.Count; index++)
		{
			settings.Set(MatchSettings[index].SettingId, MatchSettings[index].Value);
		}

		return settings;
	}

	private void InitializeHostState(string mapPathName, string? explicitVersion)
	{
		IsUnlisted = false;
		IsHost = true;
		MaxPlayers = ResolvePlayablePlayerSlots(mapPathName, explicitVersion);
		LastLobbyWarning = null;
		HostStability = HostStabilityTracker.GetOverallStability();
		IsGameStarted = false;
		SpectatorDelay = false;
		TeamsTogether = false;
		PlaytestVoteRequested = false;
		LastHostError = null;
		_downloadingMapName = null;
		PlayerList.Clear();
		ActiveMapName = mapPathName;
		ActiveMapVersion = !string.IsNullOrWhiteSpace(explicitVersion) ? explicitVersion : "1.0.0";
		ActiveMapSessionDirectory = string.Empty;
		_publishedMapWorkshopId = 0;
		ActiveMapWorkshopId = 0;
	}

	private static int ResolvePlayablePlayerSlots(string mapPathName, string? version)
	{
		try
		{
			string? manifestPath = MapAssetManager.FindManifestPath(mapPathName, version);
			string? mapDirectory = string.IsNullOrEmpty(manifestPath) ? null : Path.GetDirectoryName(manifestPath);
			if (string.IsNullOrEmpty(mapDirectory)) return MapInfoMetadata.DefaultPlayablePlayerSlots;

			var metadata = MapFileService.LoadMetadata(mapDirectory);
			return metadata.MapProperties?.GetPlayablePlayerSlots() ?? MapInfoMetadata.DefaultPlayablePlayerSlots;
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[LobbyManager] Failed to resolve playable player slots for '{mapPathName}': {ex.Message}");
			return MapInfoMetadata.DefaultPlayablePlayerSlots;
		}
	}

}
