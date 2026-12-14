using System.Numerics;
using System.Security.Cryptography;
using MemoryPack;
using Realm.Ecs;
using Realm.Shared.Distribution;
using Realm.Shared.Maps;
using Realm.Shared.Network;
using Realm.Shared.Players;
using Realm.Shared.Services;

namespace Realm.ListenServer;

public partial class ServerLobby
	{
	private static bool InPlayerRange(int slot) => slot > 0 && slot < EcsSharedMemory.MAX_PLAYERS;

	public bool ApplyRosterFaction(int slot, string faction)
	{
		if (!_seats.TryGetValue(slot, out LobbySeat seat)) return false;
		seat.Faction = faction;
		_seats[slot] = seat;
		BroadcastState();
		return true;
	}

	public bool ApplyRosterTeam(int slot, int team)
	{
		if (!_seats.TryGetValue(slot, out LobbySeat seat)) return false;

		int chosenTeam = Math.Max(0, team);
		if (!CanSeatPlayTeam(slot, chosenTeam, seat.Team))
		{
			_log.Write($"seat {slot} was put on team {chosenTeam}, which needs a free player seat this lobby does not have; the order is refused");
			return false;
		}

		seat.Team = chosenTeam;
		seat.TeamName = chosenTeam == 0 ? LobbyLimits.SpectatorTeamName : $"Team {chosenTeam}";
		if (chosenTeam == 0) seat.IsReady = false;
		_seats[slot] = seat;
		BroadcastState();
		return true;
	}

	public bool ApplyRosterColor(int slot, uint colorRgba)
	{
		if (!InPlayerRange(slot)) return false;

		if (_seats.TryGetValue(slot, out LobbySeat seat))
		{
			if (seat.ColorRgba == colorRgba && _colorOverrides[slot] == 0) return true;

			seat.ColorRgba = colorRgba;
			_seats[slot] = seat;
			_colorOverrides[slot] = 0;
		}
		else
		{
			if (_colorOverrides[slot] == colorRgba) return true;

			_colorOverrides[slot] = colorRgba;
		}

		BroadcastState();
		return true;
	}

	public bool ApplyRosterMinimapColor(int slot, MinimapColorMode mode, uint colorRgba)
	{
		if (!InPlayerRange(slot)) return false;
		if (mode != MinimapColorMode.TeamColors && mode != MinimapColorMode.PlayerColors) return false;

		if (mode == MinimapColorMode.TeamColors)
		{
			if (_minimapTeamColors[slot] == colorRgba) return true;
			_minimapTeamColors[slot] = colorRgba;
		}
		else
		{
			if (_minimapPlayerColors[slot] == colorRgba) return true;
			_minimapPlayerColors[slot] = colorRgba;
		}

		BroadcastState();
		return true;
	}

	public bool ApplyRosterProxyOwner(int slot, int ownerSlot)
	{
		if (!InPlayerRange(slot)) return false;
		if (ownerSlot != 0 && (!InPlayerRange(ownerSlot) || ownerSlot == slot)) return false;

		if (_proxyOwners[slot] == ownerSlot) return true;

		_proxyOwners[slot] = ownerSlot;
		BroadcastState();
		return true;
	}

	public int ProxyOwnerOf(int slot) => InPlayerRange(slot) ? _proxyOwners[slot] : 0;

	public uint ColorOverrideOf(int slot) => InPlayerRange(slot) ? _colorOverrides[slot] : 0u;

	public uint MinimapColorOf(int slot, MinimapColorMode mode)
	{
		if (!InPlayerRange(slot)) return 0u;

		return mode == MinimapColorMode.TeamColors ? _minimapTeamColors[slot] : _minimapPlayerColors[slot];
	}

	public void CopyColorOverlays(out uint[] colors, out uint[] minimapPlayerColors, out uint[] minimapTeamColors)
	{
		colors = (uint[])_colorOverrides.Clone();
		minimapPlayerColors = (uint[])_minimapPlayerColors.Clone();
		minimapTeamColors = (uint[])_minimapTeamColors.Clone();

		for (int slot = 1; slot < colors.Length; slot++)
		{
			if (_seats.ContainsKey(slot)) colors[slot] = 0u;
		}
	}

	public int[] CopyProxyOwners() => (int[])_proxyOwners.Clone();

	public bool HasHumanSeat
	{
		get
		{
			foreach (LobbySeat seat in _seats.Values)
			{
				if (seat.IsComputer || seat.IsDisconnected) continue;
				return true;
			}

			return false;
		}
	}

	public bool TryGetSeat(int peerId, out LobbySeat seat)
	{
		seat = default;
		if (!_slotByPeer.TryGetValue(peerId, out int slot)) return false;
		if (!_seats.TryGetValue(slot, out seat)) return false;
		return true;
	}

	private bool TryFindSeat(int seatPeerId, out LobbySeat seat)
	{
		if (TryGetSeat(seatPeerId, out seat)) return true;

		foreach (LobbySeat candidate in _seats.Values)
		{
			if (candidate.PeerId != seatPeerId) continue;
			seat = candidate;
			return true;
		}

		seat = default;
		return false;
	}

	public IReadOnlyList<LobbyChatMessage> ChatHistory => _chatHistory;
}
