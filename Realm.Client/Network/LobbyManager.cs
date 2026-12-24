using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Steamworks;
using Realm.Ecs;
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
using Realm.Shared.Simulation;
using Realm.Shared.Services;
using Environment = System.Environment;
using FileAccess = System.IO.FileAccess;

namespace Realm.Client.Network;

[GlobalClass]
public partial class LobbyManager : BaseMapTransferNode
{
	public bool IsSinglePlayer { get; set; } = false;
	public bool AllowsCheats => IsSinglePlayer;
	public string? LastHostError { get; private set; }

	public void ReportHostError(string message)
	{
		LastHostError = message;
		GD.PushError($"[LobbyManager] {message}");
	}

	public string LastAuthorityLogPath { get; private set; } = string.Empty;

	public string LastAuthorityConsoleLogPath { get; private set; } = string.Empty;

	public int LobbyPort { get; private set; }

	public IReadOnlyList<string> LobbyFactions { get; private set; } = Array.Empty<string>();

	public int LobbyTeamCount { get; private set; } = LobbyLimits.DefaultTeamCount;

	public const int DefaultGamePort = 8999;

	private int? _preferredLobbyPort = DefaultGamePort;

	public int MaxPlayers { get; private set; } = MapInfoMetadata.DefaultPlayablePlayerSlots;

	public int SlotCount { get; private set; } = LobbyLimits.MaximumSeats;

	public int OpenSlotCount { get; private set; } = LobbyLimits.MaximumSeats;

	public bool IsSlotOpen(int slot) => slot > 0 && slot < _openSlots.Length && _openSlots[slot];

	public bool IsSlotFree(int slot) => IsSlotOpen(slot) && !PlayerList.Exists(player => player.Slot == slot);

	public int FreeSlotCount
	{
		get
		{
			int count = 0;
			for (int slot = 1; slot < _openSlots.Length; slot++)
			{
				if (IsSlotFree(slot)) count++;
			}

			return count;
		}
	}

	private readonly bool[] _openSlots = new bool[Realm.Ecs.EcsSharedMemory.MAX_PLAYERS];

	public int PlayingPlayerCount
	{
		get
		{
			int count = 0;
			for (int index = 0; index < PlayerList.Count; index++)
			{
				if (PlayerList[index].TeamIndex >= 1) count++;
			}

			return count;
		}
	}

	public string? LastLobbyWarning { get; private set; }

	public bool IsSignedIn => GameContext.Steam.IsAvailable;

	public ulong SteamId => GameContext.Steam.SteamId;

	public string AuthenticatedUsername => GameContext.Steam.UserName;

	public string PlayerDisplayName
	{
		get
		{
			string personaName = GameContext.Steam.UserName;
			return string.IsNullOrEmpty(personaName) ? TranslationServer.Translate("Player") : personaName;
		}
	}

	public bool IsHost { get; set; }

	public bool IsUnlisted { get; private set; }

	public string? ActiveLobbyId { get; private set; }

	public ulong SteamLobbyId { get; private set; }

	public string JoinCode { get; set; } = string.Empty;

	public bool JoinCodeRequired { get; private set; }

	public bool JoinCodeSeatHeld { get; private set; }

	public event Action<bool>? JoinCodeRequirementChanged;

	public event Action<string>? JoinCodeRefused;

	public ELobbyType HostedVisibility { get; set; } = ELobbyType.k_ELobbyTypePublic;

	private string _publishedAdvertisementMap = string.Empty;

	private int _publishedAdvertisementSeats = -1;

	private ulong _publishedMapWorkshopId;

	public string ActiveMapSessionDirectory { get; set; } = string.Empty;

	public bool HoldsActiveMapPackage
	{
		get
		{
			if (string.IsNullOrEmpty(ActiveMapName)) return false;

			string sessionDirectory = ActiveMapSessionDirectory;
			if (sessionDirectory.Length > 0 && Directory.Exists(sessionDirectory)) return true;

			return MapAssetManager.IsMapDownloaded(ActiveMapName);
		}
	}
	public bool IsGameStarted { get; set; }
	public DateTime? GameSessionStartTime { get; private set; }
	public int MatchSeed { get; private set; }
	public string ActiveMapName { get; set; } = null!;
	public string ActiveMapVersion { get; set; } = "1.0.0";
	public ulong ActiveMapWorkshopId { get; private set; }
	public bool SpectatorDelay { get; set; } = false;

	public bool TeamsTogether { get; set; } = false;

	public bool PlaytestVoteRequested { get; private set; }

	public MatchShroudMode ShroudMode { get; private set; } = MatchShroudMode.FromMap;

	public string HostedMapDisplayName { get; private set; } = string.Empty;

	public string HostedMapVersion { get; private set; } = string.Empty;

	public MatchShroudMode EffectiveShroudMode =>
		ShroudMode != MatchShroudMode.FromMap
			? ShroudMode
			: MapPropertiesLoader.ReadMapShroudMode(ActiveMapName);

	public List<LobbyMatchSetting> MatchSettings { get; } = new();

	public event Action? MatchSettingsChanged;
	public string? LobbyJoinError { get; set; }
	public string HostStability { get; set; } = "Excellent";
	public event Action<string>? HostStabilityUpdated;

	public List<PlayerInfo> PlayerList { get; } = new();

	public uint[] ColorOverlays { get; private set; } = new uint[LobbyLimits.MaximumSeats + 1];

	public uint[] MinimapPlayerColors { get; private set; } = new uint[LobbyLimits.MaximumSeats + 1];

	public uint[] MinimapTeamColors { get; private set; } = new uint[LobbyLimits.MaximumSeats + 1];

	public int[] ProxyOwners { get; private set; } = new int[LobbyLimits.MaximumSeats + 1];

	public static uint ColorAt(uint[]? colors, int playerIndex)
	{
		if (colors == null || playerIndex < 0 || playerIndex >= colors.Length) return 0u;
		return colors[playerIndex];
	}

	public int LocalPeerId => _lobbySession?.LocalPeerId ?? -1;

	public bool HoldsLobby => _lobbySession != null;

	public bool IsCountdownActive => _countdownActive;

	public bool HasLobbyState => _lobbyRevision > 0;

	public int CountdownRemainingSeconds => _countdownRemaining;

	private readonly LobbyMatchPreparation _preparation = new();

	private bool _worldPrepared;

	private string? _worldPreparedMapName;

	private bool _matchPresentationOpen;

	private bool _loadReadyReported;

	private ClientServerSession? _lobbySession;
	private bool _isConnectedToHost;

	private void NotifyHostLine(string message)
	{
		if (string.IsNullOrWhiteSpace(message)) return;

		ChatReceived?.Invoke(TranslationServer.Translate("System"), message, false, DateTime.UtcNow.Ticks);
	}
	private long _lobbyRevision;
	private long _matchColorRevision;
	private bool _countdownActive;
	private int _countdownRemaining;
	private string? _countdownMapName;
	private TaskCompletionSource<string?>? _admissionTcs;
	private TaskCompletionSource<MapTransferReply>? _transferReplyTcs;
	private readonly Queue<MapTransferReply> _unreadTransferReplies = new();
	private string? _downloadingMapName;
	private readonly SemaphoreSlim _mapDownloadLock = new(1, 1);

	public event Action? PlayerListUpdated;
	public event Action<string, string, bool, long>? ChatReceived;
	public event Action<int, string>? ServerChatCommandReceived;
	public event Action<string>? ConnectionFailed;
	public event Action<string>? KickReceived;
	public event Action<HostLobbyStage>? HostLobbyStageChanged;
	public event Action<float>? MapDownloadProgressChanged;
	public event Action? MapDownloadCompleted;
	public event Action? MapDownloadFailed;
	public string MapDownloadFailureMessage { get; private set; } = string.Empty;
	public event Action<bool>? SpectatorDelayChanged;
	public event Action<bool>? TeamsTogetherChanged;
	public event Action<bool>? PlaytestVoteRequestChanged;
	public event Action<string, int>? CountdownStarted;
	public event Action<int>? CountdownTick;
	public event Action? CountdownCancelled;
	public event Action? CountdownFinished;
	public event Action<string>? ActiveMapChanged;

	public event Action<string>? StartWarningReceived;

	protected override string TransferLogPrefix => "LobbyManager";

	protected override bool IsMapTransferAllowed() => IsHost;

	protected override void OnDownloadProgressChanged(float progress) => CallDeferred(nameof(EmitDownloadProgress), progress);

	public override void _Ready()
	{
		ProcessPerformanceOptimizer.EnforceOptimalPerformance();
		GameContext.RegisterLobby(this);
		ProcessMode = ProcessModeEnum.Always;

		MapAssetManager.PruneGlobalArchive();
		GameContext.MapStorageService.ImportEmbeddedMaps();
		AppDomain.CurrentDomain.ProcessExit += OnProcessExit;

		WarmUpLocalAuthority();


	}

	private void WarmUpLocalAuthority()
	{
		if (HarnessJoinsExistingAuthority) return;

		if (!ListenServerTarget.TryResolve(out ServerLaunchTarget? target, out string failure) || target == null)
		{
			GD.PushWarning($"[LobbyManager] This screen cannot host a match: {failure}");
			return;
		}

		GameContext.Steam.Start();
		SteamWorkshopService.RequestSubscribedItemDownloads();

		GameContext.LocalAuthority.Configure(target, Path.Combine(OS.GetUserDataDir(), "logs"), OS.GetUserDataDir());
		_ = GameContext.LocalAuthority.EnsureStartedAsync();
	}

	private static bool HarnessJoinsExistingAuthority =>
		string.Equals(System.Environment.GetEnvironmentVariable("REALM_HARNESS_JOIN_ONLY"), "1", StringComparison.Ordinal);


}
