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
	private bool TryDescribeStartWarning(out string warning)
	{
		warning = string.Empty;

		string? described = _readStartWarning();
		if (string.IsNullOrWhiteSpace(described)) return false;

		warning = LobbyLimits.Sanitize(described, LobbyLimits.MaximumStartWarningLength);
		return warning.Length > 0;
	}

	private void SendStartWarning(int peerId, string warning)
	{
		_log.Write($"the lobby's map asks its host to read a warning before the match starts; the countdown waits for it");

		var message = new LobbyStartWarningMessage { Message = warning };
		_send(peerId, NetworkFrameKind.LobbyStartWarning, MemoryPackSerializer.Serialize(message), FrameDelivery.Reliable);
	}

	private void StartCountdown(int starterSlot, bool ignoreReadiness)
	{
		if (_countdownActive) return;

		string? rejection = ValidateStart(ignoreReadiness);
		if (rejection != null)
		{
			SendSystemLineTo(starterSlot, rejection);
			return;
		}

		_countdownActive = true;
		_lastCountdownSeconds = LobbyLimits.CountdownSeconds;
		_countdownRemainingSeconds = LobbyLimits.CountdownSeconds;
		AddSystemChat($"Game starting in {LobbyLimits.CountdownSeconds} seconds on map: {_mapName}.");
		BroadcastState();
	}

	private string? ValidateStart(bool ignoreReadiness)
	{
		if (string.IsNullOrEmpty(_mapName)) return "This lobby has no map to play.";
		if (!Directory.Exists(_mapFolder)) return "The lobby's map folder is no longer available.";

		bool hasPlayingPlayer = false;
		foreach (LobbySeat seat in _seats.Values)
		{
			if (seat.IsComputer) continue;
			if (seat.IsDisconnected) continue;
			if (seat.Team < 1) continue;

			hasPlayingPlayer = true;
			if (!seat.IsMapReady) return "Some players are still downloading the map. Wait for them or remove them before starting the game.";
			if (!seat.IsLoadReady) return "Some players are still loading the match. Wait for them or remove them before starting the game.";
			if (!ignoreReadiness && !seat.IsHost && !seat.IsReady) return "Not all players are ready to start.";
		}

		return hasPlayingPlayer ? null : "A match needs at least one connected player.";
	}

	private string? StartMatch()
	{
		string? rejection = ValidateStart(ignoreReadiness: true);
		if (rejection != null) return rejection;

		int seed = RandomNumberGenerator.GetInt32(1, int.MaxValue);
		var factionPicker = new Random(seed);
		string[] offeredFactions = Roster?.GetFactionNames() ?? Array.Empty<string>();

		var roster = new List<MatchRosterSeat>(_seats.Count);
		var assignments = new List<(int PeerId, int Slot)>(_seats.Count);
		var sessionSeats = new Dictionary<ulong, int>(_seats.Count);
		foreach (LobbySeat seat in _seats.Values)
		{
			string faction = ResolveSeatFaction(seat.Faction, offeredFactions, factionPicker);
			roster.Add(new MatchRosterSeat(seat.Slot, seat.SteamId, seat.Name, seat.Team, seat.TeamName, seat.IsComputer, (int)LobbyBotDifficultyRules.Clamp(seat.Difficulty), faction));
			if (!seat.IsComputer && seat.SteamId != 0) sessionSeats[seat.SteamId] = seat.Slot;
			if (!seat.IsComputer && !seat.IsDisconnected && seat.PeerId > 0) assignments.Add((seat.PeerId, seat.Slot));
		}

		if (Roster?.TeamsTogether == true)
		{
			GroupTeamsTogether(roster, assignments, sessionSeats);
			_log.Write("this lobby groups each team's players into consecutive player slots");
		}

		MatchShroudMode shroudMode = EffectiveShroudMode;
		if (shroudMode != MatchShroudMode.FromMap) _log.Write($"this lobby plays with the shroud mode {shroudMode}");

		rejection = _startMatch(roster, assignments, sessionSeats, seed);
		if (rejection != null) return rejection;

		_matchStarted = true;
		_countdownActive = false;

		var started = new LobbyMatchStartedMessage { MapName = _mapName, Seed = seed };
		byte[] payload = MemoryPackSerializer.Serialize(started);
		foreach (var pair in _slotByPeer)
		{
			_send(pair.Key, NetworkFrameKind.LobbyMatchStarted, payload, FrameDelivery.Reliable);
		}

		_log.Write($"the lobby started its match with {roster.Count} seat(s) and seed {seed}");

		var attached = new List<int>(_slotByPeer.Keys);
		var seated = new HashSet<int>();
		foreach (var assignment in assignments) seated.Add(assignment.PeerId);
		foreach (int peerId in attached)
		{
			if (seated.Contains(peerId)) continue;
			_log.Write($"peer {peerId} is attached but not seated in the match; ending its connection");
			_disconnect(peerId);
		}

		return null;
	}

	private static void GroupTeamsTogether(List<MatchRosterSeat> roster, List<(int PeerId, int Slot)> assignments, Dictionary<ulong, int> sessionSlots)
	{
		var playing = new List<MatchRosterSeat>(roster.Count);
		for (int index = 0; index < roster.Count; index++)
		{
			if (roster[index].Team >= 1) playing.Add(roster[index]);
		}

		playing.Sort((left, right) => left.Team != right.Team ? left.Team.CompareTo(right.Team) : left.Slot.CompareTo(right.Slot));

		var slotByOldSlot = new Dictionary<int, int>(playing.Count);
		for (int index = 0; index < playing.Count; index++)
		{
			slotByOldSlot[playing[index].Slot] = index + 1;
		}

		for (int index = 0; index < roster.Count; index++)
		{
			if (!slotByOldSlot.TryGetValue(roster[index].Slot, out int groupedSlot)) continue;
			roster[index] = roster[index] with { Slot = groupedSlot };
		}

		roster.Sort((left, right) => left.Slot.CompareTo(right.Slot));

		for (int index = 0; index < assignments.Count; index++)
		{
			(int peerId, int slot) = assignments[index];
			if (slotByOldSlot.TryGetValue(slot, out int groupedSlot)) assignments[index] = (peerId, groupedSlot);
		}

		if (sessionSlots.Count == 0) return;

		var groupedSessions = new Dictionary<ulong, int>(sessionSlots.Count);
		foreach (var pair in sessionSlots)
		{
			groupedSessions[pair.Key] = slotByOldSlot.TryGetValue(pair.Value, out int groupedSlot) ? groupedSlot : pair.Value;
		}

		sessionSlots.Clear();
		foreach (var pair in groupedSessions) sessionSlots[pair.Key] = pair.Value;
	}

	private static string ResolveSeatFaction(string faction, IReadOnlyList<string> offeredFactions, Random factionPicker)
	{
		if (!LobbyLimits.IsRandomFaction(faction)) return faction;
		if (offeredFactions.Count == 0) return string.Empty;

		return offeredFactions[factionPicker.Next(offeredFactions.Count)];
	}
}
