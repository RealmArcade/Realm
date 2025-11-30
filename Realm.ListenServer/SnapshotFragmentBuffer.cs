using System;
using Realm.Shared.Network;

namespace Realm.ListenServer;

public class SnapshotFragmentBuffer
{
	private byte[][] _datagrams = Array.Empty<byte[]>();

	public int Count { get; private set; }

	public ReadOnlySpan<byte[]> Datagrams => _datagrams.AsSpan(0, Count);

	public int Split(byte[] frame, int sequence)
	{
		int count = SnapshotFragment.CountFor(frame.Length);
		if (_datagrams.Length < count) Array.Resize(ref _datagrams, count);

		if (count == 1)
		{
			byte[] whole = _datagrams[0];
			if (whole == null || whole.Length != frame.Length) whole = _datagrams[0] = new byte[frame.Length];
			frame.AsSpan().CopyTo(whole);
			Count = 1;
			return 1;
		}

		for (int index = 0; index < count; index++)
		{
			int length = SnapshotFragment.HeaderBytes + SnapshotFragment.PayloadLengthFor(frame.Length, index);
			byte[] datagram = _datagrams[index];
			if (datagram == null || datagram.Length != length) datagram = _datagrams[index] = new byte[length];
			SnapshotFragment.Write(frame, sequence, index, count, datagram);
		}

		Count = count;
		return count;
	}
}
