using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using Godot;
using Realm.Shared.Steam;

namespace Realm.Client.Services.Playtest;

public readonly record struct PlaytestLedgerSummary(int Testers, int NotReady);
	public sealed record PlaytestGreenlightRecord(ulong OwnerSteamId, string MapKey, ulong ItemId, DateTimeOffset GreenlitAt);

public sealed class PlaytestLedgerService
{
	private const string GreenlightFileName = "greenlit.json";

	private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

	public bool TryAppendCode(string ledgerKey, string codeMapKey, string? code, bool replaceExistingAnswer, out string failure)
	{
		if (!PlaytestVoteCode.TryReadFor(code, codeMapKey, out PlaytestVoteRecord record, out failure)) return false;

		string path = GetLedgerPath(ledgerKey);
		List<string> codes = ReadCodes(path);

		int existingIndex = -1;
		for (int index = 0; index < codes.Count; index++)
		{
			if (!PlaytestVoteCode.TryRead(codes[index], out PlaytestVoteRecord existing, out _)) continue;
			if (existing.TesterId != record.TesterId) continue;

			existingIndex = index;
			break;
		}

		if (existingIndex >= 0)
		{
			if (!replaceExistingAnswer)
			{
				failure = string.Empty;
				return false;
			}

			codes[existingIndex] = code!.Trim();
		}
		else
		{
			codes.Add(code!.Trim());
		}

		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			File.WriteAllLines(path, codes, Encoding.UTF8);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			failure = $"The playtest ledger could not be written: {exception.Message}";
			return false;
		}

		return true;
	}

	public PlaytestLedgerSummary Read(string mapKey)
	{
		string path = GetLedgerPath(mapKey);
		List<string> codes = ReadCodes(path);

		var testers = new HashSet<ushort>();
		int notReady = 0;
		var countedNotReady = new HashSet<ushort>();

		foreach (string code in codes)
		{
			if (!PlaytestVoteCode.TryRead(code, out PlaytestVoteRecord record, out _)) continue;
			if (!testers.Add(record.TesterId)) continue;
			if (record.Vote != PlaytestVote.NotReady) continue;
			if (countedNotReady.Add(record.TesterId)) notReady++;
		}

		return new PlaytestLedgerSummary(testers.Count, notReady);
	}

	public bool IsGreenlit(string mapKey, ulong ownerSteamId, int threshold)
	{
		if (threshold <= 0) return true;
		if (ReadGreenlightRecord(mapKey, ownerSteamId) != null) return true;

		return Read(mapKey).Testers >= threshold;
	}

	public void MarkGreenlit(string mapKey, ulong ownerSteamId, ulong itemId)
	{
		if (string.IsNullOrEmpty(mapKey)) return;

		Dictionary<string, PlaytestGreenlightRecord> records = ReadGreenlightRecords();
		records[mapKey] = new PlaytestGreenlightRecord(ownerSteamId, mapKey, itemId, DateTimeOffset.UtcNow);
		WriteGreenlightRecords(records);
	}

	public PlaytestGreenlightRecord? ReadGreenlightRecord(string mapKey, ulong ownerSteamId)
	{
		if (string.IsNullOrEmpty(mapKey)) return null;

		Dictionary<string, PlaytestGreenlightRecord> records = ReadGreenlightRecords();
		if (!records.TryGetValue(mapKey, out PlaytestGreenlightRecord? record) || record == null) return null;

		if (record.OwnerSteamId != ownerSteamId) return null;
		return record;
	}

	public static string GetLedgerPath(string mapKey) => Path.Combine(PlaytestStore.GetRootDirectory(), mapKey + ".bin");

	private static string GetGreenlightPath() => Path.Combine(PlaytestStore.GetRootDirectory(), GreenlightFileName);

	private static List<string> ReadCodes(string path)
	{
		try
		{
			if (!File.Exists(path)) return new List<string>();
			return new List<string>(File.ReadAllLines(path, Encoding.UTF8));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			GameLog.LogError($"[Playtest] The ledger at '{path}' could not be read: {exception.Message}");
			return new List<string>();
		}
	}

	private static Dictionary<string, PlaytestGreenlightRecord> ReadGreenlightRecords()
	{
		try
		{
			string path = GetGreenlightPath();
			if (!File.Exists(path)) return new Dictionary<string, PlaytestGreenlightRecord>(StringComparer.Ordinal);

			string json = File.ReadAllText(path, Encoding.UTF8);
			return JsonSerializer.Deserialize<Dictionary<string, PlaytestGreenlightRecord>>(json, JsonOptions)
				?? new Dictionary<string, PlaytestGreenlightRecord>(StringComparer.Ordinal);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
		{
			GameLog.LogError($"[Playtest] The greenlight record could not be read: {exception.Message}");
			return new Dictionary<string, PlaytestGreenlightRecord>(StringComparer.Ordinal);
		}
	}

	private static void WriteGreenlightRecords(Dictionary<string, PlaytestGreenlightRecord> records)
	{
		try
		{
			string path = GetGreenlightPath();
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			File.WriteAllText(path, JsonSerializer.Serialize(records, JsonOptions), Encoding.UTF8);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			GameLog.LogError($"[Playtest] The greenlight record could not be written: {exception.Message}");
		}
	}
}
