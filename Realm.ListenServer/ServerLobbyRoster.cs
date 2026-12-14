using Realm.Ecs;
using Realm.Shared.Network;
using Realm.Shared.Terrain;

namespace Realm.ListenServer;

public class ServerLobbyRoster
{
	private readonly ILobbySeatTable _lobby;
	private readonly ServerLog _log;
	private readonly List<string> _factions = new(EcsSharedMemory.MAX_LOBBY_FACTIONS);
	private readonly bool[] _factionLocked = new bool[EcsSharedMemory.MAX_PLAYERS];
	private readonly bool[] _teamLocked = new bool[EcsSharedMemory.MAX_PLAYERS];
	private readonly bool[] _colorLocked = new bool[EcsSharedMemory.MAX_PLAYERS];
	private readonly string?[] _teamSpawnCoordinates = new string?[EcsSharedMemory.MAX_PLAYERS];
	private readonly List<string> _boardCoordinates = new();
	private IntPtr _sharedMemoryBase = IntPtr.Zero;
	private uint _revision;
	private int _teamCount = LobbyLimits.DefaultTeamCount;
	private bool _teamsTogether = true;
	private bool _hostChoseTeamsTogether;
	private MatchShroudMode _shroudMode = MatchShroudMode.FromMap;

	public ServerLobbyRoster(ILobbySeatTable lobby, ServerLog log, int teamCount = LobbyLimits.DefaultTeamCount)
	{
		_lobby = lobby;
		_log = log;
		_teamCount = Math.Clamp(teamCount, 1, LobbyLimits.MaximumSeats);
	}

	public int FactionCount => _factions.Count;

	public int TeamCount => _teamCount;

	public bool TeamsTogether => _teamsTogether;

	public MatchShroudMode ShroudMode => _shroudMode;


	public void SetTeamCount(int teamCount)
	{
		int clamped = Math.Clamp(teamCount, 1, LobbyLimits.MaximumSeats);
		if (clamped == _teamCount) return;

		_teamCount = clamped;
		_log.Write($"the lobby now offers {_teamCount} team(s)");
		Publish();
		_lobby.BroadcastState();
	}

	public bool AddFaction(string? factionName)
	{
		string name = NormaliseFactionName(factionName);
		if (name.Length == 0) return false;
		if (IndexOfFaction(name) >= 0) return true;
		if (_factions.Count >= EcsSharedMemory.MAX_LOBBY_FACTIONS)
		{
			_log.Write($"the lobby already offers {_factions.Count} faction(s); '{name}' is not added");
			return false;
		}

		_factions.Add(name);
		_log.Write($"lobby faction '{name}' added to the roster");
		Publish();
		return true;
	}

	public bool TryGetSeat(int slot, out LobbySeat seat) => _lobby.TryGetSeatBySlot(slot, out seat);

	public int IndexOfFaction(string? factionName)
	{
		if (string.IsNullOrWhiteSpace(factionName)) return -1;

		for (int index = 0; index < _factions.Count; index++)
		{
			if (string.Equals(_factions[index], factionName, StringComparison.OrdinalIgnoreCase)) return index;
		}

		return -1;
	}

	public string GetFactionName(int factionIndex)
	{
		return factionIndex >= 0 && factionIndex < _factions.Count ? _factions[factionIndex] : string.Empty;
	}

	public string[] GetFactionNames()
	{
		return _factions.ToArray();
	}

	public bool IsFactionLocked(int slot) => InRange(slot) && _factionLocked[slot];

	public bool IsTeamLocked(int slot) => InRange(slot) && _teamLocked[slot];

	public bool IsColorLocked(int slot) => InRange(slot) && _colorLocked[slot];

	public void SetFactionLocked(int slot, bool locked)
	{
		if (InRange(slot)) _factionLocked[slot] = locked;
	}

	public void SetTeamLocked(int slot, bool locked)
	{
		if (InRange(slot)) _teamLocked[slot] = locked;
	}

	public void SetColorLocked(int slot, bool locked)
	{
		if (InRange(slot)) _colorLocked[slot] = locked;
	}

	public bool TrySetPlayerFaction(int slot, string? factionName)
	{
		if (!InRange(slot) || _factionLocked[slot]) return false;
		if (!_lobby.TryGetSeatBySlot(slot, out LobbySeat seat) || seat.IsComputer && string.IsNullOrWhiteSpace(factionName)) return false;

		int factionIndex = IndexOfFaction(factionName);
		if (factionIndex < 0)
		{
			_log.Write($"seat {slot} was offered faction '{factionName}', which this lobby's roster does not offer; the order is refused");
			return false;
		}

		return _lobby.ApplyRosterFaction(slot, _factions[factionIndex]);
	}

	public bool TrySetPlayerTeam(int slot, int teamIndex)
	{
		if (!InRange(slot) || _teamLocked[slot]) return false;
		if (teamIndex < 0 || teamIndex > _teamCount) return false;

		return _lobby.ApplyRosterTeam(slot, teamIndex);
	}

	public bool TrySetPlayerColor(int slot, uint colorRgba)
	{
		if (!InRange(slot) || _colorLocked[slot]) return false;
		return _lobby.ApplyRosterColor(slot, colorRgba);
	}

	public uint GetPlayerColor(int slot)
	{
		if (_lobby.TryGetSeatBySlot(slot, out LobbySeat seat)) return seat.ColorRgba;
		return _lobby.ColorOverrideOf(slot);
	}

	public uint GetPlayerMinimapColor(int slot, MinimapColorMode mode) => _lobby.MinimapColorOf(slot, mode);

	public bool SetPlayerMinimapColor(int slot, MinimapColorMode mode, uint colorRgba)
	{
		if (!InRange(slot)) return false;
		return _lobby.ApplyRosterMinimapColor(slot, mode, colorRgba);
	}

	public bool SetPlayerProxyOwner(int slot, int ownerSlot)
	{
		if (!InRange(slot)) return false;
		return _lobby.ApplyRosterProxyOwner(slot, ownerSlot);
	}

	public bool TrySetPlayerSlotLimit(int maximumPlayers) => _lobby.TrySetPlayerSlotLimit(maximumPlayers);

	public bool IsSlotOpen(int slot) => _lobby.IsSlotOpen(slot);

	public int GetMatchSettingValue(int settingId) => _lobby.GetMatchSettingValue(settingId);

	public bool TrySetSlotOpen(int slot, bool open)
	{
		return _lobby.TrySetSlotOpen(slot, open);
	}

	public bool TrySetOpenSlotCount(int count)
	{
		return _lobby.TrySetOpenSlotCount(count);
	}

	public void DeclareMatchSetting(int settingId, LobbySettingControl control, string label, string tooltip, int defaultValue)
	{
		_lobby.DeclareMatchSetting(settingId, control, label, tooltip, defaultValue);
	}

	public void DeclareMatchSettingOption(int settingId, string optionLabel)
	{
		_lobby.DeclareMatchSettingOption(settingId, optionLabel);
	}

	public void DeclareMatchSettingRange(int settingId, int minimum, int maximum)
	{
		_lobby.DeclareMatchSettingRange(settingId, minimum, maximum);
	}

	public void SetSpectatorDelayDefault(bool enabled)
	{
		_lobby.SetSpectatorDelayDefault(enabled);
	}

	public void BindBoardCoordinates(IReadOnlyList<CoordinateSaveData>? coordinates)
	{
		_boardCoordinates.Clear();
		if (coordinates == null) return;

		for (int index = 0; index < coordinates.Count; index++)
		{
			string name = coordinates[index].Name;
			if (string.IsNullOrWhiteSpace(name)) continue;
			if (_boardCoordinates.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;

			_boardCoordinates.Add(name);
		}
	}

	public void SetTeamsTogetherDefault(bool teamsTogether)
	{
		if (_hostChoseTeamsTogether) return;
		if (_teamsTogether == teamsTogether) return;

		_teamsTogether = teamsTogether;
		_log.Write($"the lobby's map states teams together: {(teamsTogether ? "on" : "off")}");
		_lobby.BroadcastState();
	}

	public bool TrySetTeamsTogether(bool teamsTogether)
	{
		_hostChoseTeamsTogether = true;
		if (_teamsTogether == teamsTogether) return true;

		_teamsTogether = teamsTogether;
		_log.Write($"the lobby's host set teams together {(teamsTogether ? "on" : "off")}");
		_lobby.BroadcastState();
		return true;
	}

	public void SetShroudModeDefault(MatchShroudMode mode)
	{
		if (!Enum.IsDefined(mode)) return;
		if (_shroudMode == mode) return;

		_shroudMode = mode;
		_log.Write($"the lobby's map states the shroud mode: {mode}");
		_lobby.BroadcastState();
	}

	public bool SetTeamSpawnCoordinate(int teamIndex, string? coordinateName)
	{
		if (teamIndex <= 0 || teamIndex >= EcsSharedMemory.MAX_PLAYERS) return false;

		string name = (coordinateName ?? string.Empty).Trim();
		if (name.Length == 0)
		{
			_teamSpawnCoordinates[teamIndex] = null;
			return true;
		}

		string? authored = FindBoardCoordinate(name);
		if (authored == null)
		{
			_log.Write($"team {teamIndex} was seated in coordinate '{name}', which this board does not author; the order is refused");
			return false;
		}

		_teamSpawnCoordinates[teamIndex] = authored;
		_log.Write($"team {teamIndex} begins inside coordinate '{authored}'");
		return true;
	}

	public string?[] CopyTeamSpawnCoordinates()
	{
		return (string?[])_teamSpawnCoordinates.Clone();
	}

	private string? FindBoardCoordinate(string coordinateName)
	{
		for (int index = 0; index < _boardCoordinates.Count; index++)
		{
			if (string.Equals(_boardCoordinates[index], coordinateName, StringComparison.OrdinalIgnoreCase)) return _boardCoordinates[index];
		}

		return null;
	}

	public void BindSharedMemory(IntPtr sharedMemoryBase)
	{
		_sharedMemoryBase = sharedMemoryBase;
		Publish();
	}

	public unsafe void Publish()
	{
		IntPtr sharedMemoryBase = _sharedMemoryBase;
		if (sharedMemoryBase == IntPtr.Zero) return;

		LobbyRosterHeader* header = EcsSharedMemory.LobbyRosterHeaderAt(sharedMemoryBase);
		header->OpenSlotCount = _lobby.OpenSlotCount;
		header->FactionCount = _factions.Count;
		header->TeamCount = _teamCount;
		header->SlotCount = EcsSharedMemory.MAX_PLAYERS;
		header->Revision = ++_revision;

		char* names = EcsSharedMemory.LobbyFactionNamesAt(sharedMemoryBase);
		for (int index = 0; index < EcsSharedMemory.MAX_LOBBY_FACTIONS; index++)
		{
			char* name = names + index * EcsSharedMemory.LOBBY_FACTION_NAME_CHARACTERS;
			int length = 0;
			if (index < _factions.Count)
			{
				string faction = _factions[index];
				length = Math.Min(faction.Length, EcsSharedMemory.LOBBY_FACTION_NAME_CHARACTERS - 1);
				faction.AsSpan(0, length).CopyTo(new Span<char>(name, length));
			}

			for (int rest = length; rest < EcsSharedMemory.LOBBY_FACTION_NAME_CHARACTERS; rest++) name[rest] = '\0';
		}

		PlayerRosterSlot* slots = EcsSharedMemory.PlayerRosterSlotsAt(sharedMemoryBase);
		for (int slot = 0; slot < EcsSharedMemory.MAX_PLAYERS; slot++)
		{
			PlayerRosterSlot* entry = slots + slot;
			entry->FactionLocked = (byte)(_factionLocked[slot] ? 1 : 0);
			entry->TeamLocked = (byte)(_teamLocked[slot] ? 1 : 0);
			entry->ColorLocked = (byte)(_colorLocked[slot] ? 1 : 0);
			entry->Open = (byte)(_lobby.IsSlotOpen(slot) ? 1 : 0);
			entry->MinimapPlayerColorRgba = _lobby.MinimapColorOf(slot, MinimapColorMode.PlayerColors);
			entry->MinimapTeamColorRgba = _lobby.MinimapColorOf(slot, MinimapColorMode.TeamColors);

			if (!_lobby.TryGetSeatBySlot(slot, out LobbySeat seat))
			{
				entry->Occupied = 0;
				entry->Computer = 0;
				entry->Host = 0;
				entry->FactionIndex = -1;
				entry->TeamIndex = 0;
				entry->ColorRgba = _lobby.ColorOverrideOf(slot);
				continue;
			}

			entry->Occupied = 1;
			entry->Computer = (byte)(seat.IsComputer ? 1 : 0);
			entry->Host = (byte)(seat.IsHost ? 1 : 0);
			entry->FactionIndex = IndexOfFaction(seat.Faction);
			entry->TeamIndex = seat.Team;
			entry->ColorRgba = seat.ColorRgba;
		}
	}

	private static bool InRange(int slot)
	{
		return slot > 0 && slot < EcsSharedMemory.MAX_PLAYERS;
	}

	private static string NormaliseFactionName(string? factionName)
	{
		string sanitized = LobbyLimits.Sanitize(factionName, EcsSharedMemory.LOBBY_FACTION_NAME_CHARACTERS - 1);
		return sanitized.Trim();
	}
}
