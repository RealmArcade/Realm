using System;
using System.Collections.Generic;

namespace Realm.Shared.Network;

public static class MapTransferPackets
{
	public const int PieceBytes = 256 * 1024;

	public static int CountFor(int bundleLength) => bundleLength <= 0 ? 0 : (bundleLength + PieceBytes - 1) / PieceBytes;

	public static byte[] Slice(byte[] bundle, int pieceIndex)
	{
		if (bundle == null || pieceIndex < 0) return Array.Empty<byte>();

		long offset = (long)pieceIndex * PieceBytes;
		if (offset >= bundle.Length) return Array.Empty<byte>();

		int length = (int)Math.Min(PieceBytes, bundle.Length - offset);
		var piece = new byte[length];
		Array.Copy(bundle, offset, piece, 0, length);
		return piece;
	}

	public static byte[] Join(IReadOnlyList<byte[]> pieces)
	{
		if (pieces == null || pieces.Count == 0) return Array.Empty<byte>();

		long total = 0;
		foreach (byte[] piece in pieces) total += piece?.Length ?? 0;
		if (total <= 0 || total > int.MaxValue) return Array.Empty<byte>();

		var bundle = new byte[total];
		int offset = 0;
		foreach (byte[] piece in pieces)
		{
			if (piece == null || piece.Length == 0) continue;
			Array.Copy(piece, 0, bundle, offset, piece.Length);
			offset += piece.Length;
		}

		return bundle;
	}
}
