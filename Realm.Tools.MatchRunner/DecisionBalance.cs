using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Realm.Tools.MatchRunner;

/// <summary>
/// Plays a controlled A/B of one decision family on the same map, seats, policy, seed window and match count, and
/// reports the marginal effect per grouping key. The two arms run as separate black-box batches of the runner, so the
/// measured family cannot leak into the arm that is supposed to be without it.
/// </summary>
public static class DecisionBalance
{
	public static readonly string[] DefaultDecisionFamilies = { "ability/", "unit/" };

	public static int Run(MatchRunOptions options, string outputPath)
	{
		string[] families = options.DecisionFamilies.Count > 0 ? options.DecisionFamilies.ToArray() : DefaultDecisionFamilies;
		int firstSeed = options.SeedStart;
		int lastSeed = options.SeedStart + options.DecisionAbMatches - 1;

		string workspace = Path.Combine(Path.GetTempPath(), "realm-match-runner", $"decision-ab-{Environment.ProcessId}");
		Directory.CreateDirectory(workspace);

					try
			{
				string firstOrientationPath = Path.Combine(workspace, "seat-one-family.jsonl");
				string secondOrientationPath = Path.Combine(workspace, "seat-two-family.jsonl");

				Console.WriteLine($"decision A/B: families {string.Join(", ", families)} · seeds {firstSeed}-{lastSeed} · {options.DecisionAbMatches} match(es) per orientation · the family is seated against itself");
				(double firstSeconds, int firstFailures) = PlayArm(options, firstSeed, lastSeed, firstOrientationPath, families, disabledSeat: 2, Path.Combine(workspace, "seat-one-family.log"));
				(double secondSeconds, int secondFailures) = PlayArm(options, firstSeed, lastSeed, secondOrientationPath, families, disabledSeat: 1, Path.Combine(workspace, "seat-two-family.log"));

				List<string> firstLines = ReadLines(firstOrientationPath);
				List<string> secondLines = ReadLines(secondOrientationPath);
				string reportPath = outputPath + ".decisions.md";
				string digest = DecisionBalanceReport.Write(firstLines, 1, secondLines, 2, options, families, reportPath, firstSeconds, secondSeconds);

				Console.WriteLine($"orientation seat 1 keeps the family: {firstLines.Count} match(es) in {firstSeconds:F1}s ({firstLines.Count / Math.Max(0.001, firstSeconds):F2}/s)");
				Console.WriteLine($"orientation seat 2 keeps the family: {secondLines.Count} match(es) in {secondSeconds:F1}s ({secondLines.Count / Math.Max(0.001, secondSeconds):F2}/s)");
				Console.WriteLine($"decisions: {reportPath}");
				Console.WriteLine($"decisions json: {Path.ChangeExtension(reportPath, ".json")}");
				Console.WriteLine(digest);

				return firstFailures + secondFailures > 0 ? 1 : 0;
			}
		finally
		{
			TryDeleteDirectory(workspace);
		}
	}

	private static (double Seconds, int Failures) PlayArm(MatchRunOptions options, int firstSeed, int lastSeed, string outputPath, IReadOnlyList<string> disabledFamilies, int disabledSeat, string logPath)
	{
		string processPath = Environment.ProcessPath ?? "dotnet";
		bool runsThroughDotnet = string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase);
		string assemblyPath = typeof(MatchRunOptions).Assembly.Location;

		var start = new ProcessStartInfo(processPath)
		{
			UseShellExecute = false,
			RedirectStandardOutput = true,
			RedirectStandardError = true
		};

		if (runsThroughDotnet) start.ArgumentList.Add(assemblyPath);
		start.ArgumentList.Add("--map");
		start.ArgumentList.Add(options.MapPath);
		if (!string.IsNullOrWhiteSpace(options.WasmPath))
		{
			start.ArgumentList.Add("--wasm");
			start.ArgumentList.Add(options.WasmPath);
		}

		if (!string.IsNullOrWhiteSpace(options.DataProfilePath))
		{
			start.ArgumentList.Add("--data-profile");
			start.ArgumentList.Add(options.DataProfilePath);
		}

		start.ArgumentList.Add("--seed-range");
		start.ArgumentList.Add(string.Create(CultureInfo.InvariantCulture, $"{firstSeed}-{lastSeed}"));
		start.ArgumentList.Add("--seats");
		start.ArgumentList.Add(options.Seats.ToString(CultureInfo.InvariantCulture));
		start.ArgumentList.Add("--max-seconds");
		start.ArgumentList.Add(options.MaxSeconds.ToString("0.###", CultureInfo.InvariantCulture));
		start.ArgumentList.Add("--policy");
		start.ArgumentList.Add(options.Policy);
		foreach (KeyValuePair<int, string> seatPolicy in options.SeatPolicies)
		{
			start.ArgumentList.Add("--seat-policy");
			start.ArgumentList.Add($"{seatPolicy.Key}={seatPolicy.Value}");
		}

		start.ArgumentList.Add("--parallel");
		start.ArgumentList.Add(Math.Max(1, options.Parallel).ToString(CultureInfo.InvariantCulture));
		if (!options.EngineDefaults) start.ArgumentList.Add("--no-engine-defaults");
		for (int index = 0; index < disabledFamilies.Count; index++)
		{
			start.ArgumentList.Add("--seat-disable-family");
			start.ArgumentList.Add($"{disabledSeat}={disabledFamilies[index]}");
		}

		start.ArgumentList.Add("--output");
		start.ArgumentList.Add(outputPath);

		var clock = Stopwatch.StartNew();
		using Process process = Process.Start(start) ?? throw new InvalidOperationException("could not start the match runner for a decision arm");
		Task<string> standardOutputTask = process.StandardOutput.ReadToEndAsync();
		Task<string> standardErrorTask = process.StandardError.ReadToEndAsync();
		process.WaitForExit();
		string standardOutput = standardOutputTask.GetAwaiter().GetResult();
		string standardError = standardErrorTask.GetAwaiter().GetResult();
		clock.Stop();

		Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(logPath)) ?? Directory.GetCurrentDirectory());
		File.WriteAllText(logPath, standardOutput + Environment.NewLine + standardError, new UTF8Encoding(false));

		if (process.ExitCode != 0)
		{
			Console.Error.WriteLine($"a decision arm ended with exit code {process.ExitCode}: {Trim(standardError)}");
		}

		return (clock.Elapsed.TotalSeconds, process.ExitCode == 0 ? 0 : 1);
	}

	private static List<string> ReadLines(string path)
	{
		if (!File.Exists(path)) return new List<string>();
		return File.ReadAllLines(path).Where(line => line.Length > 0).ToList();
	}

	private static string Trim(string text)
	{
		string trimmed = text.Trim();
		if (trimmed.Length <= 400) return trimmed;
		return trimmed[^400..];
	}

	private static void TryDeleteDirectory(string directory)
	{
		try
		{
			if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}
}
