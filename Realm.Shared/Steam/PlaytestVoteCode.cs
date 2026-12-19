using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Realm.Shared.Steam;

public enum PlaytestVote : byte
{
	NotReady = 0,

	Playtested = 1
}

public readonly record struct PlaytestVoteRecord(ushort TesterId, PlaytestVote Vote);

public static class PlaytestVoteCode
{
	private const int CodeBytes = 4;

	private const uint PayloadMask = 0x01FFFFFFu;

	public static string Create(ulong steamId, string mapKey, PlaytestVote vote)
	{
		byte[] mapHash = MapKeyHash(mapKey);
		byte mapByte = mapHash[0];
		ushort testerId = TesterId(steamId, mapHash);

		uint payload = mapByte
			| ((uint)testerId << 8)
			| ((uint)vote << 24);
		uint checksum = Mix(payload) & 0x7Fu;

		byte[] bytes = new byte[CodeBytes];
		BinaryPrimitives.WriteUInt32BigEndian(bytes, Mix(payload | (checksum << 25)));
		return Convert.ToBase64String(bytes).TrimEnd('=');
	}

	public static bool TryRead(string? code, out PlaytestVoteRecord record, out string failure)
	{
		if (!TryDecode(code, out _, out ushort testerId, out PlaytestVote vote, out failure))
		{
			record = default;
			return false;
		}

		record = new PlaytestVoteRecord(testerId, vote);
		return true;
	}

	public static bool TryReadFor(string? code, string mapKey, out PlaytestVoteRecord record, out string failure)
	{
		if (!TryDecode(code, out byte mapByte, out ushort testerId, out PlaytestVote vote, out failure))
		{
			record = default;
			return false;
		}

		if (mapByte != MapKeyHash(mapKey)[0])
		{
			failure = "That code is for a different map.";
			record = default;
			return false;
		}

		record = new PlaytestVoteRecord(testerId, vote);
		return true;
	}

	private static byte[] MapKeyHash(string mapKey)
	{
		return SHA256.HashData(Encoding.UTF8.GetBytes(mapKey));
	}

	private static ushort TesterId(ulong steamId, byte[] mapHash)
	{
		ulong mapValue = BinaryPrimitives.ReadUInt64LittleEndian(mapHash);
		return (ushort)((steamId ^ mapValue) % 65536UL);
	}

	// A small reversible mixer hides the fields and spreads any change across all characters.
	private static uint Mix(uint value)
	{
		unchecked
		{
			value ^= value >> 16;
			value *= 0x7FEB352Du;
			value ^= value >> 15;
			value *= 0x846CA68Bu;
			value ^= value >> 16;
			return value;
		}
	}

	private static uint Unmix(uint value)
	{
		unchecked
		{
			value ^= value >> 16;
			value *= 0x43021123u;
			value ^= value >> 15;
			value ^= value >> 30;
			value *= 0x1D69E2A5u;
			value ^= value >> 16;
			return value;
		}
	}

	private static bool TryDecode(string? code, out byte mapByte, out ushort testerId, out PlaytestVote vote, out string failure)
	{
		mapByte = 0;
		testerId = 0;
		vote = PlaytestVote.NotReady;
		failure = string.Empty;

		if (string.IsNullOrWhiteSpace(code))
		{
			failure = "The code is empty.";
			return false;
		}

		string trimmed = code.Trim();
		byte[] bytes;
		try
		{
			bytes = FromBase64(trimmed);
		}
		catch (FormatException)
		{
			failure = "That is not a vote code.";
			return false;
		}

		if (bytes.Length != CodeBytes || !string.Equals(trimmed, Convert.ToBase64String(bytes).TrimEnd('='), StringComparison.Ordinal))
		{
			failure = "That is not a vote code.";
			return false;
		}

		uint packed = Unmix(BinaryPrimitives.ReadUInt32BigEndian(bytes));
		uint payload = packed & PayloadMask;
		uint checksum = packed >> 25;
		if (checksum != (Mix(payload) & 0x7Fu))
		{
			failure = "That is not a vote code.";
			return false;
		}

		mapByte = (byte)(payload & 0xFF);
		testerId = (ushort)((payload >> 8) & 0xFFFF);
		vote = (PlaytestVote)((payload >> 24) & 1);
		return true;
	}

	private static byte[] FromBase64(string code)
	{
		string padded = code.TrimEnd('=');
		switch (padded.Length % 4)
		{
			case 2: padded += "=="; break;
			case 3: padded += "="; break;
		}

		return Convert.FromBase64String(padded);
	}
}
