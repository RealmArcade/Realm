using System.Numerics;
using System.Security.Cryptography;
using MemoryPack;
using Realm.Shared.Distribution;
using Realm.Shared.Maps;
using Realm.Shared.Network;
using Realm.Shared.Players;
using Realm.Shared.Services;

namespace Realm.ListenServer;

public partial class ServerLobby
	{
	public string AdmitPeer(int peerId, string name, ulong steamId, bool proveAdmin, out bool isAdmin)
	{
		isAdmin = false;
		if (_matchStarted) return "server_rejected_lobby_is_closed";

		if (!proveAdmin && steamId != 0 && _refusedSteamIds.Contains(steamId))
		{
			_log.Write($"peer {peerId} asked to sit in a lobby that removed its Steam identity; the connection is refused");
			return LobbyLimits.KickedRejection;
		}

		if (proveAdmin && _adminPeerId == 0)
		{
			_adminPeerId = peerId;
			isAdmin = true;
			_log.Write($"peer {peerId} administers the lobby: it proved the ticket this authority was started with");
		}

		if (WaitsForJoinCode(steamId, proveAdmin))
		{
			WaitForJoinCode(peerId, name, steamId);
			BroadcastState();
			return string.Empty;
		}

		return SeatPeer(peerId, name, steamId, proveAdmin, out isAdmin);
	}

	private string SeatPeer(int peerId, string name, ulong steamId, bool proveAdmin, out bool isAdmin)
	{
		isAdmin = peerId == _adminPeerId;

		LobbySeat seat = default;
		bool restored = false;

		if (steamId != 0)
		{

			restored = TryFindSeatBySteamId(steamId, requireDisconnected: true, out seat) ||
			           TryFindSeatBySteamId(steamId, requireDisconnected: false, out seat);

			if (restored)
			{
				int previousPeerId = seat.PeerId;
				bool previousPeerStood = !seat.IsDisconnected;
				_slotByPeer.Remove(previousPeerId);
				if (previousPeerStood && previousPeerId != peerId) _disconnect(previousPeerId);
			}
		}

		if (!restored)
		{
			int slot = FindFreePlayingSlot(isAdmin ? 1 : 0);
			if (slot <= 0) return "server_rejected_no_free_slot";

			seat = new LobbySeat
			{
				Slot = slot,
				Name = DefaultName(name, slot, isAdmin),
				Faction = Roster?.GetFactionName(0) ?? string.Empty,
				TeamName = ResolveJoinTeamName(),
				ColorRgba = ResolveJoinColorRgba(slot),
				IsHost = isAdmin,
				LatencyMilliseconds = -1,
				JitterMilliseconds = -1,
				PacketLossPercent = -1f
			};
			seat.Team = ResolveTeamNumber(seat.TeamName, slot);
		}

		if (restored && proveAdmin && seat.IsHost) _adminPeerId = peerId;

		seat.PeerId = peerId;

		seat.SteamId = steamId;
		seat.IsHost = isAdmin || peerId == _adminPeerId;
		seat.IsDisconnected = false;
		if (!string.IsNullOrWhiteSpace(name)) seat.Name = LobbyLimits.SanitizeDisplayName(name);
		if (string.IsNullOrEmpty(seat.Name)) seat.Name = DefaultName(name, seat.Slot, seat.IsHost);
		seat.Name = MakeNameDistinct(seat.Name, seat.Slot);

		ResetSmoothedPacketLoss(seat.Slot);
		_seats[seat.Slot] = seat;
		_slotByPeer[peerId] = seat.Slot;

		if (restored) _log.Write($"peer {peerId} took back lobby seat {seat.Slot} as '{seat.Name}'");
		else _log.Write($"peer {peerId} admitted to the lobby as seat {seat.Slot} ('{seat.Name}'), {(seat.IsHost ? "administrator" : "member")}");

		AddSystemChat($"{seat.Name} joined the lobby.");
		BroadcastState();
		return string.Empty;
	}

	private bool IsSteamIdSeatedOnAnotherConnection(in LobbySeat dropped)
	{
		if (dropped.SteamId == 0) return false;

		foreach (var pair in _seats)
		{
			if (pair.Value.Slot == dropped.Slot) continue;
			if (pair.Value.IsDisconnected) continue;
			if (pair.Value.SteamId != dropped.SteamId) continue;

			return true;
		}

		return false;
	}

	private bool TryFindSeatBySteamId(ulong steamId, bool requireDisconnected, out LobbySeat seat)
	{
		foreach (var pair in _seats)
		{
			if (pair.Value.IsComputer) continue;
			if (requireDisconnected && !pair.Value.IsDisconnected) continue;
			if (pair.Value.SteamId != steamId) continue;

			seat = pair.Value;
			return true;
		}

		seat = default;
		return false;
	}
}
