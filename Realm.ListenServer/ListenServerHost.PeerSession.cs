using System.Buffers;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using MemoryPack;
using Realm.Ecs;
using Realm.Ecs.Replication;
using Realm.Ecs.Services;
using Realm.Shared;
using Realm.Shared.Diagnostics;
using Realm.Shared.Maps;
using Realm.Shared.Network;
using Realm.Shared.Simulation;

namespace Realm.ListenServer;

public partial class ListenServerHost
	{
	public void OnPeerConnected(int peerId)
	{
		_connectedPeers.Add(peerId);
		_log.Write($"peer {peerId} connected");

		string challenge = RealmProtocol.CreateChallenge();
		_pendingChallenges[peerId] = challenge;
		_transport.Send(peerId, NetworkFrameKind.HandshakeChallenge, MemoryPackSerializer.Serialize(new HandshakeChallenge { Nonce = challenge }));
	}

	public void OnPeerDisconnected(int peerId, string reason)
	{
		_connectedPeers.Remove(peerId);

		if (_lobby != null && _simulation == null)
		{
			_log.Write($"peer {peerId} left the lobby: {reason}");
			_lobby.OnPeerDisconnected(peerId);
			ForgetPeerBookkeeping(peerId);
			return;
		}

		bool wasSeated = _seatedPeers.Remove(peerId);
		_log.Write(wasSeated ? $"peer {peerId} left: {reason}" : $"peer {peerId} dropped before it was seated: {reason}");

		_simulation?.ForgetPeer(peerId);
		ForgetPeerBookkeeping(peerId);

		if (!wasSeated || !_paused || _seatedPeers.Count == 0) return;
		if (_pausedByPlayerSlot < 0) return;

		foreach (int seatedPlayerSlot in _seatedPeers.Values)
		{
			if (seatedPlayerSlot == _pausedByPlayerSlot) return;
		}

		ResumeMatch("the player who paused the match left, so the match resumes");
	}

	private bool TryReclaimSteamIdSlot(ServerSimulation simulation, int peerId, ulong steamId, out int playerSlot, out int team)
	{
		playerSlot = 0;
		team = 0;

		if (steamId == 0) return false;
		if (!_steamIdSlots.TryGetValue(steamId, out playerSlot)) return false;

		if (!simulation.SeatPeerAtSlot(peerId, playerSlot))
		{
			playerSlot = 0;
			return false;
		}

		team = simulation.ReadTeam(playerSlot);
		_log.Write($"peer {peerId} took back player slot {playerSlot} with the Steam identity it was seated with");
		return true;
	}

	private void BeginSeatedPeerBookkeeping(int peerId, int playerSlot, long tick)
	{
		_seatedPeers[peerId] = playerSlot;
		_seatedAtTickPerPeer[peerId] = tick;
		_unacknowledgedPublicationsPerPeer[peerId] = -1;
		_acknowledgedSequencePerPeer.Remove(peerId);
		_roundTripMillisecondsPerPeer.Remove(peerId);
		_firstSnapshotSequencePerPeer.Remove(peerId);
		_lastLoggedAckSequencePerPeer.Remove(peerId);
		_lastBaselineRequestTickPerPeer.Remove(peerId);
		_lastAcknowledgedProgressTickPerPeer[peerId] = tick;
		_lastRepairSentTickPerPeer.Remove(peerId);
		_lastRepairFirstSequencePerPeer.Remove(peerId);
		_obstacleSignaturePerPeer.Remove(peerId);

		_peersThatLoseDescriptions.Remove(peerId);
		_descriptionsLostByPeer.Remove(peerId);
		_lossWindowStartedTickPerPeer.Remove(peerId);
		_lastLossNamedTickPerPeer.Remove(peerId);
	}

	private void ForgetPeerBookkeeping(int peerId)
	{
		_pendingChallenges.Remove(peerId);
		_lastLoggedAckSequencePerPeer.Remove(peerId);
		_firstSnapshotSequencePerPeer.Remove(peerId);
		_lastBaselineRequestTickPerPeer.Remove(peerId);
		_lastAcknowledgedProgressTickPerPeer.Remove(peerId);
		_unacknowledgedPublicationsPerPeer.Remove(peerId);
		_acknowledgedSequencePerPeer.Remove(peerId);
		_roundTripMillisecondsPerPeer.Remove(peerId);
		_seatedAtTickPerPeer.Remove(peerId);
		_lastRepairSentTickPerPeer.Remove(peerId);
		_lastRepairFirstSequencePerPeer.Remove(peerId);
		_obstacleSignaturePerPeer.Remove(peerId);
		_commandsThisTick.Remove(peerId);
		_peerLanguages.Remove(peerId);

		_frameRings.Remove(peerId);
		_peersThatLoseDescriptions.Remove(peerId);
		_descriptionsLostByPeer.Remove(peerId);
		_lossWindowStartedTickPerPeer.Remove(peerId);
		_lastLossNamedTickPerPeer.Remove(peerId);
	}
}
