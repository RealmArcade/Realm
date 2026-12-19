using System.Text.Json;
using Realm.Ecs.AI.Affordances;
using Realm.Ecs.AI.Genres;
using Realm.Ecs.AI.Policy;
using Realm.Ecs.AI.Training;
using Realm.Ecs.AI.Simulation;
using Realm.ListenServer;
using Realm.Shared.Maps;
using Realm.Shared.Network;

namespace Realm.Tools.MatchRunner;

public static class MatchPlayer
{
	public static MatchOutcome Run(
		MatchRunOptions options,
		int seed,
		float[]? seatOneWeights = null,
		string? authorityLogPath = null,
		Action<ServerBots>? botsObserver = null)
	{
		MatchRosterSeat[] roster = BuildRoster(options.Seats);
		string workDirectory = Path.Combine(Path.GetTempPath(), "realm-match-runner", $"{Environment.ProcessId}-{seed}");
		Directory.CreateDirectory(workDirectory);

		try
		{
			MatchOutcome outcome = Play(options, seed, seatOneWeights, roster, workDirectory, authorityLogPath, botsObserver);
			DeleteWorkDirectory(workDirectory);
			return outcome;
		}
		catch (Exception exception)
		{
			throw new InvalidOperationException($"{exception.Message} (the authority log of this match is at {workDirectory})", exception);
		}
	}

	private static void DeleteWorkDirectory(string workDirectory)
	{
		try
		{
			Directory.Delete(workDirectory, recursive: true);
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	private static MatchOutcome Play(
		MatchRunOptions options,
		int seed,
		float[]? seatOneWeights,
		MatchRosterSeat[] roster,
		string workDirectory,
		string? authorityLogPath,
		Action<ServerBots>? botsObserver)
	{
		LoadedMap map = MapWorldLoader.Load(options.MapPath, roster);
		string logPath = Path.Combine(workDirectory, "authority.log");
		var paths = ServerMatchPaths.ForMap(map, options.MapPath, Path.Combine(workDirectory, "data"), workDirectory);

		if (!string.IsNullOrWhiteSpace(options.DataProfilePath))
		{
			Directory.CreateDirectory(paths.DataDirectory);
			File.Copy(options.DataProfilePath, Path.Combine(paths.DataDirectory, $"{paths.MapName}_bot.json"), overwrite: true);
		}

		MatchOutcome outcome;
		using (var log = new ServerLog(logPath))
		using (var simulation = new ServerSimulation(
			map,
			paths,
			log,
			seed,
			cheatsEnabled: false,
			wasmDebug: false,
			mapWorkspacePath: null,
			roster: roster,
			hostPlayerSlot: 0,
			preparedScriptHost: null,
			scriptPathOverride: options.WasmPath))
		{
			ApplyPolicies(simulation, options, seatOneWeights);

			long maximumTicks = (long)Math.Ceiling(options.MaxSeconds * MatchTiming.SimulationTickRateHz);
			long ticks = 0;
			while (!simulation.IsGameOver && ticks < maximumTicks)
			{
				simulation.Step();
				ticks++;
			}

			botsObserver?.Invoke(simulation.ScriptApi.Bots);
			for (int seat = 1; seat <= options.Seats; seat++)
			{
				simulation.Metrics.RecordDecisionCounts(seat, simulation.ScriptApi.Bots.DecisionSnapshot(seat));
				simulation.Metrics.RecordDecisionCosts(seat, simulation.ScriptApi.Bots.DecisionCosts(seat));
			}

			string endReason = simulation.IsGameOver ? "victory" : "max-seconds";
			outcome = simulation.Metrics.BuildOutcome(
				paths.MapName,
				seed,
				options.MaxSeconds,
				simulation.IsGameOver,
				endReason,
				(float)simulation.MatchSeconds,
				options.Seats);
		}

		if (!string.IsNullOrWhiteSpace(authorityLogPath))
		{
			string destination = Path.GetFullPath(authorityLogPath);
			Directory.CreateDirectory(Path.GetDirectoryName(destination) ?? Directory.GetCurrentDirectory());
			File.Copy(logPath, destination, overwrite: true);
		}

		return outcome;
	}

	private static MatchRosterSeat[] BuildRoster(int seats)
	{
		var roster = new MatchRosterSeat[seats];
		for (int seat = 1; seat <= seats; seat++)
		{
			roster[seat - 1] = new MatchRosterSeat(seat, 0, $"Bot {seat}", seat, $"Team {seat}", IsComputer: true);
		}

		return roster;
	}

	private static void ApplyPolicies(ServerSimulation simulation, MatchRunOptions options, float[]? seatOneWeights)
	{
		ServerBots bots = simulation.ScriptApi.Bots;
		bots.SetEngineDefaultsEnabled(options.EngineDefaults);
		if (options.DisabledDecisionFamilies.Count > 0) bots.SetDisabledDecisionFamilies(options.DisabledDecisionFamilies);
		foreach (KeyValuePair<int, List<string>> seatFamilies in options.SeatDisabledDecisionFamilies)
		{
			bots.SetSeatDisabledDecisionFamilies(seatFamilies.Key, seatFamilies.Value);
		}

		for (int seat = 1; seat <= options.Seats; seat++)
		{
			if (seat == 1 && seatOneWeights != null)
			{
				ApplyWeights(bots, seat, seatOneWeights, options.TrainGenre);
				continue;
			}

			string policy = options.SeatPolicies.TryGetValue(seat, out string? seatPolicy) ? seatPolicy : options.Policy;
			ApplyPolicy(bots, seat, policy);
		}
	}

	private static void ApplyWeights(ServerBots bots, int seat, float[] weights, string genre)
	{
		var profile = new BotProfile
		{
			Genre = genre,
			MapName = "Training",
			ProfileId = "TrainingCandidate",
			Weights = weights
		};

		bots.SetProfile(seat, profile.ToJson());
		bots.SetDecisionPolicy(seat, new LinearUtilityDecisionPolicy());
	}

	private static void ApplyPolicy(ServerBots bots, int seat, string policy)
	{
		if (string.Equals(policy, "none", StringComparison.OrdinalIgnoreCase)) return;

		if (string.Equals(policy, "uniform", StringComparison.OrdinalIgnoreCase))
		{
			bots.SetDecisionPolicy(seat, new UniformRandomDecisionPolicy());
			return;
		}

		const string randomPayloadPrefix = "random-payload:";
		if (policy.StartsWith(randomPayloadPrefix, StringComparison.OrdinalIgnoreCase))
		{
			string payloadPrefix = policy[randomPayloadPrefix.Length..];
			if (payloadPrefix.Length == 0) throw new ArgumentException($"seat {seat} was given 'random-payload:' without the payload prefix to randomise");
			bots.SetDecisionPolicy(seat, new PayloadRandomDecisionPolicy(payloadPrefix, new LinearUtilityDecisionPolicy()));
			return;
		}

		const string fixedOncePrefix = "fixed-once:";
		if (policy.StartsWith(fixedOncePrefix, StringComparison.OrdinalIgnoreCase))
		{
			string oncePayloadId = policy[fixedOncePrefix.Length..];
			if (oncePayloadId.Length == 0) throw new ArgumentException($"seat {seat} was given 'fixed-once:' without the payload to prefer");
			bots.SetDecisionPolicy(seat, new FixedFirstPickDecisionPolicy(oncePayloadId, onlyFirstDecision: true));
			return;
		}

		const string fixedPrefix = "fixed:";
		if (policy.StartsWith(fixedPrefix, StringComparison.OrdinalIgnoreCase))
		{
			string payloadId = policy[fixedPrefix.Length..];
			if (payloadId.Length == 0) throw new ArgumentException($"seat {seat} was given 'fixed:' without the payload to prefer");
			bots.SetDecisionPolicy(seat, new FixedFirstPickDecisionPolicy(payloadId));
			return;
		}

		const string profileTeacherPrefix = "profile-teacher:";
		if (policy.StartsWith(profileTeacherPrefix, StringComparison.OrdinalIgnoreCase))
		{
			string spec = policy[profileTeacherPrefix.Length..];
			int separator = spec.LastIndexOf('@');
			if (separator <= 0 || separator == spec.Length - 1)
			{
				throw new ArgumentException($"seat {seat} was given 'profile-teacher:' without '<payload>@<profile>'", nameof(policy));
			}

			string teacherPayload = spec[..separator];
			string teacherProfilePath = spec[(separator + 1)..];
			if (!File.Exists(teacherProfilePath))
			{
				throw new ArgumentException($"seat {seat} was given the profile '{teacherProfilePath}' and there is no such file");
			}

			string teacherJson = File.ReadAllText(teacherProfilePath);
			bots.SetProfile(seat, teacherJson);
			bots.SetDecisionPolicy(seat, new TeacherDecisionPolicy(teacherPayload, new LinearUtilityDecisionPolicy()));
			return;
		}

		const string profilePrefix = "profile:";
		if (policy.StartsWith(profilePrefix, StringComparison.OrdinalIgnoreCase))
		{
			string profilePath = policy[profilePrefix.Length..];
			if (profilePath.Length == 0) throw new ArgumentException($"seat {seat} was given 'profile:' without the file to read");
			if (!File.Exists(profilePath)) throw new ArgumentException($"seat {seat} was given the profile '{profilePath}' and there is no such file");

			string json = File.ReadAllText(profilePath);
			BotProfile profile;
			try
			{
				profile = BotProfile.FromJson(json);
			}
			catch (JsonException exception)
			{
				throw new ArgumentException($"seat {seat} was given the profile '{profilePath}' and it cannot be read: {exception.Message}");
			}

			FeatureSchema profileSchema = BotProfileSchema.Resolve(AiGenreRegistry.Get(profile.Genre));
			ProfileSchemaValidation validation = BotProfileSchema.Validate(profile, profileSchema);
			if (!validation.Usable)
			{
				throw new ArgumentException($"seat {seat} was given the profile '{profilePath}' and this build refuses it: {validation.Reason}");
			}

			bots.SetProfile(seat, json);
			bots.SetDecisionPolicy(seat, new LinearUtilityDecisionPolicy());
			return;
		}

		throw new ArgumentException($"seat {seat} was given the policy '{policy}', which is not uniform, fixed:<payload>, fixed-once:<payload>, random-payload:<prefix> or profile:<path>");
	}
}
