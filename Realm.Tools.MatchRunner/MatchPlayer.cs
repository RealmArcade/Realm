using System.Text.Json;
using Realm.Ecs.AI.Policy;
using Realm.Ecs.AI.Simulation;
using Realm.ListenServer;
using Realm.Shared.Diagnostics;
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

			var chats = options.Chats.OrderBy(chat => chat.AtSeconds).ToArray();
			int nextChat = 0;

			long maximumTicks = (long)Math.Ceiling(options.MaxSeconds * MatchTiming.SimulationTickRateHz);
			long ticks = 0;
			while (!simulation.IsGameOver && ticks < maximumTicks)
			{
				while (nextChat < chats.Length && chats[nextChat].AtSeconds <= (float)simulation.MatchSeconds)
				{
					MatchRunOptions.ChatLine chat = chats[nextChat++];
					simulation.ScriptApi.RaisePlayerChatMessage(chat.Slot, chat.Message);
				}

				long stepStarted = LagProbe.IsEnabled ? LagProbe.Timestamp() : 0L;
				long allocatedBefore = LagProbe.IsEnabled ? GC.GetAllocatedBytesForCurrentThread() : 0L;

				simulation.Step();
				ticks++;

				// The same two readings the authority reports when a match is probed, taken around the one call a headless
				// match spends its time in. Without them a headless run can say what a match produced but not what a tick cost.
				if (stepStarted != 0L)
				{
					LagProbe.Add(LagStage.AuthoritySimulateMilliseconds, LagProbe.ElapsedMilliseconds(stepStarted));
					LagProbe.Add(LagStage.AuthorityAllocatedKilobytesPerTick, (GC.GetAllocatedBytesForCurrentThread() - allocatedBefore) / 1024d);
				}
			}

			botsObserver?.Invoke(simulation.ScriptApi.Bots);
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

			if (profile.Weights == null || profile.Weights.Length != 8)
			{
				throw new ArgumentException($"seat {seat} was given the profile '{profilePath}' and it does not carry the eight weights a custom genre scores");
			}

			bots.SetProfile(seat, json);
			bots.SetDecisionPolicy(seat, new LinearUtilityDecisionPolicy());
			return;
		}

		throw new ArgumentException($"seat {seat} was given the policy '{policy}', which is not uniform, fixed:<payload>, fixed-once:<payload>, random-payload:<prefix> or profile:<path>");
	}
}
