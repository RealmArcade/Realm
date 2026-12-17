using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Realm.Shared.Steam;

public enum PlaytestVote : byte
{
	NotReady = 0,

	Playtested = 1
}

public readonly record struct PlaytestVoteRecord(ulong SteamId, string MapKey, PlaytestVote Vote, DateTimeOffset IssuedAt);

public static class PlaytestVoteCode
{
	public const byte FormatVersion = 1;

	private const int NonceBytes = 12;

	private const int TagBytes = 16;

	private const int MinimumEnvelopeBytes = 1 + NonceBytes + TagBytes + 1;

	private const int MaximumEnvelopeBytes = 4096;

	private const string KeyMaterial = "Realm playtest ledger envelope v1 - not a secret, ships in every build";

	private static readonly byte[] Key = SHA256.HashData(Encoding.UTF8.GetBytes(KeyMaterial));

	private static readonly byte[] AssociatedData = Encoding.UTF8.GetBytes("realm.playtest.vote");

	private static readonly JsonSerializerOptions JsonOptions = new()
	{
		DefaultIgnoreCondition = JsonIgnoreCondition.Never,
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase
	};

	public static string Create(ulong steamId, string mapKey, PlaytestVote vote, DateTimeOffset issuedAt)
	{
		var payload = new Envelope
		{
			SteamId = steamId,
			MapKey = mapKey ?? string.Empty,
			Vote = (int)vote,
			IssuedAt = issuedAt.ToUnixTimeSeconds()
		};

		byte[] plaintext = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
		byte[] nonce = RandomNumberGenerator.GetBytes(NonceBytes);
		byte[] ciphertext = new byte[plaintext.Length];
		byte[] tag = new byte[TagBytes];

		using (var aes = new AesGcm(Key, TagBytes))
		{
			aes.Encrypt(nonce, plaintext, ciphertext, tag, AssociatedData);
		}

		byte[] envelope = new byte[1 + NonceBytes + TagBytes + ciphertext.Length];
		envelope[0] = FormatVersion;
		nonce.CopyTo(envelope, 1);
		tag.CopyTo(envelope, 1 + NonceBytes);
		ciphertext.CopyTo(envelope, 1 + NonceBytes + TagBytes);

		return ToBase64Url(envelope);
	}

	public static bool TryRead(string? code, out PlaytestVoteRecord record, out string failure)
	{
		record = default;
		failure = string.Empty;

		if (string.IsNullOrWhiteSpace(code))
		{
			failure = "The code is empty.";
			return false;
		}

		byte[] envelope;
		try
		{
			envelope = FromBase64Url(code.Trim());
		}
		catch (FormatException)
		{
			failure = "That is not a vote code.";
			return false;
		}

		if (envelope.Length < MinimumEnvelopeBytes || envelope.Length > MaximumEnvelopeBytes)
		{
			failure = "That is not a vote code.";
			return false;
		}

		if (envelope[0] != FormatVersion)
		{
			failure = "That vote code was made by a newer build of the game.";
			return false;
		}

		ReadOnlySpan<byte> nonce = envelope.AsSpan(1, NonceBytes);
		ReadOnlySpan<byte> tag = envelope.AsSpan(1 + NonceBytes, TagBytes);
		ReadOnlySpan<byte> ciphertext = envelope.AsSpan(1 + NonceBytes + TagBytes);
		byte[] plaintext = new byte[ciphertext.Length];

		try
		{
			using var aes = new AesGcm(Key, TagBytes);
			aes.Decrypt(nonce, ciphertext, tag, plaintext, AssociatedData);
		}
		catch (CryptographicException)
		{
			failure = "That vote code was damaged and was not counted.";
			return false;
		}

		Envelope? payload;
		try
		{
			payload = JsonSerializer.Deserialize<Envelope>(plaintext, JsonOptions);
		}
		catch (JsonException)
		{
			failure = "That vote code could not be read.";
			return false;
		}

		if (payload == null || payload.SteamId == 0 || string.IsNullOrEmpty(payload.MapKey))
		{
			failure = "That vote code could not be read.";
			return false;
		}

		if (payload.Vote != (int)PlaytestVote.Playtested && payload.Vote != (int)PlaytestVote.NotReady)
		{
			failure = "That vote code could not be read.";
			return false;
		}

		record = new PlaytestVoteRecord(
			payload.SteamId,
			payload.MapKey,
			(PlaytestVote)payload.Vote,
			DateTimeOffset.FromUnixTimeSeconds(payload.IssuedAt));
		return true;
	}

	public static bool TryReadFor(string? code, string mapKey, out PlaytestVoteRecord record, out string failure)
	{
		if (!TryRead(code, out record, out failure)) return false;

		if (!string.Equals(record.MapKey, mapKey, StringComparison.Ordinal))
		{
			failure = "That code is for a different map.";
			record = default;
			return false;
		}

		return true;
	}

	private static string ToBase64Url(byte[] bytes)
	{
		return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
	}

	private static byte[] FromBase64Url(string code)
	{
		string padded = code.Replace('-', '+').Replace('_', '/');
		switch (padded.Length % 4)
		{
			case 2: padded += "=="; break;
			case 3: padded += "="; break;
		}

		return Convert.FromBase64String(padded);
	}

	private sealed class Envelope
	{
		public ulong SteamId { get; set; }

		public string MapKey { get; set; } = string.Empty;

		public int Vote { get; set; }

		public long IssuedAt { get; set; }
	}
}
