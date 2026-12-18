using System;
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

	public static string Create(ulong steamId, string mapKey, PlaytestVote vote)
	{
		byte[] bytes = new byte[CodeBytes];
		bytes[0] = MapKeyByte(mapKey);
		ushort testerId = TesterId(steamId);
		bytes[1] = (byte)(testerId >> 8);
		bytes[2] = (byte)testerId;
		bytes[3] = (byte)vote;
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

		if (mapByte != MapKeyByte(mapKey))
		{
			failure = "That code is for a different map.";
			record = default;
			return false;
		}

		record = new PlaytestVoteRecord(testerId, vote);
		return true;
	}

	private static byte MapKeyByte(string mapKey)
	{
		return SHA256.HashData(Encoding.UTF8.GetBytes(mapKey))[0];
	}

	private static ushort TesterId(ulong steamId)
	{
		return (ushort)(steamId % 65536UL);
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

		byte[] bytes;
		try
		{
			bytes = FromBase64(code.Trim());
		}
		catch (FormatException)
		{
			failure = "That is not a vote code.";
			return false;
		}

		if (bytes.Length != CodeBytes)
		{
			failure = "That is not a vote code.";
			return false;
		}

		mapByte = bytes[0];
		testerId = (ushort)((bytes[1] << 8) | bytes[2]);
		if (bytes[3] != (byte)PlaytestVote.Playtested && bytes[3] != (byte)PlaytestVote.NotReady)
		{
			failure = "That is not a vote code.";
			return false;
		}

		vote = (PlaytestVote)bytes[3];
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
