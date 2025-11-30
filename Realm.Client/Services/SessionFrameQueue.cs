using System;
using System.Collections.Generic;
using Godot;
using Realm.Shared.Diagnostics;
using Realm.Shared.Network;

namespace Realm.Client.Services;

public sealed class SessionFrameQueue
{
	public readonly struct QueuedFrame
	{
		public QueuedFrame(NetworkFrameKind kind, byte[] payload, ulong arrivalMilliseconds)
		{
			Kind = kind;
			Payload = payload;
			ArrivalMilliseconds = arrivalMilliseconds;
		}

		public NetworkFrameKind Kind { get; }
		public byte[] Payload { get; }

		public ulong ArrivalMilliseconds { get; }
	}

	private const int MaximumQueuedDescriptions = MatchTiming.SnapshotHistoryDepth * 2;

	private const int MaximumQueuedDescriptionsBeforeDiscard = MatchTiming.SnapshotHistoryDepth;

	private readonly QueuedFrame[] _descriptionQueue = new QueuedFrame[MaximumQueuedDescriptions];
	private int _descriptionHead;
	private int _descriptionCount;

	private readonly Queue<QueuedFrame> _reliableQueue = new();

	private bool _descriptionsWereDropped;

	public int ReliableCount => _reliableQueue.Count;

	public void Clear()
	{
		Array.Clear(_descriptionQueue);
		_descriptionHead = 0;
		_descriptionCount = 0;
		_reliableQueue.Clear();
		_descriptionsWereDropped = false;
	}

	public void Enqueue(NetworkFrameKind kind, byte[] payload)
	{
		ulong arrivalMilliseconds = kind == NetworkFrameKind.LatencyProbeEcho ? Time.GetTicksMsec() : 0UL;
		var frame = new QueuedFrame(kind, payload, arrivalMilliseconds);

		if (kind is not (NetworkFrameKind.Snapshot or NetworkFrameKind.Presentation))
		{
			_reliableQueue.Enqueue(frame);
			return;
		}

		if (_descriptionCount == _descriptionQueue.Length)
		{
			_descriptionQueue[_descriptionHead] = default;
			_descriptionHead = (_descriptionHead + 1) % _descriptionQueue.Length;
			_descriptionCount--;
			_descriptionsWereDropped = true;
		}

		_descriptionQueue[(_descriptionHead + _descriptionCount) % _descriptionQueue.Length] = frame;
		_descriptionCount++;
	}

	public bool TryDequeueReliable(out QueuedFrame frame)
	{
		if (_reliableQueue.Count == 0)
		{
			frame = default;
			return false;
		}

		frame = _reliableQueue.Dequeue();
		return true;
	}

	public bool TryPeekDescription(out QueuedFrame frame)
	{
		if (_descriptionCount == 0)
		{
			frame = default;
			return false;
		}

		frame = _descriptionQueue[_descriptionHead];
		return true;
	}

	public void PopDescription()
	{
		if (_descriptionCount == 0) return;

		_descriptionQueue[_descriptionHead] = default;
		_descriptionHead = (_descriptionHead + 1) % _descriptionQueue.Length;
		_descriptionCount--;
	}

	public void DiscardSuperseded()
	{
		int queuedDescriptions = 0;
		for (int offset = 0; offset < _descriptionCount; offset++)
		{
			if (_descriptionQueue[(_descriptionHead + offset) % _descriptionQueue.Length].Kind == NetworkFrameKind.Snapshot) queuedDescriptions++;
		}

		if (queuedDescriptions <= MaximumQueuedDescriptionsBeforeDiscard) return;

		int toDiscard = queuedDescriptions - MaximumQueuedDescriptionsBeforeDiscard;
		LagProbe.Count(LagEvent.ClientDescriptionsSuperseded, toDiscard);

		while (toDiscard > 0 && _descriptionCount > 0)
		{
			QueuedFrame oldest = _descriptionQueue[_descriptionHead];
			_descriptionQueue[_descriptionHead] = default;
			_descriptionHead = (_descriptionHead + 1) % _descriptionQueue.Length;
			_descriptionCount--;

			if (oldest.Kind == NetworkFrameKind.Snapshot) toDiscard--;
		}
	}

	public bool TakeDroppedDescriptionMark()
	{
		if (!_descriptionsWereDropped) return false;

		_descriptionsWereDropped = false;
		return true;
	}
}
