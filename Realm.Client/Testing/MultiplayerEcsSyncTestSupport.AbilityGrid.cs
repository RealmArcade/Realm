using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Realm.Client.Testing;

public static partial class MultiplayerEcsSyncTestSupport
{
	private const float AbilityGridMatchWindowSeconds = 2.5f;

	private const float AbilityGridPersistenceSeconds = 2.0f;

	private readonly record struct AbilityGridRecord(float Time, int ServerEntityId, string UnitType, string Visible, string BuildVisible, int BuildOptionCount);

	private readonly record struct AbilityGridPair(AbilityGridRecord Client, AbilityGridRecord Host);

	private static void CompareAbilityGridRecords(string hostDirectory, string clientDirectory, MultiplayerEcsSyncReport report)
	{
		Dictionary<string, List<AbilityGridRecord>> hostRecords = ReadAbilityGridRecords(Path.Combine(hostDirectory, "host.log"));
		Dictionary<string, List<AbilityGridRecord>> clientRecords = ReadAbilityGridRecords(Path.Combine(clientDirectory, "client.log"));
		if (hostRecords.Count == 0 || clientRecords.Count == 0)
		{
			report.AddSummaryLine("Ability grid parity: not compared, because one screen dumped no command grid.");
			return;
		}

		int compared = 0;
		int withheldSomewhere = 0;
		int healedMismatchCount = 0;
		List<string> divergences = new();
		foreach (var entry in clientRecords)
		{
			if (!hostRecords.TryGetValue(entry.Key, out List<AbilityGridRecord>? hostUnitRecords)) continue;

			List<AbilityGridPair> pairs = PairAbilityGridRecords(entry.Value, hostUnitRecords);
			if (pairs.Count == 0) continue;

			AbilityGridRecord last = pairs[pairs.Count - 1].Client;
			compared++;
			if (last.BuildVisible.Split('|', StringSplitOptions.RemoveEmptyEntries).Length < last.BuildOptionCount) withheldSomewhere++;

			float steadyFrom = last.Time - AbilityGridPersistenceSeconds;
			bool differedAtAll = false;
			bool differedThroughoutTheTail = true;
			bool hasTailPair = false;
			for (int index = 0; index < pairs.Count; index++)
			{
				bool agrees = Agrees(pairs[index]);
				if (!agrees) differedAtAll = true;
				if (pairs[index].Client.Time < steadyFrom) continue;

				hasTailPair = true;
				if (agrees) differedThroughoutTheTail = false;
			}

			if (!differedAtAll) continue;

			if (!hasTailPair || !differedThroughoutTheTail)
			{
				healedMismatchCount++;
				continue;
			}

			divergences.Add(
				$"'{last.UnitType}' (server {last.ServerEntityId}) at {last.Time:F1}s: the client screen offered {DescribeCount(last.BuildVisible)} build option(s) and {DescribeCount(last.Visible)} listed abilit(ies), the host screen offered {DescribeCount(pairs[pairs.Count - 1].Host.BuildVisible)} and {DescribeCount(pairs[pairs.Count - 1].Host.Visible)}");
		}

		report.AddSummaryLine($"Ability grid parity: compared {compared} unit grid(s) at matching times, {withheldSomewhere} of them with at least one option the map withheld.");
		if (withheldSomewhere == 0 && compared > 0)
		{
			report.AddSummaryLine("Ability grid parity: no unit had an option withheld, so this run could not have caught a lost withholding (the map declares none).");
		}

		if (healedMismatchCount > 0)
		{
			report.AddSummaryLine($"Ability grid parity: {healedMismatchCount} unit grid(s) differed on a sample but not for {AbilityGridPersistenceSeconds:F0}s at the end of the run, which is what a restatement of a changed ability list looks like from a sample taken while it is in flight.");
		}

		if (divergences.Count == 0) return;

		report.AddFailure($"{divergences.Count} command grid(s) still differed at the end of the run, so at least one screen offered options the map withheld from the other and nothing was going to heal it.");
		for (int index = 0; index < Math.Min(divergences.Count, 8); index++) report.AddSummaryLine($"  {divergences[index]}");
	}

	private static List<AbilityGridPair> PairAbilityGridRecords(List<AbilityGridRecord> clientUnitRecords, List<AbilityGridRecord> hostUnitRecords)
	{
		List<AbilityGridPair> pairs = new();
		for (int index = 0; index < clientUnitRecords.Count; index++)
		{
			AbilityGridRecord clientRecord = clientUnitRecords[index];
			AbilityGridRecord nearest = default;
			float nearestDistance = float.MaxValue;
			for (int hostIndex = 0; hostIndex < hostUnitRecords.Count; hostIndex++)
			{
				float distance = Math.Abs(hostUnitRecords[hostIndex].Time - clientRecord.Time);
				if (distance >= nearestDistance) continue;

				nearestDistance = distance;
				nearest = hostUnitRecords[hostIndex];
			}

			if (nearestDistance > AbilityGridMatchWindowSeconds) continue;

			pairs.Add(new AbilityGridPair(clientRecord, nearest));
		}

		return pairs;
	}

	private static bool Agrees(AbilityGridPair pair) => pair.Client.Visible == pair.Host.Visible && pair.Client.BuildVisible == pair.Host.BuildVisible;

	private static string DescribeCount(string ids) => ids.Split('|', StringSplitOptions.RemoveEmptyEntries).Length.ToString(CultureInfo.InvariantCulture);

	private static Dictionary<string, List<AbilityGridRecord>> ReadAbilityGridRecords(string logPath)
	{
		var records = new Dictionary<string, List<AbilityGridRecord>>(StringComparer.Ordinal);
		if (!File.Exists(logPath)) return records;

		foreach (string line in File.ReadLines(logPath))
		{
			if (!line.Contains("[ABILITY_DUMP]", StringComparison.Ordinal)) continue;

			float time = ReadFloatField(line, "time=");
			int serverEntityId = (int)ReadFloatField(line, "server=");
			string unitType = ReadTextField(line, "type=");
			string visible = ReadTextField(line, "visible=");
			string buildVisible = ReadTextField(line, "buildVisibleIds=");
			int buildOptionCount = (int)ReadFloatField(line, "buildOptions=");
			if (unitType.Length == 0) continue;

			string key = $"{unitType}#{serverEntityId.ToString(CultureInfo.InvariantCulture)}";
			if (!records.TryGetValue(key, out List<AbilityGridRecord>? unitRecords))
			{
				unitRecords = new List<AbilityGridRecord>();
				records[key] = unitRecords;
			}

			unitRecords.Add(new AbilityGridRecord(time, serverEntityId, unitType, visible, buildVisible, buildOptionCount));
		}

		return records;
	}

	private static float ReadFloatField(string line, string field)
	{
		int start = line.IndexOf(field, StringComparison.Ordinal);
		if (start < 0) return 0f;

		start += field.Length;
		int end = line.IndexOf(' ', start);
		if (end < 0) end = line.Length;

		return float.TryParse(line.AsSpan(start, end - start), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ? value : 0f;
	}

	private static string ReadTextField(string line, string field)
	{
		int start = line.IndexOf(field, StringComparison.Ordinal);
		if (start < 0) return string.Empty;

		start += field.Length;
		int end = line.IndexOf(' ', start);
		if (end < 0) end = line.Length;

		return line.Substring(start, end - start);
	}
}
