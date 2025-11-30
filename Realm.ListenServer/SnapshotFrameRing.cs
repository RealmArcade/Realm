using System;
using Realm.Shared.Network;

namespace Realm.ListenServer;

public class SnapshotFrameRing
{
	public const int Capacity = MatchTiming.SnapshotHistoryDepth;

	private readonly int[] _sequences = new int[Capacity];
	private readonly byte[][] _frames = new byte[Capacity][];

	public SnapshotFrameRing(int peerId)
	{
		PeerId = peerId;
		Array.Fill(_sequences, -1);
	}

	public int PeerId { get; }

	public void Add(int sequence, byte[] frame)
	{
		if (frame == null || frame.Length == 0) return;
		if (sequence <= 0) return;

		int slot = sequence % Capacity;
		_sequences[slot] = sequence;
		_frames[slot] = frame;
	}

	public bool TryGet(int sequence, out byte[] frame)
	{
		frame = Array.Empty<byte>();
		if (sequence <= 0) return false;

		int slot = sequence % Capacity;
		if (_sequences[slot] != sequence) return false;

		byte[]? held = _frames[slot];
		if (held == null) return false;

		frame = held;
		return true;
	}
}
