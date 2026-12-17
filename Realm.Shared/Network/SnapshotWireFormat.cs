using System;
using System.Buffers.Binary;
using System.IO;
using ZstdSharp;

namespace Realm.Shared.Network;

public class SnapshotCompressor : IDisposable
{
	private Compressor? _deltaCompressor;
	private Compressor? _baselineCompressor;
	private byte[]? _compressionBuffer;
	private bool _disposed;

	public byte[] EncodeDelta(ReadOnlySpan<byte> serialized)
	{
		if (serialized.Length == 0) return Array.Empty<byte>();

		return SnapshotWireFormat.EncodeWith(_deltaCompressor ??= new Compressor(SnapshotWireFormat.DeltaCompressionLevel), ref _compressionBuffer, serialized);
	}

	public byte[] EncodeBaseline(ReadOnlySpan<byte> serialized)
	{
		if (serialized.Length == 0) return Array.Empty<byte>();

		return SnapshotWireFormat.EncodeWith(_baselineCompressor ??= new Compressor(SnapshotWireFormat.DeltaCompressionLevel), ref _compressionBuffer, serialized);
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;

		_deltaCompressor?.Dispose();
		_baselineCompressor?.Dispose();
		_deltaCompressor = null;
		_baselineCompressor = null;
		_compressionBuffer = null;
	}
}

public class SnapshotDecompressor : IDisposable
{
	private Decompressor? _decompressor;
	private bool _disposed;

	public ReadOnlySpan<byte> Decode(byte[] frame, ref byte[] serializedBuffer)
	{
		if (_disposed) throw new ObjectDisposedException(nameof(SnapshotDecompressor), "this decompressor was disposed with the session that owned it");

		return SnapshotWireFormat.DecodeWith(_decompressor ??= new Decompressor(), frame, ref serializedBuffer);
	}

	public byte[] Decode(byte[] frame)
	{
		if (_disposed) throw new ObjectDisposedException(nameof(SnapshotDecompressor), "this decompressor was disposed with the session that owned it");

		return SnapshotWireFormat.DecodeWith(_decompressor ??= new Decompressor(), frame);
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;

		_decompressor?.Dispose();
		_decompressor = null;
	}
}

public static class SnapshotWireFormat
{
	public const int FrameHeaderBytes = 8;
	private static readonly uint FrameMagic = BinaryPrimitives.ReadUInt32LittleEndian("SZT1"u8);

	public const int MaximumSerializedSnapshotBytes = 8 * 1024 * 1024;

	public const int DeltaCompressionLevel = 1;

	public static byte[] EncodeWith(Compressor compressor, ref byte[]? compressionBuffer, ReadOnlySpan<byte> serialized)
	{
		int bound = Compressor.GetCompressBound(serialized.Length);
		byte[] buffer = compressionBuffer ??= new byte[bound];
		if (buffer.Length < bound) buffer = compressionBuffer = new byte[bound];

		int compressedLength = compressor.Wrap(serialized, buffer);
		byte[] frame = new byte[FrameHeaderBytes + compressedLength];
		BinaryPrimitives.WriteUInt32LittleEndian(frame, FrameMagic);
		BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), serialized.Length);
		buffer.AsSpan(0, compressedLength).CopyTo(frame.AsSpan(FrameHeaderBytes));
		return frame;
	}

	public static ReadOnlySpan<byte> DecodeWith(Decompressor decompressor, byte[] frame, ref byte[] serializedBuffer)
	{
		if (frame.Length == 0) return ReadOnlySpan<byte>.Empty;

		int serializedLength = ReadSerializedLength(frame);
		if (serializedBuffer.Length < serializedLength) serializedBuffer = new byte[serializedLength];

		int written = decompressor.Unwrap(frame.AsSpan(FrameHeaderBytes), serializedBuffer.AsSpan(0, serializedLength));
		if (written != serializedLength)
		{
			throw new InvalidDataException($"A snapshot frame of {frame.Length} bytes decompressed to {written} bytes instead of its declared {serializedLength}.");
		}

		return serializedBuffer.AsSpan(0, serializedLength);
	}

	public static byte[] DecodeWith(Decompressor decompressor, byte[] frame)
	{
		if (frame.Length == 0) return frame;

		int serializedLength = ReadSerializedLength(frame);
		byte[] serialized = new byte[serializedLength];
		int written = decompressor.Unwrap(frame.AsSpan(FrameHeaderBytes), serialized);
		if (written != serializedLength)
		{
			throw new InvalidDataException($"A snapshot frame of {frame.Length} bytes decompressed to {written} bytes instead of its declared {serializedLength}.");
		}

		return serialized;
	}

	private static int ReadSerializedLength(byte[] frame)
	{
		if (frame.Length < FrameHeaderBytes || BinaryPrimitives.ReadUInt32LittleEndian(frame) != FrameMagic)
		{
			throw new InvalidDataException($"A snapshot frame of {frame.Length} bytes does not carry the frame magic.");
		}

		int serializedLength = BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(4));
		if (serializedLength <= 0 || serializedLength > MaximumSerializedSnapshotBytes)
		{
			throw new InvalidDataException($"A snapshot frame declares {serializedLength} serialized bytes, which is not a size a snapshot can be.");
		}

		return serializedLength;
	}
}
