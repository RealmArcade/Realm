using System.Diagnostics;
using Realm.Shared.Generation.Workflows;

namespace Realm.Shared.Generation;

public static class WorkflowTiming
{
	private static readonly object SyncRoot = new();
	private static readonly Stopwatch Clock = Stopwatch.StartNew();

	public static long Start() => Stopwatch.GetTimestamp();

	public static double ElapsedMilliseconds(long startTimestamp) =>
		(Stopwatch.GetTimestamp() - startTimestamp) * 1000.0 / Stopwatch.Frequency;

	public static void Record(string stage, long startTimestamp, string detail = "", string? sessionId = null)
	{
		double milliseconds = ElapsedMilliseconds(startTimestamp);
		string detailText = string.IsNullOrEmpty(detail) ? string.Empty : $" | {detail}";
		WriteLine($"{Clock.Elapsed.TotalSeconds,9:F2}s | {stage} | {milliseconds,9:F1} ms{detailText}", sessionId);
	}

	public static void WriteLine(string line, string? sessionId = null)
	{
		Console.WriteLine($"[WorkflowTiming] {line}");
		AppendToSessionLog(line, sessionId);
	}

	public static void CaptureSubprocessLine(string line)
	{
		if (!line.Contains("[Timing]", StringComparison.Ordinal)) return;
		WriteLine($"subprocess | {line}");
	}

	private static void AppendToSessionLog(string line, string? sessionId)
	{
		string? resolvedSessionId = string.IsNullOrWhiteSpace(sessionId) ? AssetWorkflowQueue.CurrentSessionId : sessionId;
		if (string.IsNullOrWhiteSpace(resolvedSessionId)) return;
		try
		{
			lock (SyncRoot)
			{
				string directory = AssetWorkflowSessionStore.SessionDirectory(resolvedSessionId);
				Directory.CreateDirectory(directory);
				File.AppendAllText(Path.Combine(directory, "timings.log"), $"{line}\n");
			}
		}
		catch
		{
		}
	}
}
