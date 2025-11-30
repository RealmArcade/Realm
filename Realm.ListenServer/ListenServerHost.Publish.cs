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
	private const int WarmFramingUnitCount = 32;

	private void PublishTick(int sequence)
	{
		ServerSimulation? simulation = _simulation;
		if (simulation == null) return;

		if (_startupSettlesAtSequence > 0 && sequence >= _startupSettlesAtSequence)
		{
			_startupSettlesAtSequence = 0;
			LagProbe.MarkStartupComplete();
		}

		long publishStarted = LagProbe.IsEnabled ? LagProbe.Timestamp() : 0L;

		long recordStarted = LagProbe.IsEnabled ? LagProbe.Timestamp() : 0L;
		_syncRecorder?.BeginSequence(sequence, simulation.TickCount);
		if (recordStarted != 0L) LagProbe.Add(LagStage.AuthorityRecordMilliseconds, LagProbe.ElapsedMilliseconds(recordStarted));

		long presentationStarted = LagProbe.IsEnabled ? LagProbe.Timestamp() : 0L;
		ReadOnlySpan<ServerPresentationEvent> presentation = simulation.CollectPresentation();
		if (presentationStarted != 0L) LagProbe.Add(LagStage.AuthorityPresentationMilliseconds, LagProbe.ElapsedMilliseconds(presentationStarted));
		if (_seatedPeers.Count == 0)
		{
			recordStarted = LagProbe.IsEnabled ? LagProbe.Timestamp() : 0L;
			_syncRecorder?.EndSequence();
			if (recordStarted != 0L) LagProbe.Add(LagStage.AuthorityRecordMilliseconds, LagProbe.ElapsedMilliseconds(recordStarted));
			return;
		}

		long prepareStarted = LagProbe.IsEnabled ? LagProbe.Timestamp() : 0L;
		int peerCount = CopySeatedPeerIds();
		_trafficRecorder?.BeginSequence(sequence);
		for (int index = 0; index < peerCount; index++)
		{
			int seatedPeerId = _seatedPeerIds[index];
			bool resyncRequested = simulation.ConsumeBaselineRequest(seatedPeerId);
			bool repeatRequested = !resyncRequested && simulation.ConsumeDescriptionRepeatRequest(seatedPeerId);
			bool refreshRequested = !resyncRequested
				&& IsRefreshDue(seatedPeerId, simulation.TickCount)
				&& TryClaimBaselineRequest(seatedPeerId, simulation.TickCount);
			bool statementRefreshRequested = ClaimStatementRefresh(seatedPeerId, simulation.TickCount);
			_pendingStatementRefresh[index] = statementRefreshRequested;
			_pendingBaselineRequests[index] = resyncRequested || refreshRequested;
			_pendingDescribeInFull[index] = _pendingBaselineRequests[index] || repeatRequested || statementRefreshRequested;
			_pendingBaselineReasons[index] = resyncRequested
				? SnapshotBaselineReason.Resync
				: refreshRequested ? SnapshotBaselineReason.Safety : SnapshotBaselineReason.None;
			_pendingSkippedPeers[index] = false;
			DropPeerIfItStoppedReading(seatedPeerId, simulation.TickCount);

			if (repeatRequested) simulation.ResetPeerDescription(seatedPeerId);
		}

		if (prepareStarted != 0L) LagProbe.Add(LagStage.AuthorityPrepareBookkeepingMilliseconds, LagProbe.ElapsedMilliseconds(prepareStarted));

		long boardStarted = LagProbe.IsEnabled ? LagProbe.Timestamp() : 0L;
		simulation.PreparePeerDescriptions(sequence);
		if (boardStarted != 0L) LagProbe.Add(LagStage.AuthorityPrepareBoardMilliseconds, LagProbe.ElapsedMilliseconds(boardStarted));

		long abilitiesStarted = LagProbe.IsEnabled ? LagProbe.Timestamp() : 0L;
		int laneCount = Math.Min(peerCount, simulation.SnapshotWorkerCount);
		simulation.PrepareAbilityBookkeeping();
		if (abilitiesStarted != 0L) LagProbe.Add(LagStage.AuthorityPrepareAbilityBookkeepingMilliseconds, LagProbe.ElapsedMilliseconds(abilitiesStarted));

		long peerAbilitiesStarted = LagProbe.IsEnabled ? LagProbe.Timestamp() : 0L;
		simulation.PrepareAbilityDeltas(_seatedPeerIds.AsSpan(0, peerCount), _pendingDescribeInFull.AsSpan(0, peerCount), _pendingSkippedPeers.AsSpan(0, peerCount));
		if (peerAbilitiesStarted != 0L) LagProbe.Add(LagStage.AuthorityPrepareAbilitiesMilliseconds, LagProbe.ElapsedMilliseconds(peerAbilitiesStarted));

		_publishSequence = sequence;

		for (int peerIndex = 0; peerIndex < peerCount; peerIndex++) _publishedFrames[peerIndex] = null!;
		if (prepareStarted != 0L) LagProbe.Add(LagStage.AuthorityPrepareMilliseconds, LagProbe.ElapsedMilliseconds(prepareStarted));

		bool everyLaneDescribedItsPeers = true;

		if (laneCount == 1)
		{
			for (int peerIndex = 0; peerIndex < peerCount; peerIndex++) DescribeAndFrameOnePeer(peerIndex, 0);
		}
		else
		{
			_publishPeerCount = peerCount;
			_publishLaneCount = laneCount;
			_describeOneLane ??= DescribeOneLane;

			if (_publishLaneWorkers == null)
			{
				_publishLaneWorkers = new PublishLaneWorkers(simulation.SnapshotWorkerCount, "Realm publish lane");
				_publishLaneWorkers.Report = _log.Write;
			}

			EcsWorld world = simulation.Map.World;
			world.EnterWorkerLease();
			try
			{
				everyLaneDescribedItsPeers = _publishLaneWorkers.DescribeInParallel(laneCount, _describeOneLane);
			}
			finally
			{
				world.ExitWorkerLease();
			}
		}

		if (!everyLaneDescribedItsPeers) OweBaselinesForPeersLaneFailureLeftUndescribed(peerCount);

		for (int index = 0; index < peerCount; index++) SendPublishedSnapshot(index);

		recordStarted = LagProbe.IsEnabled ? LagProbe.Timestamp() : 0L;
		_syncRecorder?.EndSequence();
		if (recordStarted != 0L) LagProbe.Add(LagStage.AuthorityRecordMilliseconds, LagProbe.ElapsedMilliseconds(recordStarted));

		if (_trafficRecorder != null && sequence % TrafficReportIntervalSequences == 0) QueueTrafficReport();

		if (presentation.Length > 0) SendPresentation(peerCount, presentation);

		if (publishStarted != 0L)
		{
			LagProbe.Add(LagStage.AuthorityPublishMilliseconds, LagProbe.ElapsedMilliseconds(publishStarted));
			ObserveSequencesPerSecond(sequence);
		}
	}

	private void WarmSnapshotFraming()
	{
		WorldSnapshot warm = default;
		warm.ResetForDescription(0, true, 0);
		for (int index = 0; index < WarmFramingUnitCount; index++)
		{
			warm.Units.Add(new UnitSnapshot
			{
				EntityId = index + 1,
				UnitId = "warm",
				OwnerPlayerEntityId = index + 1,
				OwnerPlayerIndex = 0,
				Position = new NetworkVector3(index, 0f, 0f),
				RotationY = 0f,
				CurrentHp = 1f,
				MaxHp = 1f
			});
		}

		ArrayBufferWriter<byte> serialized = _serializationWriters[0];
		serialized.ResetWrittenCount();
		MemoryPackSerializer.Serialize(serialized, warm);

		for (int lane = 0; lane < _publishCompressors.Length; lane++)
		{
			SnapshotCompressor compressor = _publishCompressors[lane] ??= new SnapshotCompressor();
			compressor.EncodeDelta(serialized.WrittenSpan);
			compressor.EncodeBaseline(serialized.WrittenSpan);
		}

		serialized.ResetWrittenCount();
	}

	private double _sequencesPerSecondStartedSeconds;
	private int _sequencesPerSecondFirstSequence = -1;

	private void ObserveSequencesPerSecond(int sequence)
	{
		double seconds = _startClock.Elapsed.TotalSeconds;
		if (_sequencesPerSecondFirstSequence < 0)
		{
			_sequencesPerSecondFirstSequence = sequence;
			_sequencesPerSecondStartedSeconds = seconds;
			return;
		}

		double elapsed = seconds - _sequencesPerSecondStartedSeconds;
		if (elapsed < 1d) return;

		LagProbe.ObserveGauge(LagGauge.AuthoritySequencesPerSecond, (sequence - _sequencesPerSecondFirstSequence) / elapsed, seconds);
	}

	private void OweBaselinesForPeersLaneFailureLeftUndescribed(int peerCount)
	{
		ServerSimulation? simulation = _simulation;
		if (simulation == null) return;

		for (int index = 0; index < peerCount; index++)
		{
			if (_publishedFrames[index] != null) continue;

			int undescribedPeerId = _seatedPeerIds[index];
			_log.Write($"peer {undescribedPeerId} was not described this tick because a publish lane failed; it is described from scratch next tick");
			LagProbe.Count(LagEvent.AuthorityBaselinesBecausePeerWasUndescribed);
			simulation.RequestBaseline(undescribedPeerId);
		}
	}

	private void DescribeOneLane(int laneIndex)
	{
		for (int peerIndex = laneIndex; peerIndex < _publishPeerCount; peerIndex += _publishLaneCount)
		{
			DescribeAndFrameOnePeer(peerIndex, laneIndex);
		}
	}

	private void DescribeAndFrameOnePeer(int index, int laneIndex)
	{
		ServerSimulation simulation = _simulation!;
		int peerId = _seatedPeerIds[index];

		if (_pendingSkippedPeers[index])
		{
			_publishedFrames[index] = null!;
			return;
		}

		long describeStarted = LagProbe.IsEnabled ? LagProbe.Timestamp() : 0L;
		simulation.BuildSnapshotForPeerInto(ref _publishedSnapshots[index], peerId, _publishSequence, _pendingBaselineRequests[index], laneIndex, index, _pendingStatementRefresh[index]);
		if (describeStarted != 0L) LagProbe.Add(LagStage.AuthorityDescribeMilliseconds, LagProbe.ElapsedMilliseconds(describeStarted));
		WorldSnapshot snapshot = _publishedSnapshots[index];

		long framingStarted = System.Diagnostics.Stopwatch.GetTimestamp();
		ArrayBufferWriter<byte> serialized = _serializationWriters[index];
		serialized.ResetWrittenCount();
		MemoryPackSerializer.Serialize(serialized, snapshot);
		long packingFinished = System.Diagnostics.Stopwatch.GetTimestamp();
		SnapshotCompressor compressor = _publishCompressors[laneIndex] ??= new SnapshotCompressor();
		_publishedFrames[index] = snapshot.IsBaseline
			? compressor.EncodeBaseline(serialized.WrittenSpan)
			: compressor.EncodeDelta(serialized.WrittenSpan);
		long encodingFinished = System.Diagnostics.Stopwatch.GetTimestamp();
		_publishedSerializedBytes[index] = serialized.WrittenCount;
		_publishedFramingMilliseconds[index] = (encodingFinished - framingStarted) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
		LagProbe.Add(LagStage.AuthoritySerializeMilliseconds, _publishedFramingMilliseconds[index]);

		if (LagProbe.IsEnabled)
		{
			LagProbe.Add(LagStage.AuthorityPackMilliseconds, (packingFinished - framingStarted) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
			LagProbe.Add(LagStage.AuthorityCompressMilliseconds, (encodingFinished - packingFinished) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
		}
	}

	private void SendPublishedSnapshot(int index)
	{
		ServerSimulation? simulation = _simulation;
		if (simulation == null) return;

		int peerId = _seatedPeerIds[index];
		if (_publishedFrames[index] == null)
		{
			LagProbe.Count(LagEvent.AuthorityPeerToldNothing);
			return;
		}

		WorldSnapshot snapshot = _publishedSnapshots[index];

		if (!snapshot.IsBaseline
		    && _publishedFrames[index].Length > SnapshotFragment.MaximumDatagramBytes
		    && SnapshotFragment.CountFor(_publishedFrames[index].Length) > SnapshotFragment.MaximumFragmentsPerDescription)
		{
			_log.Write($"peer {peerId} would be described in more than the {SnapshotFragment.MaximumFragmentsPerDescription} pieces a screen can reassemble ({_publishedFrames[index].Length} bytes, {SnapshotFragment.MaximumReassembledBytes} is the widest); it is described from scratch instead");
			_publishedFrames[index] = null!;
			LagProbe.Count(LagEvent.AuthorityBaselinesBecauseDescriptionTooWide);
			simulation.RequestBaseline(peerId);
			return;
		}

		bool isFirstFrameForPeer = !_firstSnapshotSequencePerPeer.ContainsKey(peerId);

		_syncRecorder?.AddPeerSnapshot(peerId, in snapshot);

		SnapshotBaselineReason reason = !snapshot.IsBaseline
			? SnapshotBaselineReason.None
			: isFirstFrameForPeer ? SnapshotBaselineReason.Initial : _pendingBaselineReasons[index];

		if (LagProbe.IsEnabled)
		{
			if (!snapshot.IsBaseline)
			{
				LagProbe.Count(LagEvent.AuthorityDeltaPublished);
			}
			else
			{
				LagProbe.Count(LagEvent.AuthorityBaselinesPublished);
				if (reason == SnapshotBaselineReason.Safety) LagProbe.Count(LagEvent.AuthorityBaselinesBecausePeerBehind);
				else if (reason != SnapshotBaselineReason.Initial) LagProbe.Count(LagEvent.AuthorityBaselinesBecausePeerAsked);
			}
		}

		if (_trafficRecorder != null)
		{
			_trafficRecorder.RecordFrame(
				peerId,
				_publishSequence,
				_publishedSerializedBytes[index],
				_publishedFrames[index]?.Length ?? 0,
				snapshot.IsBaseline,
				reason,
				_publishedFramingMilliseconds[index],
				simulation.TickCount,
				System.Diagnostics.Stopwatch.GetTimestamp());
		}

		bool carriedUnreliably = !snapshot.IsBaseline;
		long sendStarted = LagProbe.IsEnabled ? LagProbe.Timestamp() : 0L;

		if (!snapshot.IsBaseline && _peersThatLoseDescriptions.Contains(peerId))
		{
			if (!_lastLossNamedTickPerPeer.TryGetValue(peerId, out long lastLossTick)
			    || simulation.TickCount - lastLossTick > LossyPeerMemoryTicks)
			{
				_peersThatLoseDescriptions.Remove(peerId);
				_descriptionsLostByPeer.Remove(peerId);
				_lossWindowStartedTickPerPeer.Remove(peerId);
				_lastLossNamedTickPerPeer.Remove(peerId);
			}

			if (_peersThatLoseDescriptions.Contains(peerId)
			    && _publishSequence > 1
			    && FrameRingFor(peerId).TryGet(_publishSequence - 1, out byte[] previousFrame)
			    && previousFrame != null
			    && previousFrame.Length <= SnapshotFragment.MaximumDatagramBytes)
			{
				_transport.Send(peerId, NetworkFrameKind.Snapshot, previousFrame, FrameDelivery.UnreliableOrdered);
				LagProbe.Count(LagEvent.AuthorityDuplicatedDescriptions);
			}
		}

		if (snapshot.IsBaseline)
		{
			if (_startupSettlesAtSequence == 0) _startupSettlesAtSequence = _publishSequence + MatchTiming.SimulationTickRateHz * 2;
			_transport.Send(peerId, NetworkFrameKind.Snapshot, _publishedFrames[index]);
		}
		else if (_publishedFrames[index].Length <= SnapshotFragment.MaximumDatagramBytes)
		{
			_transport.Send(peerId, NetworkFrameKind.Snapshot, _publishedFrames[index], FrameDelivery.UnreliableOrdered);
		}
		else
		{
			SnapshotFragmentBuffer fragments = _fragmentBuffers[index];
			fragments.Split(_publishedFrames[index], _publishSequence);
			ReadOnlySpan<byte[]> datagrams = fragments.Datagrams;
			for (int datagramIndex = 0; datagramIndex < datagrams.Length; datagramIndex++)
			{
				_transport.Send(peerId, NetworkFrameKind.Snapshot, datagrams[datagramIndex], FrameDelivery.UnreliableOrdered);
			}

			_fragmentedSnapshotCount++;
			LagProbe.Count(LagEvent.AuthorityFragmentedDescriptions);
		}

		if (sendStarted != 0L) LagProbe.Add(LagStage.AuthoritySendMilliseconds, LagProbe.ElapsedMilliseconds(sendStarted));
		if (carriedUnreliably) _unreliableSnapshotCount++;
		else _reliableSnapshotCount++;

		FrameRingFor(peerId).Add(_publishSequence, _publishedFrames[index]);

		if (snapshot.IsBaseline || !_firstSnapshotSequencePerPeer.ContainsKey(peerId)) _firstSnapshotSequencePerPeer[peerId] = _publishSequence;

		if (!snapshot.IsBaseline || !isFirstFrameForPeer || !_seatedPeers.TryGetValue(peerId, out int playerSlot)) return;

		ServerPresentationEvent[] description = simulation.DescribePresentationStateFor(playerSlot);
		if (description.Length > 0) SendPresentationToPeer(peerId, description);
	}
}
