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
	private void HandleSnapshotAck(int peerId, ReadOnlySpan<byte> payload)
	{
		ServerSimulation? simulation = _simulation;
		if (simulation == null) return;

		if (_unacknowledgedPublicationsPerPeer.ContainsKey(peerId)) _unacknowledgedPublicationsPerPeer[peerId] = 0;

		SnapshotAck ack;
		try
		{
			ack = MemoryPackSerializer.Deserialize<SnapshotAck>(payload);
		}
		catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException)
		{
			_log.Write($"peer {peerId} sent a snapshot acknowledgement that could not be read: {exception.Message}");
			return;
		}

		if (!_acknowledgedSequencePerPeer.TryGetValue(peerId, out int acknowledgedSequence) || ack.Sequence >= acknowledgedSequence)
		{
			if (ack.Sequence > acknowledgedSequence) _lastAcknowledgedProgressTickPerPeer[peerId] = simulation.TickCount;
			_acknowledgedSequencePerPeer[peerId] = ack.Sequence;
		}

		_roundTripMillisecondsPerPeer[peerId] = Math.Max(0, ack.RoundTripMilliseconds);

		LogAcknowledgedSequence(peerId, ack);

		if (!_firstSnapshotSequencePerPeer.TryGetValue(peerId, out int firstDescribedSequence)) return;

		int describedSequences = ack.Sequence - firstDescribedSequence;
		if (describedSequences <= 0) return;

		int coveredBits = Math.Min(64, describedSequences + 1);
		ulong expected = coveredBits >= 64 ? ulong.MaxValue : (1UL << coveredBits) - 1UL;
		ulong missing = expected & ~ack.AppliedMask;
		if ((ack.AppliedMask & expected) == expected) return;

		int missingCount = 0;
		int missingBits = 0;
		Span<int> missingSequences = stackalloc int[SnapshotFrameRing.Capacity];
		for (int bit = 0; bit < 64; bit++)
		{
			if ((missing & (1UL << bit)) == 0) continue;

			missingBits++;
			if (missingCount < missingSequences.Length) missingSequences[missingCount++] = ack.Sequence - bit;
		}

		long tick = simulation.TickCount;
		int oldestMissingSequence = missingCount > 0 ? missingSequences[missingCount - 1] : 0;

		if (_lastRepairSentTickPerPeer.TryGetValue(peerId, out long lastRepairTick) && tick - lastRepairTick < RepairCooldownTicks) return;

		if (missingBits <= SnapshotFrameRing.Capacity && TryResendMissingDescriptions(peerId, missingSequences.Slice(0, missingCount)))
		{
			RecordRepairSent(peerId, oldestMissingSequence, tick);
			_log.Write($"peer {peerId} is missing {missingBits} description(s); the missing ones are sent again");
			return;
		}

		if (!TryClaimBaselineRequest(peerId, tick)) return;

		LagProbe.Count(LagEvent.AuthorityBaselinesBecauseAcknowledgementMissed);
		simulation.RequestBaseline(peerId);
	}

	private void LogAcknowledgedSequence(int peerId, in SnapshotAck ack)
	{
		if (_lastLoggedAckSequencePerPeer.TryGetValue(peerId, out long lastLogged) && ack.Sequence - lastLogged < AckReportInterval) return;

		_lastLoggedAckSequencePerPeer[peerId] = ack.Sequence;
		_log.Write($"peer {peerId} acknowledged sequence {ack.Sequence} with mask {ack.AppliedMask:x16} across a round trip of {ack.RoundTripMilliseconds} ms");
	}

	private bool IsRefreshDue(int peerId, long tick)
	{
		if (!_acknowledgedSequencePerPeer.ContainsKey(peerId)) return false;

		return _lastAcknowledgedProgressTickPerPeer.TryGetValue(peerId, out long lastProgressTick) && tick - lastProgressTick >= SnapshotRefreshStallTicks;
	}

	private bool ClaimStatementRefresh(int peerId, long tick)
	{
		if (_lastStatementRefreshTickPerPeer.TryGetValue(peerId, out long lastRefreshTick) && tick - lastRefreshTick < StatementRefreshTicks) return false;

		_lastStatementRefreshTickPerPeer[peerId] = tick;
		LagProbe.Count(LagEvent.AuthorityStatementRefreshes);
		return true;
	}

	private bool TryClaimBaselineRequest(int peerId, long tick)
	{
		if (_lastBaselineRequestTickPerPeer.TryGetValue(peerId, out long lastRequestTick) && tick - lastRequestTick < BaselineRequestCooldownTicks) return false;

		_lastBaselineRequestTickPerPeer[peerId] = tick;
		return true;
	}

	private void DropPeerIfItStoppedReading(int peerId, long tick)
	{
		if (!_unacknowledgedPublicationsPerPeer.TryGetValue(peerId, out int unacknowledged)) return;

		if (unacknowledged < 0)
		{
			if (!_seatedAtTickPerPeer.TryGetValue(peerId, out long seatedAtTick)) return;
			if (tick - seatedAtTick < NeverAnsweredGraceTicks) return;

			_log.Write($"peer {peerId} has been described for {NeverAnsweredGraceTicks / MatchTiming.SimulationTickRateHz}s without answering once; it is measured as a peer that is behind");
			_unacknowledgedPublicationsPerPeer[peerId] = 0;
			unacknowledged = 0;
		}

		_unacknowledgedPublicationsPerPeer[peerId] = unacknowledged + 1;

		if (unacknowledged < MaximumUnacknowledgedBeforeDisconnect) return;

		_log.Write($"peer {peerId} has left {unacknowledged} descriptions unanswered; the match drops it");
		_seatedPeers.Remove(peerId);
		_transport.Disconnect(peerId);
	}

	private const long AckReportInterval = 100;

	private const long BaselineRequestCooldownTicks = MatchTiming.BaselineRequestCooldownTicks;

	private const int NeverAnsweredGraceTicks = MatchTiming.SimulationTickRateHz * 45;

	private const int MaximumUnacknowledgedBeforeDisconnect = MatchTiming.SnapshotRateHz * 15;

	private const long RepairCooldownTicks = MatchTiming.SnapshotRepairCooldownTicks;

	private const long StatementRefreshTicks = MatchTiming.SnapshotStatementRefreshTicks;

	private readonly Dictionary<int, long> _lastStatementRefreshTickPerPeer = new();

	private readonly Dictionary<int, long> _lastRepairSentTickPerPeer = new();

	private readonly Dictionary<int, int> _lastRepairFirstSequencePerPeer = new();

	private long _unreliableSnapshotCount;
	private long _reliableSnapshotCount;
	private long _fragmentedSnapshotCount;
}
