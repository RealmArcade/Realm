using System;
using System.Numerics;
using Realm.Ecs;
using Realm.Shared.Diagnostics;
using Realm.Shared.Network;

namespace Realm.Client.Services;

public class SnapshotTimeline
{
	public const int SamplesPerUnit = MaximumDelaySequences + 3;

	public const int MinimumDelaySequences = 2;

	public const int MaximumDelaySequences = MatchTiming.SnapshotHistoryDepth;

	private const int InitialCeilingSequences = 8;

	private const float DelayEvaluationSeconds = 1f;

	private const float ResynchronizeSequences = MaximumDelaySequences;

	private const int MaximumDeepenPerWindow = 8;

	private const float MaximumRateCorrection = 0.15f;

	private const float CatchUpSeconds = 0.5f;

	private const float MaximumCatchUpRateCorrection = 0.6f;

	private const float WidestCatchUpDeficitSequences = MaximumCatchUpRateCorrection * MatchTiming.SnapshotRateHz * CatchUpSeconds;

	private const float StallFrameSeconds = 4f * MatchTiming.SnapshotIntervalSeconds;

	private const float StallPendingSeconds = 2f;

	private const float RateCorrectionGain = 0.25f;

	private const int ShallowConfirmWindows = 1;

	private const float ShallowSurplusFraction = 0.5f;

	private const int MaximumShallowPerWindow = 2;

	public const float MaximumExtrapolationSequences = 1f;

	public const float ExtrapolationLeadSequences = 1f;

	private const float LeadRampSeconds = 0.2f;

	private const float DefaultFrameDeltaSeconds = 1f / 60f;

	private const float ArrivalBurstFraction = 0.5f;

	public const float MaximumExtrapolationMeters = 0.75f;

	private const int MaximumCatchUpDrainSequences = 8;

	private const float CatchUpDrainRateCorrection = 0.34f;

	private const float MaximumReleaseMetersPerSecond = 8f;

	private const float MaximumVisibleStepMeters = 0.75f;

	private readonly Vector3[] _positions = new Vector3[EcsWorld.MAX_ENTITIES * SamplesPerUnit];
	private readonly float[] _rotations = new float[EcsWorld.MAX_ENTITIES * SamplesPerUnit];
	private readonly int[] _sequences = new int[EcsWorld.MAX_ENTITIES * SamplesPerUnit];
	private readonly int[] _counts = new int[EcsWorld.MAX_ENTITIES];
	private readonly int[] _heads = new int[EcsWorld.MAX_ENTITIES];
	private readonly float[] _leads = new float[EcsWorld.MAX_ENTITIES];
	private readonly Vector3[] _drawnPositions = new Vector3[EcsWorld.MAX_ENTITIES];
	private readonly bool[] _hasDrawnPosition = new bool[EcsWorld.MAX_ENTITIES];
	private readonly int[] _orderConfirmedFrom = new int[EcsWorld.MAX_ENTITIES];
	private readonly int[] _orderClearedAt = new int[EcsWorld.MAX_ENTITIES];

	private float _frameDeltaSeconds = DefaultFrameDeltaSeconds;

	private double _timelineSeconds;
	private double _lastArrivalTimelineSeconds;

	private float _cursor = -1f;
	private float _evaluationSeconds;
	private int _cleanWindowsInARow;
	private float _shallowestSurplusInWindow = float.MaxValue;
	private int _starvationsSinceArrival;
	private int _lateStarvationsInWindow;
	private int _largestStallGapInWindow;
	private double _starvationStartedSeconds;
	private bool _starvationMeasured;
	private int _delaySequences = MinimumDelaySequences;

	private int _delayTargetSequences = MinimumDelaySequences;

	private int _delayFloorSequences = MinimumDelaySequences;
	private int _delayCeilingSequences = InitialCeilingSequences;
	private bool _isStarved;
	private bool _debuggerHold;

	private double _stalledAtSeconds;

	private double _starvationStillSeconds;

	public SnapshotTimeline()
	{
		Array.Fill(_sequences, -1);
		Array.Fill(_orderConfirmedFrom, -1);
		Array.Fill(_orderClearedAt, int.MaxValue);
	}

	public float CursorSequence => _cursor;

	public int NewestSequence { get; private set; } = -1;

	public int DelaySequences => _delaySequences;

	public float DelayMilliseconds => _delaySequences * MatchTiming.SnapshotIntervalSeconds * 1000f;

	public int DelayFloorSequences => _delayFloorSequences;

	public int DelayCeilingSequences => _delayCeilingSequences;

	public float LastRateCorrection { get; private set; }

	public int StarvationCount { get; private set; }

	public int ExtrapolatedSampleCount { get; private set; }

	public void Clear()
	{
		Array.Clear(_counts);
		Array.Clear(_heads);
		Array.Clear(_leads);
		Array.Clear(_drawnPositions);
		Array.Clear(_hasDrawnPosition);
		Array.Fill(_sequences, -1);
		Array.Fill(_orderConfirmedFrom, -1);
		Array.Fill(_orderClearedAt, int.MaxValue);
		_cursor = -1f;
		NewestSequence = -1;
		_timelineSeconds = 0d;
		_lastArrivalTimelineSeconds = 0d;
		_delaySequences = MinimumDelaySequences;
		_delayTargetSequences = MinimumDelaySequences;
		_delayFloorSequences = MinimumDelaySequences;
		_delayCeilingSequences = InitialCeilingSequences;
		_isStarved = false;
		_debuggerHold = false;
		_stalledAtSeconds = 0d;
		_evaluationSeconds = 0f;
		_cleanWindowsInARow = 0;
		_shallowestSurplusInWindow = float.MaxValue;
		_starvationsSinceArrival = 0;
		_lateStarvationsInWindow = 0;
		_largestStallGapInWindow = 0;
		StarvationCount = 0;
		ExtrapolatedSampleCount = 0;
	}

	public void Reset(int entityId)
	{
		if ((uint)entityId >= EcsWorld.MAX_ENTITIES) return;

		_counts[entityId] = 0;
		_heads[entityId] = 0;
		_leads[entityId] = 0f;
		_drawnPositions[entityId] = Vector3.Zero;
		_hasDrawnPosition[entityId] = false;
		_orderConfirmedFrom[entityId] = -1;
		_orderClearedAt[entityId] = int.MaxValue;
	}

	public void NoteConfirmedOrder(int entityId, bool confirmed, int sequence)
	{
		if ((uint)entityId >= EcsWorld.MAX_ENTITIES) return;
		if (sequence < 0) return;

		if (confirmed)
		{
			if (_orderConfirmedFrom[entityId] < 0) _orderConfirmedFrom[entityId] = sequence;
			_orderClearedAt[entityId] = int.MaxValue;
			return;
		}

		if (_orderConfirmedFrom[entityId] < 0) return;

		_orderClearedAt[entityId] = Math.Min(_orderClearedAt[entityId], sequence);
	}

	public bool Record(int entityId, Vector3 position, float rotationY, int sequence)
	{
		if ((uint)entityId >= EcsWorld.MAX_ENTITIES || sequence < 0) return false;

		int count = _counts[entityId];
		int head = _heads[entityId];
		if (count > 0 && sequence <= _sequences[entityId * SamplesPerUnit + head]) return false;

		int slot;
		if (count == 0)
		{
			head = 0;
			slot = 0;
			count = 1;
		}
		else
		{
			head = (head + 1) % SamplesPerUnit;
			slot = head;
			if (count < SamplesPerUnit) count++;
		}

		_positions[entityId * SamplesPerUnit + slot] = position;
		_rotations[entityId * SamplesPerUnit + slot] = rotationY;
		_sequences[entityId * SamplesPerUnit + slot] = sequence;

		_heads[entityId] = head;
		_counts[entityId] = count;

		return true;
	}

	public void AdvanceTo(int sequence)
	{
		if (sequence <= NewestSequence) return;

		int arrivalGap = NewestSequence >= 0 ? sequence - NewestSequence : 1;
		double publishedSpan = arrivalGap * MatchTiming.SnapshotIntervalSeconds;
		double elapsedSpan = NewestSequence >= 0 ? _timelineSeconds - _lastArrivalTimelineSeconds : publishedSpan;
		_lastArrivalTimelineSeconds = _timelineSeconds;

		if (_debuggerHold)
		{
			_debuggerHold = false;
			_starvationsSinceArrival = 0;
		}
		else if (NewestSequence >= 0 && _starvationsSinceArrival > 0)
		{
			bool arrivedAsABurst = elapsedSpan < publishedSpan * ArrivalBurstFraction;
			if (!arrivedAsABurst)
			{
				if (arrivalGap <= 1) _lateStarvationsInWindow += _starvationsSinceArrival;
				else if (arrivalGap >= 3 && arrivalGap - 1 > _largestStallGapInWindow) _largestStallGapInWindow = arrivalGap - 1;
			}

			_starvationsSinceArrival = 0;
		}

		NewestSequence = sequence;
		if (_cursor < 0f) _cursor = sequence - _delaySequences;
	}

	public void NoteDebuggerHold()
	{
		_debuggerHold = true;
		_isStarved = false;
		_starvationsSinceArrival = 0;
	}

	public void Advance(float delta)
	{
		if (delta > 0f && delta < 0.5f) _frameDeltaSeconds = delta;

		_timelineSeconds += delta;

		if (delta >= StallFrameSeconds) _stalledAtSeconds = _timelineSeconds;

		if (!(delta > 0f) || NewestSequence < 0) return;

		if (_cursor < 0f) _cursor = NewestSequence - _delaySequences;

		float target = NewestSequence - _delaySequences;
		float error = target - _cursor;
		LastRateCorrection = 0f;

		if (error > WidestCatchUpDeficitSequences && _stalledAtSeconds > 0d && _timelineSeconds - _stalledAtSeconds <= StallPendingSeconds)
		{
			_cursor = target;
			_stalledAtSeconds = 0d;
			EndStarvation();
			if (LagProbe.IsEnabled) LagProbe.RecordWorst(LagEvent.ClientStallResynchronizations, error);
		}
		else if (error > ResynchronizeSequences)
		{
			_cursor = target;
			EndStarvation();
		}
		else if (error < 0f && _isStarved && _cursor - target <= MaximumCatchUpDrainSequences)
		{
			_cleanWindowsInARow = 0;

			float drainAdvance = delta / MatchTiming.SnapshotIntervalSeconds * (1f - CatchUpDrainRateCorrection);
			float drained = Math.Min(NewestSequence, _cursor + drainAdvance) - _cursor;
			_cursor += drained;
			if (drained <= 0f) _starvationStillSeconds += delta;
		}
		else
		{
			float correction = error * RateCorrectionGain;
			float limit = error > 0f
				? Math.Clamp(error / (MatchTiming.SnapshotRateHz * CatchUpSeconds), MaximumRateCorrection, MaximumCatchUpRateCorrection)
				: MaximumRateCorrection;
			float rateCorrection = Math.Clamp(correction, -limit, limit);
			LastRateCorrection = rateCorrection;
			float advance = delta / MatchTiming.SnapshotIntervalSeconds * (1f + rateCorrection);

			if (_cursor + advance > NewestSequence)
			{
				if (!_isStarved)
				{
					StarvationCount++;
					_starvationsSinceArrival++;
					_isStarved = true;
					_starvationStartedSeconds = _timelineSeconds;
					_starvationMeasured = LagProbe.IsEnabled;
					LagProbe.Count(LagEvent.ClientStarvations);

					if (LagProbe.IsEnabled)
					{
						LagProbe.RecordWorst(LagEvent.ClientStarvationDepthSequences, _delaySequences);
						LagProbe.RecordWorst(LagEvent.ClientStarvationSilenceMilliseconds, (_timelineSeconds - _lastArrivalTimelineSeconds) * 1000d);
					}
				}

				_cursor = NewestSequence;
				_starvationStillSeconds += delta;
			}
			else
			{
				_cursor += advance;
				EndStarvation();
			}
		}

		float surplus = NewestSequence - _cursor;

		if (surplus < _shallowestSurplusInWindow) _shallowestSurplusInWindow = surplus;

		_evaluationSeconds += delta;
		if (_evaluationSeconds < DelayEvaluationSeconds) return;

		bool linkFellBehind = _lateStarvationsInWindow > 0 || _largestStallGapInWindow > 0;
		if (linkFellBehind)
		{
			_cleanWindowsInARow = 0;

			int deepenBy = Math.Clamp(Math.Max(1, _largestStallGapInWindow), 1, MaximumDeepenPerWindow);
			_delaySequences = Math.Min(_delayCeilingSequences, _delaySequences + deepenBy);
		}
		else
		{
			if (_shallowestSurplusInWindow >= _delaySequences * ShallowSurplusFraction) _cleanWindowsInARow++;
			else _cleanWindowsInARow = 0;

			if (_cleanWindowsInARow >= ShallowConfirmWindows && _delaySequences > _delayTargetSequences)
			{
				_delaySequences -= Math.Min(MaximumShallowPerWindow, _delaySequences - _delayTargetSequences);
				_cleanWindowsInARow = 0;
			}
		}

		_evaluationSeconds = 0f;
		_shallowestSurplusInWindow = float.MaxValue;
		_lateStarvationsInWindow = 0;
		_largestStallGapInWindow = 0;
	}

	public void ObserveLink(float roundTripMilliseconds, float jitterMilliseconds)
	{
		if (!(roundTripMilliseconds > 0f)) return;

		float intervalMilliseconds = MatchTiming.SnapshotIntervalSeconds * 1000f;
		float oneWayMilliseconds = roundTripMilliseconds * 0.5f;
		int floor = (int)MathF.Ceiling(oneWayMilliseconds / intervalMilliseconds) + 1;
		floor = Math.Clamp(floor, MinimumDelaySequences, MaximumDelaySequences);

		int jitterSequences = jitterMilliseconds > 0f ? (int)MathF.Round(jitterMilliseconds / intervalMilliseconds, MidpointRounding.AwayFromZero) : 0;

		int repairSequences = (int)MathF.Ceiling(roundTripMilliseconds / intervalMilliseconds);
		int deepestThisLinkNeeds = Math.Max(InitialCeilingSequences, floor + repairSequences) + jitterSequences + MinimumDelaySequences;
		int ceiling = Math.Clamp(deepestThisLinkNeeds, floor, MaximumDelaySequences);

		_delayFloorSequences = floor;
		_delayCeilingSequences = ceiling;

		int neededSequences = Math.Min(ceiling, floor + jitterSequences);
		_delayTargetSequences = neededSequences;
		if (_delaySequences < neededSequences) _delaySequences = neededSequences;
	}

	public bool TrySample(int entityId, bool localOrderBelievedHeld, out Vector3 position, out float rotationY, out Vector3 velocity)
	{
		position = Vector3.Zero;
		rotationY = 0f;
		velocity = Vector3.Zero;

		if ((uint)entityId >= EcsWorld.MAX_ENTITIES) return false;

		int count = _counts[entityId];
		if (count == 0) return false;

		int head = _heads[entityId];
		int baseIndex = entityId * SamplesPerUnit;

		int drawnSequence = (int)MathF.Floor(_cursor);
		bool orderStillHeld = localOrderBelievedHeld
		                      || (_orderConfirmedFrom[entityId] >= 0 && drawnSequence <= _orderClearedAt[entityId]);

		float targetLead = orderStillHeld ? ExtrapolationLeadSequences : 0f;
		float leadStep = ExtrapolationLeadSequences * Math.Clamp(_frameDeltaSeconds / LeadRampSeconds, 0f, 1f);
		float lead = _leads[entityId];
		lead += Math.Clamp(targetLead - lead, -leadStep, leadStep);
		_leads[entityId] = lead;

		float cursor = _cursor + lead;

		int newestIndex = baseIndex + head;
		int newestSequence = _sequences[newestIndex];

		if (cursor >= newestSequence || count == 1)
		{
			Vector3 described = _positions[newestIndex];
			position = described;
			rotationY = _rotations[newestIndex];

			if (count >= 2)
			{
				int previousIndex = baseIndex + (head - 1 + SamplesPerUnit) % SamplesPerUnit;
				velocity = ResolveVelocity(_positions[previousIndex], described, newestSequence - _sequences[previousIndex]);
			}

			if (orderStillHeld && count >= 2)
			{
				position = Extrapolate(described, velocity, cursor - newestSequence);
				if (position != described)
				{
					ExtrapolatedSampleCount++;
					LagProbe.Count(LagEvent.ClientExtrapolatedSamples);
				}
			}

			position = ReleaseBackwards(entityId, position, velocity);
			return true;
		}

		for (int steps = 1; steps < count; steps++)
		{
			int olderOffset = (head - steps + SamplesPerUnit) % SamplesPerUnit;
			int olderIndex = baseIndex + olderOffset;
			int olderSequence = _sequences[olderIndex];
			if (olderSequence > cursor) continue;

			int newerIndex = baseIndex + (olderOffset + 1) % SamplesPerUnit;
			int newerSequence = _sequences[newerIndex];
			int span = newerSequence - olderSequence;
			float fraction = span > 0 ? Math.Clamp((cursor - olderSequence) / span, 0f, 1f) : 1f;

			position = Vector3.Lerp(_positions[olderIndex], _positions[newerIndex], fraction);
			rotationY = InterpolateAngle(_rotations[olderIndex], _rotations[newerIndex], fraction);
			velocity = ResolveVelocity(_positions[olderIndex], _positions[newerIndex], span);

			position = ReleaseBackwards(entityId, position, velocity);
			return true;
		}

		int oldestOffset = (head - count + 1 + SamplesPerUnit) % SamplesPerUnit;
		int oldestIndex = baseIndex + oldestOffset;
		position = _positions[oldestIndex];
		rotationY = _rotations[oldestIndex];
		velocity = ResolveVelocity(_positions[oldestIndex], _positions[baseIndex + (oldestOffset + 1) % SamplesPerUnit], _sequences[baseIndex + (oldestOffset + 1) % SamplesPerUnit] - _sequences[oldestIndex]);
		position = ReleaseBackwards(entityId, position, velocity);
		return true;
	}

	private void EndStarvation()
	{
		if (!_isStarved) return;

		_isStarved = false;
		if (_starvationMeasured) LagProbe.RecordWorst(LagEvent.ClientStarvationHoldMilliseconds, _starvationStillSeconds * 1000d);
		if (_starvationMeasured) LagProbe.RecordWorst(LagEvent.ClientCatchUpDrainMilliseconds, (_timelineSeconds - _starvationStartedSeconds) * 1000d);
		_starvationMeasured = false;
		_starvationStillSeconds = 0d;
	}

	private Vector3 ReleaseBackwards(int entityId, Vector3 sampled, Vector3 velocity)
	{
		if (!_hasDrawnPosition[entityId])
		{
			_hasDrawnPosition[entityId] = true;
			_drawnPositions[entityId] = sampled;
			return sampled;
		}

		Vector3 drawn = _drawnPositions[entityId];
		Vector3 step = sampled - drawn;
		float stepMeters = step.Length();
		if (stepMeters > MaximumVisibleStepMeters) LagProbe.RecordWorst(LagEvent.ClientPresentedJumps, stepMeters);

		Vector3 backwards = drawn - sampled;
		float backwardsMeters = backwards.Length();
		float allowedMeters = MaximumReleaseMetersPerSecond * _frameDeltaSeconds;

		if (backwardsMeters > allowedMeters && backwardsMeters > 0.0001f && Vector3.Dot(step, velocity) <= 0f)
		{
			LagProbe.RecordWorst(LagEvent.ClientReleaseBackwardsSamples, backwardsMeters);
			sampled = drawn - backwards * (allowedMeters / backwardsMeters);
		}

		_drawnPositions[entityId] = sampled;
		return sampled;
	}

	private static Vector3 Extrapolate(Vector3 newestPosition, Vector3 velocity, float sequencesAhead)
	{
		if (!(sequencesAhead > 0f) || sequencesAhead > MaximumExtrapolationSequences) return newestPosition;

		float speed = velocity.Length();
		if (speed < 0.01f) return newestPosition;

		float meters = MathF.Min(speed * sequencesAhead * MatchTiming.SnapshotIntervalSeconds, MaximumExtrapolationMeters);
		return newestPosition + velocity * (meters / speed);
	}

	private static Vector3 ResolveVelocity(Vector3 from, Vector3 to, int sequences)
	{
		if (sequences <= 0) return Vector3.Zero;

		float seconds = sequences * MatchTiming.SnapshotIntervalSeconds;
		if (!(seconds > 0f)) return Vector3.Zero;

		return (to - from) / seconds;
	}

	private static float InterpolateAngle(float from, float to, float fraction)
	{
		float difference = to - from;
		while (difference > MathF.PI) difference -= MathF.Tau;
		while (difference < -MathF.PI) difference += MathF.Tau;

		return from + difference * fraction;
	}
}
