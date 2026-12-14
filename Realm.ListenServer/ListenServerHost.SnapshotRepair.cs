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
	private void HandleDescriptionRepeatRequest(int peerId)
	{
		ServerSimulation? simulation = _simulation;
		if (simulation == null) return;

		simulation.RequestDescriptionRepeat(peerId);
		_log.Write($"peer {peerId} could not apply a description; it is told about every unit and text again next tick");
	}

	private void HandleSnapshotRepairRequest(int peerId, ReadOnlySpan<byte> payload)
	{
		ServerSimulation? simulation = _simulation;
		if (simulation == null) return;

		SnapshotRepairRequest request;
		try
		{
			request = MemoryPackSerializer.Deserialize<SnapshotRepairRequest>(payload);
		}
		catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException)
		{
			_log.Write($"peer {peerId} sent a repair request that could not be read: {exception.Message}");
			return;
		}

		if (request.Count <= 0 || request.Count > SnapshotFrameRing.Capacity || request.FirstSequence <= 0) return;

		NoteLostDescriptions(peerId, in request);

		long tick = simulation.TickCount;

		if (IsRepairRepeat(peerId, request.FirstSequence, tick)) return;

		Span<int> missingSequences = stackalloc int[request.Count];
		for (int index = 0; index < missingSequences.Length; index++) missingSequences[index] = request.FirstSequence + index;

		if (TryResendMissingDescriptions(peerId, missingSequences))
		{
			RecordRepairSent(peerId, request.FirstSequence, tick);
			_log.Write($"peer {peerId} asked for {request.Count} description(s) from sequence {request.FirstSequence}; they are sent again");
			return;
		}

		if (!TryClaimBaselineRequest(peerId, tick)) return;

		LagProbe.Count(LagEvent.AuthorityBaselinesBecausePeerAsked);
		simulation.RequestBaseline(peerId);
		_log.Write($"peer {peerId} asked for a run this match no longer holds; it is described from scratch");
	}

	private bool TryResendMissingDescriptions(int peerId, ReadOnlySpan<int> missingSequences)
	{
		if (missingSequences.Length == 0) return false;
		if (!_frameRings.TryGetValue(peerId, out SnapshotFrameRing? ring)) return false;

		for (int index = 0; index < missingSequences.Length; index++)
		{
			if (!ring.TryGet(missingSequences[index], out _)) return false;
		}

		for (int index = 0; index < missingSequences.Length; index++)
		{
			ring.TryGet(missingSequences[index], out byte[] frame);

			_transport.Send(peerId, NetworkFrameKind.Snapshot, frame, FrameDelivery.Reliable);
		}

		LagProbe.Count(LagEvent.AuthorityRepairDescriptionsSent, missingSequences.Length);
		return true;
	}

	private void NoteLostDescriptions(int peerId, in SnapshotRepairRequest request)
	{
		if (request.Reason != SnapshotRepairReason.WireLoss) return;

		ServerSimulation? simulation = _simulation;
		if (simulation == null) return;

		long tick = simulation.TickCount;
		_lastLossNamedTickPerPeer[peerId] = tick;

		if (!_lossWindowStartedTickPerPeer.TryGetValue(peerId, out long windowStarted) || tick - windowStarted > LossyPeerMemoryTicks)
		{
			_lossWindowStartedTickPerPeer[peerId] = tick;
			_descriptionsLostByPeer[peerId] = 0;
		}

		int incidents = _descriptionsLostByPeer[peerId] + 1;
		_descriptionsLostByPeer[peerId] = incidents;
		if (incidents < LossyPeerMinimumLostDescriptions) return;

		_peersThatLoseDescriptions.Add(peerId);
	}

	private bool IsRepairRepeat(int peerId, int firstSequence, long tick)
	{
		if (!_lastRepairSentTickPerPeer.TryGetValue(peerId, out long lastRepairTick)) return false;
		if (!_lastRepairFirstSequencePerPeer.TryGetValue(peerId, out int lastFirstSequence)) return false;
		if (lastFirstSequence != firstSequence) return false;
		return tick - lastRepairTick < RepairCooldownTicks;
	}

	private void RecordRepairSent(int peerId, int firstSequence, long tick)
	{
		_lastRepairSentTickPerPeer[peerId] = tick;
		_lastRepairFirstSequencePerPeer[peerId] = firstSequence;
	}

	private SnapshotFrameRing FrameRingFor(int peerId)
	{
		if (_frameRings.TryGetValue(peerId, out SnapshotFrameRing? ring)) return ring;

		ring = new SnapshotFrameRing(peerId);
		_frameRings[peerId] = ring;
		return ring;
	}
}
