using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using MemoryPack;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Client.Testing;
using Realm.Ecs;
using Realm.Ecs.Components.Core;
using Realm.Shared.Diagnostics;
using Realm.Shared.Network;

namespace Realm.Client.Services;

public class SnapshotApplyService
{
	private const int MaximumQueuedDeltas = 512;

	private const int MaximumBacklogSequences = MatchTiming.SnapshotHistoryDepth;

	private const int MaximumRepairSequences = MatchTiming.SnapshotHistoryDepth;

	private const int RepairRequestIntervalMilliseconds = 120;

	private const int MinimumRepairGraceMilliseconds = 250;

	private const int MaximumRepairGraceMilliseconds = 2400;

	private const int MinimumSilenceMilliseconds = 250;

	private const int MaximumSilenceMilliseconds = 1000;

	private const int SilentWindowsBeforeBaseline = 2;

	private const int MaximumTraceEntries = 4096;

	private readonly List<WorldSnapshot> _queuedDeltas = new();

	private int _queuedDeltaHead;

	private ulong _lastBaselineRequestTime;

	private bool _baselineRequestDeferred;
	private LagEvent? _deferredBaselineReason;

	private ulong _repairDeadlineMilliseconds;
	private ulong _repairHeldSinceMilliseconds;
	private int _repairFirstSequence = -1;
	private int _repairRequestedCount;
	private ulong _lastRepairRequestTime;

	private ulong _lastDescriptionArrivalMilliseconds;
	private long _previousDescriptionTimestamp;
	private ulong _lastSilenceRequestMilliseconds;
	private int _silentWindows;

	private readonly RepairTraceEntry[] _traceEntries = new RepairTraceEntry[MaximumTraceEntries];
	private int _traceCount;
	private ulong _traceStartMilliseconds;

	private enum RepairTraceKind : byte
	{
		Arrived,
		Behind,
		BaseAhead,
		BacklogTooDeep,
		Held,
		RepairRequested,
		RepairSuppressed,
		GraceExpired,
		Cleared,
		BaselineRequested,
		BaselineDeferred,
		BaselineApplied,
		Applied
	}

	private struct RepairTraceEntry
	{
		public ulong Milliseconds;
		public int Sequence;
		public int Detail;
		public RepairTraceKind Kind;
	}

	private const ulong StartupSettleMilliseconds = 2000;

	private ulong _startupSettleDeadlineMilliseconds;

	private bool _startupSettled;

	public void Accept(WorldSnapshot snapshot)
	{
		if (LagProbe.IsEnabled && !_startupSettled && _startupSettleDeadlineMilliseconds != 0 && Time.GetTicksMsec() >= _startupSettleDeadlineMilliseconds)
		{
			_startupSettled = true;
			LagProbe.MarkStartupComplete();
		}

		Trace(RepairTraceKind.Arrived, snapshot.Sequence, snapshot.IsBaseline ? snapshot.BaseSequence : 0);
		_lastDescriptionArrivalMilliseconds = Time.GetTicksMsec();
		_silentWindows = 0;

		if (LagProbe.IsEnabled)
		{
			LagProbe.Count(LagEvent.ClientDescriptionsArrived);
			long arrivalTimestamp = LagProbe.Timestamp();
			if (_previousDescriptionTimestamp != 0L) LagProbe.Add(LagStage.ClientDescriptionIntervalMilliseconds, LagProbe.ElapsedMilliseconds(_previousDescriptionTimestamp));
			_previousDescriptionTimestamp = arrivalTimestamp;
		}

		if (_baselineRequestDeferred) RequestBaseline(_deferredBaselineReason ?? LagEvent.ClientBaselinesBecauseDeferredRetry);

		EcsWorld? world = GameContext.World;
		Entity worldEntity = GameContext.NetworkService.FindWorldEntity();
		if (world == null || worldEntity == Entity.Null || !world.Has<NetworkState>(worldEntity))
		{
			RequestBaseline(LagEvent.ClientBaselinesBecauseNoWorld);
			return;
		}
		world.Get<NetworkState>(worldEntity).LastSnapshotReceivedTime = Time.GetTicksMsec();
		ProcessSnapshot(snapshot);

		Entity currentWorldEntity = GameContext.NetworkService.FindWorldEntity();
		if (currentWorldEntity == Entity.Null || !world.Has<NetworkState>(currentWorldEntity)) return;
		if (!world.Get<NetworkState>(currentWorldEntity).HasReceivedInitialBaseline) RequestBaseline(LagEvent.ClientBaselinesBecauseNoInitialBaseline);
	}



	public void RequestBaseline() => RequestBaseline(LagEvent.ClientBaselinesBecauseSessionAsked);

	private void RequestBaseline(LagEvent reason)
	{
		ulong now = Time.GetTicksMsec();
		if (now - _lastBaselineRequestTime < (ulong)MatchTiming.BaselineRequestCooldownMilliseconds)
		{
			Trace(RepairTraceKind.BaselineDeferred, 0, (int)reason);
			_baselineRequestDeferred = true;
			_deferredBaselineReason = reason;
			return;
		}

		Trace(RepairTraceKind.BaselineRequested, 0, (int)reason);

		_lastBaselineRequestTime = now;
		_baselineRequestDeferred = false;
		_deferredBaselineReason = null;
		LagProbe.Count(reason);
		LagProbe.Count(LagEvent.ClientBaselinesRequested);
		GameContext.Host?.RequestSnapshotBaseline();
	}

	private void ProcessSnapshot(WorldSnapshot snapshot)
	{
		if (MultiplayerSyncDiagnostics.IsRecording) MultiplayerSyncDiagnostics.RecordClientSeenSequence(snapshot.Sequence);
		EcsWorld? world = GameContext.World;
		if (world == null) return;

		Entity worldEntity = GameContext.NetworkService.FindWorldEntity();
		if (worldEntity == Entity.Null || !world.Has<NetworkState>(worldEntity)) return;

		ref var networkState = ref world.Get<NetworkState>(worldEntity);

		if (QueuedDeltaCount > 0 && HasWaitedPastRepairGrace())
		{
			Trace(RepairTraceKind.GraceExpired, snapshot.Sequence, QueuedDeltaCount);
			LagProbe.Count(LagEvent.ClientRepairRunsAbandoned);
			RequestBaseline(LagEvent.ClientBaselinesBecauseRepairGraceExpired);
		}

		if (snapshot.IsBaseline)
		{
			if (snapshot.Sequence <= networkState.LastReceivedBaselineSeq) return;

			if (snapshot.Sequence <= networkState.LastAppliedSnapshotSequence)
			{
				networkState.LastReceivedBaselineSeq = snapshot.Sequence;
				DrainQueuedDeltas(ref networkState);
				return;
			}

			if (!networkState.HasReceivedInitialBaseline) GameContext.SnapshotTimeline.Clear();

			networkState.LastReceivedBaselineSeq = snapshot.Sequence;
			networkState.HasReceivedInitialBaseline = true;
			networkState.LastAppliedSnapshotSequence = snapshot.Sequence;
			while (_queuedDeltaHead < _queuedDeltas.Count && _queuedDeltas[_queuedDeltaHead].Sequence <= snapshot.Sequence) _queuedDeltaHead++;
			CompactQueuedDeltas();
			ForgetRepairRun();
			_appliedSnapshots.Reset();
			Trace(RepairTraceKind.BaselineApplied, snapshot.Sequence, 0);
			GameContext.NetworkService.ApplySnapshotToWorld(snapshot);
			if (LagProbe.IsEnabled && _startupSettleDeadlineMilliseconds == 0) _startupSettleDeadlineMilliseconds = Time.GetTicksMsec() + StartupSettleMilliseconds;

			DrainQueuedDeltas(ref networkState);
			return;
		}

		if (snapshot.Sequence == networkState.LastAppliedSnapshotSequence)
		{
			_appliedSnapshots.MarkApplied(snapshot.Sequence);
			LagProbe.Count(LagEvent.ClientDescriptionRepeatsArrived);
			Trace(RepairTraceKind.Behind, snapshot.Sequence, networkState.LastAppliedSnapshotSequence);
			return;
		}

		if (snapshot.Sequence < networkState.LastAppliedSnapshotSequence)
		{
			_appliedSnapshots.MarkApplied(snapshot.Sequence);
			LagProbe.Count(LagEvent.ClientDescriptionsOvertaken);
			Trace(RepairTraceKind.Behind, snapshot.Sequence, networkState.LastAppliedSnapshotSequence);
			return;
		}

		int sequencesSkipped = snapshot.Sequence - networkState.LastAppliedSnapshotSequence - 1;

		if (sequencesSkipped > 0 && networkState.HasReceivedInitialBaseline && networkState.LastAppliedSnapshotSequence > 0)
		{
			LagProbe.Count(LagEvent.ClientSequenceGaps);
			LagProbe.RecordWorst(LagEvent.ClientWorstSkippedSequences, sequencesSkipped);
		}

		if (sequencesSkipped >= MaximumBacklogSequences && networkState.HasReceivedInitialBaseline)
		{
			Trace(RepairTraceKind.BacklogTooDeep, snapshot.Sequence, sequencesSkipped);
			ClearQueuedDeltas();
			ForgetRepairRun();
			RequestBaseline(LagEvent.ClientBaselinesBecauseBacklogTooDeep);
			return;
		}

		if (!networkState.HasReceivedInitialBaseline || snapshot.BaseSequence > networkState.LastReceivedBaselineSeq)
		{
			Trace(RepairTraceKind.BaseAhead, snapshot.Sequence, snapshot.BaseSequence);
			QueueDelta(snapshot);
			RequestBaseline(LagEvent.ClientBaselinesBecauseBaseAhead);
			return;
		}

		if (sequencesSkipped > 0)
		{
			HoldForRepair(snapshot, networkState.LastAppliedSnapshotSequence + 1, sequencesSkipped);
			return;
		}

		networkState.LastAppliedSnapshotSequence = snapshot.Sequence;
		Trace(RepairTraceKind.Applied, snapshot.Sequence, QueuedDeltaCount);

		if (_repairFirstSequence >= 0 && snapshot.Sequence >= _repairFirstSequence) ForgetRepairRun();

		GameContext.NetworkService.ApplySnapshotToWorld(snapshot);
		DrainQueuedDeltas(ref networkState);
		if (QueuedDeltaCount == 0) ForgetRepairRun();
	}

	public void ObserveDescriptionSilence()
	{
		if (GameContext.Host == null) return;
		if (GameContext.NetworkService == null || GameContext.NetworkService.IsPaused) return;
		if (GameContext.ServerSession is { IsAuthorityHeldForDebug: true }) return;

		int newestSequence = GameContext.SnapshotTimeline.NewestSequence;
		if (newestSequence < 0) return;

		ulong now = Time.GetTicksMsec();
		int silenceMilliseconds = ResolveSilenceMilliseconds();
		if (now - _lastDescriptionArrivalMilliseconds < (ulong)silenceMilliseconds) return;
		if (now - _lastSilenceRequestMilliseconds < (ulong)silenceMilliseconds) return;

		_lastSilenceRequestMilliseconds = now;
		_silentWindows++;

		if (_silentWindows >= SilentWindowsBeforeBaseline)
		{
			_silentWindows = 0;
			RequestBaseline(LagEvent.ClientBaselinesBecauseSilence);
			return;
		}

		LagProbe.Count(LagEvent.ClientRepairsRequested);
		GameContext.Host.RequestSnapshotRepair(newestSequence + 1, 1, SnapshotRepairReason.Silence);
	}

	private static int ResolveSilenceMilliseconds()
	{
		float bufferMilliseconds = GameContext.SnapshotTimeline.DelayMilliseconds;
		float silenceMilliseconds = bufferMilliseconds + MatchTiming.SnapshotIntervalSeconds * 2000f;
		return Math.Clamp((int)MathF.Ceiling(silenceMilliseconds), MinimumSilenceMilliseconds, MaximumSilenceMilliseconds);
	}

	private int QueuedDeltaCount => _queuedDeltas.Count - _queuedDeltaHead;

	public int HeldDescriptionCount => QueuedDeltaCount;

	private int OldestQueuedDeltaSequence() => QueuedDeltaCount > 0 ? _queuedDeltas[_queuedDeltaHead].Sequence : -1;

	private void ClearQueuedDeltas()
	{
		if (QueuedDeltaCount > 0) Trace(RepairTraceKind.Cleared, OldestQueuedDeltaSequence(), QueuedDeltaCount);
		if (LagProbe.IsEnabled && QueuedDeltaCount > 0) LagProbe.Count(LagEvent.ClientQueuedDescriptionsCleared, QueuedDeltaCount);

		_queuedDeltas.Clear();
		_queuedDeltaHead = 0;
	}

	private void CompactQueuedDeltas()
	{
		if (_queuedDeltaHead == 0) return;

		_queuedDeltas.RemoveRange(0, _queuedDeltaHead);
		_queuedDeltaHead = 0;
	}

	private void DrainQueuedDeltas(ref NetworkState networkState)
	{
		if (QueuedDeltaCount > 0
		    && _queuedDeltas[^1].Sequence - networkState.LastAppliedSnapshotSequence > MaximumBacklogSequences)
		{
			ClearQueuedDeltas();
			RequestBaseline(LagEvent.ClientBaselinesBecauseQueuedRunOverflow);
			return;
		}

		while (_queuedDeltaHead < _queuedDeltas.Count)
		{
			WorldSnapshot nextDelta = _queuedDeltas[_queuedDeltaHead];
			if (nextDelta.BaseSequence > networkState.LastReceivedBaselineSeq) break;

			if (nextDelta.Sequence <= networkState.LastAppliedSnapshotSequence)
			{
				_queuedDeltaHead++;
				continue;
			}

			if (nextDelta.Sequence != networkState.LastAppliedSnapshotSequence + 1) break;

			_queuedDeltaHead++;
			networkState.LastAppliedSnapshotSequence = nextDelta.Sequence;
			LagProbe.Count(LagEvent.ClientDeltasAppliedFromBacklog);
			GameContext.NetworkService.ApplySnapshotToWorld(nextDelta);
		}

		CompactQueuedDeltas();
	}

	private AppliedSequenceWindow _appliedSnapshots;
	private int _lastAcknowledgedSequence = -1;

	private const int AcknowledgementIntervalSequences = 2;

	public void Acknowledge(int sequence)
	{
		if (GameContext.Host == null) return;

		bool reportMissing = MultiplayerSyncDiagnostics.ConsumeSnapshotDiscardRequest();
		if (reportMissing) MultiplayerSyncDiagnostics.RecordDiscardedSnapshotSequence(sequence);

		if (reportMissing) _appliedSnapshots.Advance(sequence);
		else _appliedSnapshots.MarkApplied(sequence);
		if (_appliedSnapshots.Highest < 0) return;

		int highest = _appliedSnapshots.Highest;
		if (!reportMissing && highest - _lastAcknowledgedSequence < AcknowledgementIntervalSequences) return;

		_lastAcknowledgedSequence = highest;
		GameContext.Host.SendSnapshotAck(highest, _appliedSnapshots.BuildMask());
	}

	private void HoldForRepair(WorldSnapshot snapshot, int firstMissingSequence, int missingCount)
	{
		QueueDelta(snapshot);
		Trace(RepairTraceKind.Held, firstMissingSequence, missingCount);

		int oldestHeldSequence = OldestQueuedDeltaSequence();
		if (oldestHeldSequence > 0 && oldestHeldSequence - firstMissingSequence < missingCount)
		{
			missingCount = Math.Max(1, oldestHeldSequence - firstMissingSequence);
		}

		ulong now = Time.GetTicksMsec();

		if (missingCount > MaximumRepairSequences && _repairFirstSequence != firstMissingSequence)
		{
			Trace(RepairTraceKind.RepairSuppressed, firstMissingSequence, missingCount);
			RequestBaseline(LagEvent.ClientBaselinesBecauseRepairRunTooWide);
			return;
		}

		if (_repairFirstSequence >= 0
		    && firstMissingSequence > _repairFirstSequence
		    && firstMissingSequence < _repairFirstSequence + _repairRequestedCount
		    && now < _repairDeadlineMilliseconds)
		{
			Trace(RepairTraceKind.RepairSuppressed, firstMissingSequence, missingCount);
			return;
		}

		if (_repairFirstSequence == firstMissingSequence && now - _lastRepairRequestTime < (ulong)RepairRequestIntervalMilliseconds)
		{
			Trace(RepairTraceKind.RepairSuppressed, firstMissingSequence, missingCount);
			return;
		}

		_repairFirstSequence = firstMissingSequence;
		_repairRequestedCount = missingCount;
		_lastRepairRequestTime = now;

		if (_repairHeldSinceMilliseconds == 0) _repairHeldSinceMilliseconds = now;
		ulong journeyDeadline = now + ResolveRepairGraceMilliseconds();
		ulong holdDeadline = _repairHeldSinceMilliseconds + (ulong)MaximumRepairGraceMilliseconds;
		_repairDeadlineMilliseconds = Math.Min(journeyDeadline, holdDeadline);
		Trace(RepairTraceKind.RepairRequested, firstMissingSequence, missingCount);
		LagProbe.Count(LagEvent.ClientRepairsRequested);
		LagProbe.Count(LagEvent.ClientDeltasHeldForRepair, QueuedDeltaCount);
		GameContext.Host?.RequestSnapshotRepair(firstMissingSequence, missingCount, SnapshotRepairReason.WireLoss);
	}

	private static ulong ResolveRepairGraceMilliseconds()
	{
		NetworkLatencyService? latency = GameContext.Host != null ? GameContext.NetworkLatencyService : null;
		if (latency == null || !latency.HasSample) return MinimumRepairGraceMilliseconds;

		float graceMilliseconds = MatchTiming.SnapshotRepairCooldownMilliseconds
		                          + latency.SmoothedRoundTripMilliseconds * 2f
		                          + MatchTiming.SnapshotIntervalSeconds * 1000f;
		return (ulong)Math.Clamp(graceMilliseconds, MinimumRepairGraceMilliseconds, MaximumRepairGraceMilliseconds);
	}

	private bool HasWaitedPastRepairGrace()
	{
		if (_repairDeadlineMilliseconds == 0) return false;
		if (Time.GetTicksMsec() < _repairDeadlineMilliseconds) return false;

		ForgetRepairRun();
		return true;
	}

	private void ForgetRepairRun()
	{
		_repairDeadlineMilliseconds = 0;
		_repairHeldSinceMilliseconds = 0;
		_repairFirstSequence = -1;
		_repairRequestedCount = 0;
	}

	private void QueueDelta(WorldSnapshot snapshot)
	{
		if (QueuedDeltaCount >= MaximumQueuedDeltas)
		{
			_queuedDeltaHead++;
			if (_queuedDeltaHead >= MaximumQueuedDeltas) CompactQueuedDeltas();
		}

		int insertIndex = _queuedDeltas.Count;
		while (insertIndex > _queuedDeltaHead && _queuedDeltas[insertIndex - 1].Sequence > snapshot.Sequence) insertIndex--;
		_queuedDeltas.Insert(insertIndex, snapshot);
	}

	private void Trace(RepairTraceKind kind, int sequence, int detail)
	{
		if (!MultiplayerSyncDiagnostics.IsRecording) return;
		if (_traceCount >= _traceEntries.Length) return;

		ulong now = Time.GetTicksMsec();
		if (_traceStartMilliseconds == 0) _traceStartMilliseconds = now;
		_traceEntries[_traceCount++] = new RepairTraceEntry
		{
			Milliseconds = now - _traceStartMilliseconds,
			Sequence = sequence,
			Detail = detail,
			Kind = kind
		};
	}

	public void WriteRepairTrace(TextWriter writer)
	{
		writer.WriteLine("milliseconds kind sequence detail");
		for (int index = 0; index < _traceCount; index++)
		{
			RepairTraceEntry entry = _traceEntries[index];
			writer.WriteLine(FormattableString.Invariant($"{entry.Milliseconds} {entry.Kind} {entry.Sequence} {entry.Detail}"));
		}
	}

	public void Clear()
	{
		_traceCount = 0;
		_traceStartMilliseconds = 0;
		ClearQueuedDeltas();
		_appliedSnapshots.Reset();
		_lastAcknowledgedSequence = -1;
		_lastBaselineRequestTime = 0;
		_baselineRequestDeferred = false;
		_deferredBaselineReason = null;
		_lastRepairRequestTime = 0;
		_lastDescriptionArrivalMilliseconds = 0;
		_previousDescriptionTimestamp = 0L;
		_lastSilenceRequestMilliseconds = 0;
		_silentWindows = 0;
		ForgetRepairRun();
	}
}
