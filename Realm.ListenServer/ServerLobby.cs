using System.Numerics;
using System.Security.Cryptography;
using MemoryPack;
using Realm.Shared.Distribution;
using Realm.Shared.Maps;
using Realm.Shared.Network;
using Realm.Shared.Players;
using Realm.Shared.Services;
using Realm.Shared.Simulation;
using Realm.Ecs;

namespace Realm.ListenServer;

public partial class ServerLobby : ILobbySeatTable
	{
	private readonly Action<int, NetworkFrameKind, byte[], FrameDelivery> _send;

	private readonly Action<int> _disconnect;

	private readonly Func<IReadOnlyList<MatchRosterSeat>, IReadOnlyList<(int PeerId, int Slot)>, IReadOnlyDictionary<ulong, int>, int, string?> _startMatch;

	private readonly Action _lobbyAbandoned;

	private readonly Func<int, PeerLinkStatistics?> _readPeerLink;

	private readonly Func<string?> _readStartWarning;

	private readonly ServerLog _log;
	private readonly string _mapFolder;
	private readonly string _mapName;
	private readonly string _mapVersion;

	private readonly bool[] _openSlots = new bool[EcsSharedMemory.MAX_PLAYERS];

	private readonly uint[] _colorOverrides = new uint[EcsSharedMemory.MAX_PLAYERS];

	private readonly uint[] _minimapPlayerColors = new uint[EcsSharedMemory.MAX_PLAYERS];

	private readonly uint[] _minimapTeamColors = new uint[EcsSharedMemory.MAX_PLAYERS];

	private readonly int[] _proxyOwners = new int[EcsSharedMemory.MAX_PLAYERS];

	private readonly SortedDictionary<int, LobbyMatchSetting> _matchSettings = new();
	private int _openSlotCount;
	private MatchShroudMode _hostShroudMode = MatchShroudMode.FromMap;
	private bool _hostChoseSpectatorDelay;

	private readonly SortedDictionary<int, LobbySeat> _seats = new();
	private readonly Dictionary<int, int> _slotByPeer = new();
	private readonly List<LobbyChatMessage> _chatHistory = new();


	private const int MaximumChatHistory = 200;

	private const double LinkStatisticsIntervalSeconds = 1.0;

	private const float PacketLossSmoothingFactor = 0.35f;

	private double _linkStatisticsTimer;

	private readonly float[] _smoothedPacketLoss = new float[EcsSharedMemory.MAX_PLAYERS];
	private readonly bool[] _hasSmoothedPacketLoss = new bool[EcsSharedMemory.MAX_PLAYERS];


	private int _adminPeerId;
	private long _revision;
	private int _nextComputerNumber = 1;
	private bool _countdownActive;
	private double _countdownRemainingSeconds;
	private int _lastCountdownSeconds;
	private bool _matchStarted;

	public ServerLobby(ServerArguments arguments, ServerLog log, Action<int, NetworkFrameKind, byte[], FrameDelivery> send, Action<int> disconnect,
		Func<IReadOnlyList<MatchRosterSeat>, IReadOnlyList<(int PeerId, int Slot)>, IReadOnlyDictionary<ulong, int>, int, string?> startMatch, Action lobbyAbandoned,
		Func<int, PeerLinkStatistics?> readPeerLink, Func<string?> readStartWarning)
	{
		_log = log;
		_send = send;
		_disconnect = disconnect;
		_startMatch = startMatch;
		_lobbyAbandoned = lobbyAbandoned;
		_readPeerLink = readPeerLink;
		_readStartWarning = readStartWarning;
		_mapFolder = arguments.MapPath;
		_mapName = ResolveMapName(arguments);
		_mapVersion = ResolveMapVersion(arguments);

		for (int slot = 1; slot < _openSlots.Length; slot++) _openSlots[slot] = true;
		_openSlotCount = LobbyLimits.MaximumSeats;

		ApplyJoinCode(arguments.JoinCode);
	}

	public bool MatchStarted => _matchStarted;

	public int SeatLimit { get; private set; } = EcsSharedMemory.MAX_PLAYERS - 1;

	public bool TrySetPlayerSlotLimit(int maximumPlayers)
	{
		if (maximumPlayers <= 0 || maximumPlayers >= EcsSharedMemory.MAX_PLAYERS) return false;
		if (maximumPlayers == SeatLimit) return true;

		SeatLimit = maximumPlayers;

		bool changed = false;
		for (int slot = 1; slot < _openSlots.Length; slot++)
		{
			if (slot <= maximumPlayers || !_openSlots[slot]) continue;

			_openSlots[slot] = false;
			changed = true;
		}

		_openSlotCount = CountOpenSlots();
		_log.Write($"the lobby's map reserves every player slot after {maximumPlayers} for itself");
		if (changed) BroadcastState();
		return true;
	}

	public int AdminPeerId => _adminPeerId;

	public string MapName => _mapName;

	public string MapVersion => _mapVersion;

	public int OpenSlotCount => _openSlotCount;

	public int SlotCount => Math.Min(_openSlots.Length - 1, SeatLimit);

	public bool IsSlotOpen(int slot) => slot > 0 && slot < _openSlots.Length && _openSlots[slot];

	public bool TrySetSlotOpen(int slot, bool open)
	{
		if (slot <= 0 || slot >= _openSlots.Length) return false;
		if (open && slot > SeatLimit)
		{
			_log.Write($"player slot {slot} was opened, but the lobby's map keeps every slot after {SeatLimit} for its own players; the order is refused");
			return false;
		}

		if (_openSlots[slot] == open) return true;

		_openSlots[slot] = open;
		_openSlotCount = CountOpenSlots();
		_log.Write($"the lobby's host {(open ? "opened" : "closed")} player slot {slot}");
		BroadcastState();
		return true;
	}

	public bool TrySetOpenSlotCount(int count)
	{
		if (count <= 0 || count >= _openSlots.Length) return false;

		count = Math.Min(count, SeatLimit);
		bool changed = false;
		for (int slot = 1; slot < _openSlots.Length; slot++)
		{
			bool open = slot <= count && !_seats.ContainsKey(slot);
			if (_openSlots[slot] == open) continue;

			_openSlots[slot] = open;
			changed = true;
		}

		if (!changed) return true;

		_openSlotCount = CountOpenSlots();
		_log.Write($"the lobby's map offers the first {count} player slot(s)");
		BroadcastState();
		return true;
	}

	public IReadOnlyDictionary<int, LobbyMatchSetting> MatchSettings => _matchSettings;

	public LobbySettingSet MatchSettingValues
	{
		get
		{
			var values = new LobbySettingSet();
			foreach (KeyValuePair<int, LobbyMatchSetting> pair in _matchSettings) values.Set(pair.Key, pair.Value.Value);
			return values;
		}
	}

	public bool TrySetLobbySetting(int settingId, int value)
	{
		if (!_matchSettings.TryGetValue(settingId, out LobbyMatchSetting? setting))
		{
			_log.Write($"the lobby's host set match setting {settingId}, which this lobby's map does not declare; the order is refused");
			return false;
		}

		int clamped = Math.Clamp(value, setting.Minimum, setting.Maximum);
		if (clamped != value)
		{
			_log.Write($"match setting {settingId} was set to {value}, outside the {setting.Minimum} to {setting.Maximum} its map states; the order is refused");
			return false;
		}

		if (setting.Value == value) return true;

		setting.Value = value;
		_log.Write($"the lobby's host set '{setting.Label}' to {value}");
		BroadcastState();
		return true;
	}

	public void DeclareMatchSetting(int settingId, LobbySettingControl control, string label, string tooltip, int defaultValue)
	{
		if (settingId <= 0) return;

		if (_matchSettings.TryGetValue(settingId, out LobbyMatchSetting? existing))
		{
			existing.Label = label;
			existing.Tooltip = tooltip;
			existing.Control = control;
			return;
		}

		var setting = new LobbyMatchSetting
		{
			SettingId = settingId,
			Label = label,
			Tooltip = tooltip,
			Control = control,
			Value = control == LobbySettingControl.Toggle ? Math.Clamp(defaultValue, 0, 1) : defaultValue,
			Minimum = 0,
			Maximum = control == LobbySettingControl.Toggle ? 1 : defaultValue
		};

		_matchSettings[settingId] = setting;
		_log.Write($"the lobby's map declared the '{label}' match setting ({control}, default {setting.Value})");
		BroadcastState();
	}

	public void DeclareMatchSettingOption(int settingId, string optionLabel)
	{
		if (!_matchSettings.TryGetValue(settingId, out LobbyMatchSetting? setting)) return;

		var options = new List<string>(setting.Options.Length + 1);
		options.AddRange(setting.Options);
		options.Add(optionLabel);

		setting.Options = options.ToArray();
		setting.Maximum = setting.Options.Length - 1;
		if (setting.Value > setting.Maximum) setting.Value = setting.Maximum;
		BroadcastState();
	}

	public void DeclareMatchSettingRange(int settingId, int minimum, int maximum)
	{
		if (!_matchSettings.TryGetValue(settingId, out LobbyMatchSetting? setting)) return;
		if (minimum < 0 || maximum < minimum) return;

		setting.Minimum = minimum;
		setting.Maximum = maximum;
		setting.Value = Math.Clamp(setting.Value, minimum, maximum);
		BroadcastState();
	}

	public int GetMatchSettingValue(int settingId)
	{
		return _matchSettings.TryGetValue(settingId, out LobbyMatchSetting? setting) ? setting.Value : 0;
	}

	public MatchShroudMode EffectiveShroudMode
	{
		get
		{
			if (_hostShroudMode != MatchShroudMode.FromMap) return _hostShroudMode;
			return Roster?.ShroudMode ?? MatchShroudMode.FromMap;
		}
	}

	public bool TrySetShroudMode(MatchShroudMode shroudMode)
	{
		if (!Enum.IsDefined(shroudMode)) return false;
		if (_hostShroudMode == shroudMode) return true;

		_hostShroudMode = shroudMode;
		_log.Write($"the lobby's host set the shroud mode to {shroudMode}");
		BroadcastState();
		return true;
	}

	private int CountOpenSlots()
	{
		int count = 0;
		for (int slot = 1; slot < _openSlots.Length; slot++)
		{
			if (_openSlots[slot]) count++;
		}

		return count;
	}

	public int PlayingSeatCount
	{
		get
		{
			int count = 0;
			foreach (LobbySeat seat in _seats.Values)
			{
				if (seat.Team >= 1) count++;
			}

			return count;
		}
	}

	public ServerLobbyRoster? Roster { get; set; }

	public IReadOnlyCollection<LobbySeat> Seats => _seats.Values;

	public bool TryGetSeatBySlot(int slot, out LobbySeat seat) => _seats.TryGetValue(slot, out seat);

	public string HostStability { get; private set; } = "Excellent";

	public bool PlaytestVoteRequested { get; private set; }
}
