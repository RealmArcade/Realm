using System.Diagnostics;
using System.Globalization;
using System.Text;
using Realm.Ecs.AI.Policy;
using Realm.Ecs.AI.Training;
using Realm.Tools.MatchRunner;

Console.OutputEncoding = Encoding.UTF8;

MatchRunOptions options;
try
{
	options = MatchRunOptions.Parse(args);
}
catch (ArgumentException exception)
{
	Console.Error.WriteLine(exception.Message);
	Console.Error.WriteLine();
	Console.Error.WriteLine(MatchRunOptions.Usage);
	return 2;
}

if (options.ShowHelp)
{
	Console.WriteLine(MatchRunOptions.Usage);
	return 0;
}

if (!string.IsNullOrWhiteSpace(options.BalanceInputPath))
{
	string balanceInputPath = Path.GetFullPath(options.BalanceInputPath);
	List<string> balanceLines = Directory.Exists(balanceInputPath)
		? ReadCorpusDirectory(balanceInputPath)
		: File.ReadAllLines(balanceInputPath).Where(line => line.Length > 0).ToList();

	string reportPath = options.BalanceReportPath
		?? (Directory.Exists(balanceInputPath)
			? Path.Combine(balanceInputPath, "balance.md")
			: balanceInputPath + ".balance.md");

	string digest = BalanceReport.Write(balanceLines, options, reportPath);
	Console.WriteLine($"analysed {balanceLines.Count} line(s) of {balanceInputPath}");
	Console.WriteLine($"balance: {reportPath}");
	Console.WriteLine(digest);
	return 0;
}

static List<string> ReadCorpusDirectory(string directory)
{
	var lines = new List<string>();
	foreach (string file in Directory.GetFiles(directory, "*.jsonl").Order(StringComparer.Ordinal))
	{
		if (file.Contains(".parts-", StringComparison.Ordinal)) continue;
		lines.AddRange(File.ReadAllLines(file).Where(line => line.Length > 0));
	}

	return lines;
}

if (options.DecisionArms)
{
	return DecisionBalance.Run(options, Path.GetFullPath(options.OutputPath));
}

if (options.Train)
{
	if (options.TrainPublish)
	{
		return PublishPipeline.Run(options);
	}

	TrainingRunResult result = MatchTrainer.Train(options);
	BotProfile profile = result.Profile;
	string profilePath = options.TrainOutputPath ?? Path.Combine(options.MapPath, $"{profile.MapName}_bot.json");
	string profileDirectory = Path.GetDirectoryName(Path.GetFullPath(profilePath)) ?? Directory.GetCurrentDirectory();
	Directory.CreateDirectory(profileDirectory);
	File.WriteAllText(profilePath, profile.ToJson(), new UTF8Encoding(false));

	string manifestPath = Path.ChangeExtension(profilePath, ".run.json");
	File.WriteAllText(manifestPath, MatchTrainer.BuildManifest(options, result, profilePath), new UTF8Encoding(false));

	Console.WriteLine($"trained profile: {profilePath}");
	Console.WriteLine($"run manifest:    {manifestPath}");
	Console.WriteLine($"win rate against the factory profile {profile.FitnessScore:F3} on {Math.Max(options.TrainEvaluations, SelfPlayTrainer.MinimumValidationCandidates)} held-out seeds after {profile.TrainedEpochs} generation(s)");
	Console.WriteLine($"evaluation matches: {result.PlayedEvaluations} played, {result.FailedEvaluations} failed in {result.WallClockSeconds:F1}s");
	Console.WriteLine($"reward: {result.RewardShaping}{(result.Curriculum.Length > 0 ? " · " + result.Curriculum : string.Empty)}{(result.TeacherPayload != null ? " · teacher " + result.TeacherPayload : string.Empty)}");
	if (result.SmokeTestOnly) Console.WriteLine($"this run is a smoke test: {options.TrainEvaluations} evaluation(s) per candidate, recommendation {MatchRunOptions.RecommendedEvaluationsPerCandidate}");

	return 0;
}

bool isChild = string.Equals(Environment.GetEnvironmentVariable("REALM_MATCH_RUNNER_CHILD"), "1", StringComparison.Ordinal);
string outputPath = Path.GetFullPath(options.OutputPath);
string outputDirectory = Path.GetDirectoryName(outputPath) ?? Directory.GetCurrentDirectory();
Directory.CreateDirectory(outputDirectory);

if (isChild)
{
	var childFailures = new List<string>();
	PlaySeeds([options.SeedStart], options, string.Empty, outputPath, childFailures);
	return childFailures.Count > 0 ? 1 : 0;
}

string partsDirectory = Path.Combine(outputDirectory, $"{Path.GetFileName(outputPath)}.parts-{Environment.ProcessId}");
Directory.CreateDirectory(partsDirectory);

var clock = Stopwatch.StartNew();
List<string> failureSeeds = new();

if (options.SeedCount == 1)
{
	PlaySeeds([options.SeedStart], options, partsDirectory, outputPath, failureSeeds);
}
else
{
	PlayInChildProcesses(options, partsDirectory, failureSeeds);
}

List<string> outcomeLines = MergeParts(options, partsDirectory);
File.WriteAllLines(outputPath, outcomeLines, new UTF8Encoding(false));

double wallClockSeconds = clock.Elapsed.TotalSeconds;
string summary = MatchBatchSummary.Build(outcomeLines, options, wallClockSeconds, options.SeedCount == 1 ? 1 : options.Parallel);
string summaryPath = outputPath + ".summary.json";
File.WriteAllText(summaryPath, summary, new UTF8Encoding(false));

string balancePath = options.BalanceReportPath ?? outputPath + ".balance.md";
string balanceDigest = options.Balance ? BalanceReport.Write(outcomeLines, options, balancePath) : string.Empty;

if (!isChild)
{
	Console.WriteLine($"played {outcomeLines.Count - failureSeeds.Count} match(es) of seeds {options.SeedStart}-{options.SeedEnd} in {wallClockSeconds:F2}s");
	Console.WriteLine($"outcomes: {outputPath}");
	Console.WriteLine($"summary:  {summaryPath}");

	if (options.Balance)
	{
		Console.WriteLine($"balance:  {balancePath}");
		Console.WriteLine(balanceDigest);
	}
}

Directory.Delete(partsDirectory, recursive: true);
return failureSeeds.Count > 0 ? 1 : 0;

static void PlaySeeds(IReadOnlyList<int> seeds, MatchRunOptions options, string partsDirectory, string directOutputPath, List<string> failureSeeds)
{
	foreach (int seed in seeds)
	{
		string partPath = partsDirectory.Length == 0 ? directOutputPath : Path.Combine(partsDirectory, $"{seed}.jsonl");
		try
		{
			var outcome = MatchPlayer.Run(options, seed, null, options.AuthorityLogPath);
			File.WriteAllText(partPath, outcome.ToJsonLine(), new UTF8Encoding(false));
			Console.WriteLine($"seed {seed}: finished with {outcome.EndReason}, winner {outcome.WinnerSeat}");
		}
		catch (Exception exception)
		{
			lock (failureSeeds) failureSeeds.Add(seed.ToString(CultureInfo.InvariantCulture));
			File.WriteAllText(partPath, MatchBatchSummary.BuildErrorLine(seed, $"{exception.GetType().Name}: {exception.Message}"), new UTF8Encoding(false));
			Console.Error.WriteLine($"seed {seed}: failed with {exception.GetType().Name}: {exception.Message}");
		}
	}
}

static void PlayInChildProcesses(MatchRunOptions options, string partsDirectory, List<string> failureSeeds)
{
	string processPath = Environment.ProcessPath ?? "dotnet";
	bool runsThroughDotnet = string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase);
	string assemblyPath = typeof(MatchRunOptions).Assembly.Location;

	using var throttle = new SemaphoreSlim(options.Parallel);
	var tasks = new List<Task>();

	for (int seed = options.SeedStart; seed <= options.SeedEnd; seed++)
	{
		int capturedSeed = seed;
		throttle.Wait();
		tasks.Add(Task.Run(() =>
		{
			try
			{
				var start = new ProcessStartInfo(processPath)
				{
					UseShellExecute = false,
					RedirectStandardOutput = true,
					RedirectStandardError = true,
					Environment = { ["REALM_MATCH_RUNNER_CHILD"] = "1" }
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
				start.ArgumentList.Add($"{capturedSeed}-{capturedSeed}");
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

				if (!options.EngineDefaults) start.ArgumentList.Add("--no-engine-defaults");
				foreach (string family in options.DisabledDecisionFamilies)
				{
					start.ArgumentList.Add("--disable-decision-family");
					start.ArgumentList.Add(family);
				}

				foreach (KeyValuePair<int, List<string>> seatFamilies in options.SeatDisabledDecisionFamilies)
				{
					foreach (string family in seatFamilies.Value)
					{
						start.ArgumentList.Add("--seat-disable-family");
						start.ArgumentList.Add($"{seatFamilies.Key}={family}");
					}
				}

				start.ArgumentList.Add("--output");
				start.ArgumentList.Add(Path.Combine(partsDirectory, $"{capturedSeed}.jsonl"));

				using Process process = Process.Start(start) ?? throw new InvalidOperationException($"could not start the runner for seed {capturedSeed}");
				Task<string> childOutput = process.StandardOutput.ReadToEndAsync();
				Task<string> childError = process.StandardError.ReadToEndAsync();
				process.WaitForExit();
				string errorText = childError.GetAwaiter().GetResult();
				childOutput.GetAwaiter().GetResult();
				if (process.ExitCode != 0)
				{
					if (errorText.Length > 0) Console.Error.WriteLine($"seed {capturedSeed}: {errorText.Trim()}");
					lock (failureSeeds) failureSeeds.Add(capturedSeed.ToString(CultureInfo.InvariantCulture));
				}
			}
			finally
			{
				throttle.Release();
			}
		}));
	}

	Task.WaitAll(tasks.ToArray());
}

static List<string> MergeParts(MatchRunOptions options, string partsDirectory)
{
	var lines = new List<string>(options.SeedCount);
	for (int seed = options.SeedStart; seed <= options.SeedEnd; seed++)
	{
		string partPath = Path.Combine(partsDirectory, $"{seed}.jsonl");
		if (!File.Exists(partPath))
		{
			lines.Add(MatchBatchSummary.BuildErrorLine(seed, "the runner process for this seed ended without an outcome"));
			continue;
		}

		int lineCountBeforePart = lines.Count;
		foreach (string line in File.ReadAllLines(partPath))
		{
			if (line.Length > 0) lines.Add(line);
		}

		if (lines.Count == lineCountBeforePart)
		{
			lines.Add(MatchBatchSummary.BuildErrorLine(seed, "the runner process for this seed wrote no outcome"));
		}
	}

	return lines;
}
