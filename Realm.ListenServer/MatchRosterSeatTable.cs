using System;
using System.Collections.Generic;
using Realm.Ecs;
using Realm.Shared.Maps;
using Realm.Shared.Network;
using Realm.Shared.Players;

namespace Realm.ListenServer;

public class MatchRosterSeatTable : ILobbySeatTable
{
	private readonly ServerLog _log;
	private readonly Dictionary<int, LobbySeat> _seats = new();
	private readonly bool[] _openSlots = new bool[EcsSharedMemory.MAX_PLAYERS];
	private readonly uint[] _colorOverrides = new uint[EcsSharedMemory.MAX_PLAYERS];
	private readonly uint[] _minimapPlayerColors = new uint[EcsSharedMemory.MAX_PLAYERS];
	private readonly uint[] _minimapTeamColors = new uint[EcsSharedMemory.MAX_PLAYERS];
	private readonly int[] _proxyOwners = new int[EcsSharedMemory.MAX_PLAYERS];
	private long _revision;

	public MatchRosterSeatTable(IReadOnlyList<MatchRosterSeat> roster, ServerLog log)
	{
		_log = log;

		for (int slot = 1; slot < _openSlots.Length; slot++) _openSlots[slot] = true;

		bool hostAssigned = false;
		for (int index = 0; index < roster.Count; index++)
		{
			MatchRosterSeat seat = roster[index];
			if (seat.Slot <= 0 || seat.Slot >= EcsSharedMemory.MAX_PLAYERS) continue;

			_seats[seat.Slot] = new LobbySeat
			{
				Slot = seat.Slot,
				SteamId = seat.SteamId,
				Name = seat.Name,
				Faction = seat.Faction,
				Team = seat.Team,
				TeamName = TeamNameOf(seat.Team),
				IsComputer = seat.IsComputer,
				IsHost = !seat.IsComputer && !hostAssigned,

				ColorRgba = PlayerColorPalette.GetColorRgba(seat.Slot),
				IsReady = true,
				IsMapReady = true,
				IsLoadReady = true
			};

			if (!seat.IsComputer) hostAssigned = true;
		}
	}

	public int OpenSlotCount
	{
		get
		{
			int count = 0;
			for (int slot = 1; slot < _openSlots.Length; slot++)
			{
				if (_openSlots[slot]) count++;
			}

			return count;
		}
	}

	public bool TryGetSeatBySlot(int slot, out LobbySeat seat) => _seats.TryGetValue(slot, out seat);

	public void BroadcastState() => StateDescribed?.Invoke(DescribeState());

	public Action<LobbyStateMessage>? StateDescribed;

	public LobbyStateMessage DescribeState()
	{
		var seats = new LobbySeat[_seats.Count];
		int index = 0;
		foreach (LobbySeat seat in _seats.Values) seats[index++] = seat;

		var openSlots = new bool[_openSlots.Length];
		Array.Copy(_openSlots, openSlots, _openSlots.Length);

		return new LobbyStateMessage
		{
			Seats = seats,
			MapName = string.Empty,
			MapVersion = string.Empty,
			SlotCount = _openSlots.Length - 1,
			OpenSlots = openSlots,
			Factions = Array.Empty<string>(),
			Settings = Array.Empty<LobbyMatchSettingMessage>(),
			ColorOverlays = DescribeColorOverlays(),
			MinimapPlayerColors = (uint[])_minimapPlayerColors.Clone(),
			MinimapTeamColors = (uint[])_minimapTeamColors.Clone(),
			ProxyOwners = (int[])_proxyOwners.Clone(),
			Revision = ++_revision
		};
	}

	private uint[] DescribeColorOverlays()
	{
		var overlays = new uint[_colorOverrides.Length];
		for (int slot = 1; slot < overlays.Length; slot++)
		{
			if (!_seats.ContainsKey(slot)) overlays[slot] = _colorOverrides[slot];
		}

		return overlays;
	}

	public bool ApplyRosterFaction(int slot, string faction)
	{
		if (!_seats.TryGetValue(slot, out LobbySeat seat)) return false;

		seat.Faction = faction;
		_seats[slot] = seat;
		return true;
	}

	public bool ApplyRosterTeam(int slot, int team)
	{
		if (!_seats.TryGetValue(slot, out LobbySeat seat)) return false;

		int chosenTeam = Math.Max(0, team);
		if (!CanSeatPlayTeam(slot, chosenTeam, seat.Team))
		{
			_log.Write($"seat {slot} was put on team {chosenTeam}, which needs a player slot this match leaves open; the order is refused");
			return false;
		}

		seat.Team = chosenTeam;
		seat.TeamName = TeamNameOf(chosenTeam);
		_seats[slot] = seat;
		return true;
	}

	public bool ApplyRosterColor(int slot, uint colorRgba)
	{
		if (slot <= 0 || slot >= _openSlots.Length) return false;

		if (!_seats.TryGetValue(slot, out LobbySeat seat))
		{
			_colorOverrides[slot] = colorRgba;
			return true;
		}

		seat.ColorRgba = colorRgba;
		_seats[slot] = seat;
		_colorOverrides[slot] = 0;
		return true;
	}

	public bool ApplyRosterMinimapColor(int slot, MinimapColorMode mode, uint colorRgba)
	{
		if (slot <= 0 || slot >= _openSlots.Length) return false;
		if (mode != MinimapColorMode.TeamColors && mode != MinimapColorMode.PlayerColors) return false;

		if (mode == MinimapColorMode.TeamColors)
		{
			_minimapTeamColors[slot] = colorRgba;
		}
		else
		{
			_minimapPlayerColors[slot] = colorRgba;
		}

		return true;
	}

	public uint ColorOverrideOf(int slot) => slot > 0 && slot < _openSlots.Length ? _colorOverrides[slot] : 0u;

	public uint MinimapColorOf(int slot, MinimapColorMode mode)
	{
		if (slot <= 0 || slot >= _openSlots.Length) return 0u;

		return mode == MinimapColorMode.TeamColors ? _minimapTeamColors[slot] : _minimapPlayerColors[slot];
	}

	public bool ApplyRosterProxyOwner(int slot, int ownerSlot)
	{
		if (slot <= 0 || slot >= _openSlots.Length) return false;
		if (ownerSlot != 0 && (ownerSlot <= 0 || ownerSlot >= _openSlots.Length || ownerSlot == slot)) return false;

		_proxyOwners[slot] = ownerSlot;
		return true;
	}

	public int ProxyOwnerOf(int slot) => slot > 0 && slot < _proxyOwners.Length ? _proxyOwners[slot] : 0;

	public bool TrySetPlayerSlotLimit(int maximumPlayers)
	{
		if (maximumPlayers <= 0 || maximumPlayers >= _openSlots.Length) return false;

		for (int slot = 1; slot < _openSlots.Length; slot++)
		{
			if (slot <= maximumPlayers) continue;
			_openSlots[slot] = false;
		}

		return true;
	}

	public bool TrySetSlotOpen(int slot, bool open)
	{
		if (slot <= 0 || slot >= _openSlots.Length) return false;

		_openSlots[slot] = open;
		return true;
	}

	public bool TrySetOpenSlotCount(int count)
	{
		if (count <= 0 || count >= _openSlots.Length) return false;

		for (int slot = 1; slot < _openSlots.Length; slot++) _openSlots[slot] = slot <= count;
		return true;
	}

	public void SetSpectatorDelayDefault(bool enabled)
	{
	}

	public void DeclareMatchSetting(int settingId, LobbySettingControl control, string label, string tooltip, int defaultValue)
	{
	}

	public void DeclareMatchSettingOption(int settingId, string optionLabel)
	{
	}

	public void DeclareMatchSettingRange(int settingId, int minimum, int maximum)
	{
	}

	public int GetMatchSettingValue(int settingId)
	{
		return 0;
	}

	public List<MatchRosterSeat> ToMatchRosterSeats(IReadOnlyList<MatchRosterSeat> roster)
	{
		var seated = new List<MatchRosterSeat>(roster.Count);
		for (int index = 0; index < roster.Count; index++)
		{
			MatchRosterSeat original = roster[index];
			if (!_seats.TryGetValue(original.Slot, out LobbySeat seat)) continue;
			if (!IsSlotOpen(seat.Slot)) continue;

			seated.Add(original with { Team = seat.Team, TeamName = seat.TeamName, Faction = seat.Faction });
		}

		seated.Sort(static (left, right) => left.Slot.CompareTo(right.Slot));
		return seated;
	}

public bool IsSlotOpen(int slot) => slot > 0 && slot < _openSlots.Length && _openSlots[slot];

	private bool CanSeatPlayTeam(int slot, int team, int heldTeam)
	{
		if (team < 1) return true;
		if (heldTeam >= 1) return true;

		return IsSlotOpen(slot);
	}

	private static string TeamNameOf(int team) => team < 1 ? LobbyLimits.SpectatorTeamName : $"Team {team}";
}
