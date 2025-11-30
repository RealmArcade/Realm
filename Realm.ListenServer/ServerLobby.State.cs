using System.Numerics;
using System.Security.Cryptography;
using MemoryPack;
using Realm.Shared.Distribution;
using Realm.Shared.Maps;
using Realm.Shared.Network;
using Realm.Shared.Players;
using Realm.Shared.Services;
using Realm.Shared.Simulation;

namespace Realm.ListenServer;

public partial class ServerLobby
	{
	public void SendStateTo(int peerId)
	{
		if (!TryGetSeat(peerId, out _) && !_waitingJoins.ContainsKey(peerId)) return;

		_send(peerId, NetworkFrameKind.LobbyState, SerializeStateFor(DescribeState(), peerId), FrameDelivery.Reliable);
		foreach (LobbyChatMessage line in _chatHistory)
		{
			_send(peerId, NetworkFrameKind.LobbyChat, MemoryPackSerializer.Serialize(line), FrameDelivery.Reliable);
		}
	}

	public void BroadcastState()
	{
		LobbyStateMessage state = DescribeState();
		foreach (var pair in _slotByPeer)
		{
			_send(pair.Key, NetworkFrameKind.LobbyState, SerializeStateFor(state, pair.Key), FrameDelivery.Reliable);
		}

		foreach (int waitingPeerId in _waitingJoins.Keys)
		{
			if (_slotByPeer.ContainsKey(waitingPeerId)) continue;
			_send(waitingPeerId, NetworkFrameKind.LobbyState, SerializeStateFor(state, waitingPeerId), FrameDelivery.Reliable);
		}
	}

	private byte[] SerializeStateFor(LobbyStateMessage state, int peerId)
	{
		LobbySeat[] seats = state.Seats;

		for (int index = 0; index < seats.Length; index++)
		{
			if (seats[index].PeerId != peerId) continue;
			break;
		}

		return MemoryPackSerializer.Serialize(state);
	}

	private LobbyStateMessage DescribeState()
	{
		var seats = new LobbySeat[_seats.Count];
		int index = 0;
		foreach (LobbySeat seat in _seats.Values)
		{
			LobbySeat published = seat;
			seats[index++] = published;
		}

		CopyColorOverlays(out uint[] colorOverlays, out uint[] minimapPlayerColors, out uint[] minimapTeamColors);

		return new LobbyStateMessage
		{
			Seats = seats,
			MapName = _mapName,
			MapVersion = _mapVersion,
			SlotCount = SlotCount,
			OpenSlots = CopyOpenSlots(),
			Factions = Roster?.GetFactionNames() ?? [],
			TeamCount = Roster?.TeamCount ?? LobbyLimits.DefaultTeamCount,
			SpectatorDelay = SpectatorDelay,
			TeamsTogether = Roster?.TeamsTogether ?? false,
			ShroudMode = (int)EffectiveShroudMode,
			JoinCodeRequired = _joinCode.Length > 0,
			PlaytestVoteRequested = PlaytestVoteRequested,
			HostStability = HostStability,
			CountdownActive = _countdownActive,
			CountdownRemainingSeconds = _countdownActive ? Math.Max(0, _lastCountdownSeconds) : 0,
			Settings = DescribeMatchSettings(),
			ColorOverlays = colorOverlays,
			MinimapPlayerColors = minimapPlayerColors,
			MinimapTeamColors = minimapTeamColors,
			ProxyOwners = CopyProxyOwners(),
			Revision = ++_revision
		};
	}

	private bool[] CopyOpenSlots()
	{
		var openSlots = new bool[_openSlots.Length];
		Array.Copy(_openSlots, openSlots, _openSlots.Length);
		return openSlots;
	}

	private LobbyMatchSettingMessage[] DescribeMatchSettings()
	{
		if (_matchSettings.Count == 0) return Array.Empty<LobbyMatchSettingMessage>();

		var settings = new LobbyMatchSettingMessage[_matchSettings.Count];
		int index = 0;
		foreach (LobbyMatchSetting setting in _matchSettings.Values)
		{
			settings[index++] = new LobbyMatchSettingMessage
			{
				SettingId = setting.SettingId,
				Label = setting.Label,
				Tooltip = setting.Tooltip,
				Control = (int)setting.Control,
				Value = setting.Value,
				Minimum = setting.Minimum,
				Maximum = setting.Maximum,
				Options = setting.Options
			};
		}

		return settings;
	}

	public bool SpectatorDelay { get; private set; } = true;

	private void RefreshLinkStatistics(double deltaSeconds)
	{
		_linkStatisticsTimer += Math.Max(0.0, deltaSeconds);
		if (_linkStatisticsTimer < LinkStatisticsIntervalSeconds) return;

		_linkStatisticsTimer = 0.0;
		if (!ApplyLinkStatistics()) return;

		BroadcastState();
	}

	private bool ApplyLinkStatistics()
	{
		bool changed = false;
		int measuredPeers = 0;
		long totalRoundTrip = 0;
		long totalJitter = 0;
		double totalLoss = 0.0;

		foreach (var pair in _seats)
		{
			LobbySeat seat = pair.Value;
			if (seat.IsComputer || seat.IsDisconnected) continue;
			if (seat.PeerId <= 0 || seat.PeerId == _adminPeerId) continue;

			PeerLinkStatistics? statistics = _readPeerLink(seat.PeerId);
			if (statistics == null) continue;

			float packetLossPercent = SmoothPacketLoss(seat.Slot, statistics.Value.PacketLossPercent);

			measuredPeers++;
			totalRoundTrip += statistics.Value.RoundTripMilliseconds;
			totalJitter += statistics.Value.JitterMilliseconds;
			totalLoss += packetLossPercent;

			changed |= PublishSeatLink(seat, statistics.Value.RoundTripMilliseconds, statistics.Value.JitterMilliseconds, packetLossPercent);
		}

		foreach (var pair in _seats)
		{
			LobbySeat seat = pair.Value;
			if (seat.PeerId != _adminPeerId) continue;

			if (measuredPeers == 0)
			{
				changed |= PublishSeatLink(seat, 0, 0, 0f);
				break;
			}

			changed |= PublishSeatLink(seat,
				(int)Math.Round((double)totalRoundTrip / measuredPeers),
				(int)Math.Round((double)totalJitter / measuredPeers),
				(float)(totalLoss / measuredPeers));
			break;
		}

		return changed;
	}

	private float SmoothPacketLoss(int slot, float packetLossPercent)
	{
		if (slot < 0 || slot >= _smoothedPacketLoss.Length) return packetLossPercent;

		if (!_hasSmoothedPacketLoss[slot])
		{
			_smoothedPacketLoss[slot] = packetLossPercent;
			_hasSmoothedPacketLoss[slot] = true;
			return packetLossPercent;
		}

		_smoothedPacketLoss[slot] += (packetLossPercent - _smoothedPacketLoss[slot]) * PacketLossSmoothingFactor;
		return _smoothedPacketLoss[slot];
	}

	private void ResetSmoothedPacketLoss(int slot)
	{
		if (slot < 0 || slot >= _smoothedPacketLoss.Length) return;

		_smoothedPacketLoss[slot] = 0f;
		_hasSmoothedPacketLoss[slot] = false;
	}

	private bool PublishSeatLink(LobbySeat seat, int roundTripMilliseconds, int jitterMilliseconds, float packetLossPercent)
	{
		bool unchanged = seat.LatencyMilliseconds == roundTripMilliseconds
			&& seat.JitterMilliseconds == jitterMilliseconds
			&& MathF.Abs(seat.PacketLossPercent - packetLossPercent) < 0.5f;
		if (unchanged) return false;

		seat.LatencyMilliseconds = roundTripMilliseconds;
		seat.JitterMilliseconds = jitterMilliseconds;
		seat.PacketLossPercent = packetLossPercent;
		_seats[seat.Slot] = seat;
		return true;
	}
}
