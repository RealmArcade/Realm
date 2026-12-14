using System;
using System.Buffers.Binary;

namespace Realm.Shared.Network;

public static class SteamFrameCodec
{
	public const int HeaderBytes = sizeof(int);

	public static int TryWrite(Span<byte> destination, NetworkFrameKind kind, ReadOnlySpan<byte> payload)
	{
		int required = HeaderBytes + payload.Length;
		if (destination.Length < required) return 0;

		BinaryPrimitives.WriteInt32LittleEndian(destination, (int)kind);
		payload.CopyTo(destination[HeaderBytes..]);
		return required;
	}

	public static bool TryRead(ReadOnlySpan<byte> message, out NetworkFrameKind kind, out ReadOnlySpan<byte> payload)
	{
		if (message.Length < HeaderBytes)
		{
			kind = default;
			payload = default;
			return false;
		}

		kind = (NetworkFrameKind)BinaryPrimitives.ReadInt32LittleEndian(message);
		payload = message[HeaderBytes..];
		return true;
	}
}
