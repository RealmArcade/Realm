using System.Numerics;
using System.Text.Json;
using Realm.Ecs;
using Realm.Ecs.AI;
using Realm.Ecs.AI.Affordances;
using Realm.Ecs.AI.Genres;
using Realm.Ecs.AI.Policy;
using Realm.Ecs.AI.Training;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Services;
using Realm.Shared;

namespace Realm.ListenServer;

public class ServerBots
{
	public const string DefaultGenreName = "rts";
	public const string CustomGenreName = "custom";
	public const string MapCandidateWeightsMismatchMarker = "map candidate weight mismatch";

	private readonly SimulationContext _context;
	private readonly string _mapName;
	private readonly string _dataDirectory;
	private readonly ServerLog _log;
	private readonly Dictionary<int, BotController> _controllers = new();
	private readonly Dictionary<int, List<GenericAffordance>> _customDecisionsPerPlayer = new();
	private readonly HashSet<int> _injectedPolicyPlayers = new();
	private readonly Dictionary<int, float> _mistakeChanceByPlayer = new();
	private readonly Dictionary<int, int> _mapCandidateFeatureCountByPlayer = new();
	private readonly HashSet<(int Player, int ProfileWeights, int Registered)> _reportedMapCandidateMismatch = new();
	private readonly HashSet<int> _reportedEmptyCandidates = new();
	private bool _engineDefaultsEnabled = true;
	private readonly List<string> _disabledDecisionFamilies = new();
	private readonly Dictionary<int, string[]> _seatDisabledDecisionFamilies = new();

	/// <summary>
	/// Asks the authority to run a command the engine cannot perform from ECS state alone, such as a cast the map
	/// script owns. Returns false when nothing accepted it.
	/// </summary>
	public AiScriptCommandExecutor? ScriptCommandRequested { get; set; }

	public ServerBots(SimulationContext context, string mapName, string dataDirectory, ServerLog log)
	{
		_context = context;
		_mapName = mapName;
		_dataDirectory = dataDirectory;
		_log = log;
	}

	public Action<int, string, string, Vector3, string>? CustomActionExecuted { get; set; }

	public void SetEngineDefaultsEnabled(bool enabled)
	{
		_engineDefaultsEnabled = enabled;
		foreach (BotController bot in _controllers.Values) bot.EngineDefaultsEnabled = enabled;
	}

	public void SetDisabledDecisionFamilies(IEnumerable<string>? groupingKeyPrefixes)
	{
		_disabledDecisionFamilies.Clear();
		if (groupingKeyPrefixes != null)
		{
			foreach (string prefix in groupingKeyPrefixes)
			{
				if (!string.IsNullOrWhiteSpace(prefix)) _disabledDecisionFamilies.Add(prefix);
			}
		}

		foreach (KeyValuePair<int, BotController> controller in _controllers) ApplyControllerOptions(controller.Key, controller.Value);
	}

	/// <summary>
	/// Drops, for one seat only, the candidates whose grouping key starts with these prefixes. The decision A/B uses it
	/// to seat the measured family against itself: the same match is then a controlled comparison instead of two
	/// symmetric seats.
	/// </summary>
	public void SetSeatDisabledDecisionFamilies(int playerIndex, IEnumerable<string>? groupingKeyPrefixes)
	{
		if (groupingKeyPrefixes == null)
		{
			_seatDisabledDecisionFamilies.Remove(playerIndex);
		}
		else
		{
			_seatDisabledDecisionFamilies[playerIndex] = groupingKeyPrefixes.Where(prefix => !string.IsNullOrWhiteSpace(prefix)).ToArray();
		}

		foreach (KeyValuePair<int, BotController> controller in _controllers) ApplyControllerOptions(controller.Key, controller.Value);
	}

	public void Step(float deltaSeconds)
	{
		for (int playerIndex = 0; playerIndex < ScriptPlayersState.SlotCount; playerIndex++)
		{
			if (!IsComputerControlled(playerIndex)) continue;

			if (!_controllers.TryGetValue(playerIndex, out BotController? bot))
			{
				bot = CreateDefaultController(playerIndex);
				_controllers[playerIndex] = bot;
			}

			ReportMapCandidateWeightsMismatch(playerIndex, bot);
			bot.Tick(_context.World, playerIndex, deltaSeconds);
			ReportEmptyCandidates(playerIndex, bot);
		}
	}

	public bool IsComputerControlled(int playerIndex)
	{
		Entity worldEntity = _context.WorldEntity;
		if (worldEntity == Entity.Null || !_context.World.IsAlive(worldEntity)) return false;
		if (!_context.World.Has<ScriptPlayersState>(worldEntity)) return false;

		ScriptPlayersState players = _context.World.Get<ScriptPlayersState>(worldEntity);
		return players.IsValidSlot(playerIndex) && players.Get(playerIndex).IsComputer;
	}

	public void SetProfile(int playerIndex, string profileJson)
	{
		if (string.IsNullOrWhiteSpace(profileJson)) return;

		BotProfile profile;
		try
		{
			profile = BotProfile.FromJson(profileJson);
		}
		catch (JsonException exception)
		{
			_log.Write($"a map handed player {playerIndex} a bot profile this build cannot read: {exception.Message}");
			return;
		}

		FeatureSchema schema = BotProfileSchema.Resolve(AiGenreRegistry.Get(profile.Genre));
		ProfileSchemaValidation validation = BotProfileSchema.Validate(profile, schema);
		if (!validation.Usable)
		{
			_log.Write($"player {playerIndex} handed a profile this build refuses: {validation.Reason}");
			return;
		}

		BotController bot = GetOrCreateController(playerIndex, profile);
		bot.LoadProfile(profile);
		ReportProfileWeightsRejection(playerIndex, bot);
		if (!_injectedPolicyPlayers.Contains(playerIndex))
		{
			bot.DecisionPolicy = new LinearUtilityDecisionPolicy();
		}

		ApplyHandicap(playerIndex, bot);
		_log.Write($"player {playerIndex} now plays the profile the map handed it");
	}

	public void SetDecisionPolicy(int playerIndex, IBotDecisionPolicy policy)
	{
		if (policy == null) return;

		BotController bot = GetOrCreateController(playerIndex, BotProfile.CreateDefault(_mapName, DefaultGenreName));
		bot.DecisionPolicy = policy;
		_injectedPolicyPlayers.Add(playerIndex);
		_log.Write($"player {playerIndex} now decides through an injected policy");
	}

	/// <summary>
	/// The per-decision counters of one seat, keyed by the stable grouping id, which is what a balance run reads.
	/// </summary>
	public IReadOnlyList<DecisionCount> DecisionSnapshot(int playerIndex)
	{
		return _controllers.TryGetValue(playerIndex, out BotController? bot) ? bot.Telemetry.Snapshot() : Array.Empty<DecisionCount>();
	}

	/// <summary>
	/// What this seat's decisions cost: candidates per decision, the decision itself and the engine enumeration's scan,
	/// so the match outcome states the cost of the command enumeration that Phase 2 added.
	/// </summary>
	public DecisionCostSnapshot DecisionCosts(int playerIndex)
	{
		return _controllers.TryGetValue(playerIndex, out BotController? bot) ? bot.DecisionCosts() : default;
	}

	public string GetProfile(int playerIndex)
	{
		return _controllers.TryGetValue(playerIndex, out BotController? bot) ? bot.Profile.ToJson() : string.Empty;
	}

	public void SetHandicap(int playerIndex, float mistakeChance)
	{
		float clamped = Math.Clamp(mistakeChance, 0.0f, 1.0f);
		_mistakeChanceByPlayer[playerIndex] = clamped;
		if (_controllers.TryGetValue(playerIndex, out BotController? bot)) bot.MistakeChance = clamped;
	}

	private void ApplyHandicap(int playerIndex, BotController bot)
	{
		if (_mistakeChanceByPlayer.TryGetValue(playerIndex, out float mistakeChance)) bot.MistakeChance = mistakeChance;
	}

	public void SetGenre(int playerIndex, string genreName, string? configJson)
	{
		if (string.IsNullOrWhiteSpace(genreName)) return;

		IAiGenreProvider genre = AiGenreRegistry.Get(genreName);
		ConfigureGenre(genre, configJson, playerIndex);

		if (_controllers.TryGetValue(playerIndex, out BotController? bot))
		{
			bot.GenreProvider = genre;
			bot.LoadProfile(genre.CreateDefaultProfile(_mapName));
			ApplyHandicap(playerIndex, bot);
			ApplyGenreDefaultPolicy(playerIndex, genreName, bot);
			LoadSavedProfile(playerIndex, bot);
			AttachMapCandidates(playerIndex, bot);
			ApplyControllerOptions(playerIndex, bot);
			_log.Write($"player {playerIndex} now plays the '{genreName}' genre");
			return;
		}

					var created = new BotController(playerIndex, genre.CreateDefaultProfile(_mapName), genre, _context.MapRules);
			created.CustomActionCallback = AnnounceCustomAction;
			created.ScriptCommandExecutor = ExecuteScriptCommand;
			ApplyGenreDefaultPolicy(playerIndex, genreName, created);
			LoadSavedProfile(playerIndex, created);
			ApplyHandicap(playerIndex, created);
			AttachMapCandidates(playerIndex, created);
			ApplyControllerOptions(playerIndex, created);
			_controllers[playerIndex] = created;
		_log.Write($"player {playerIndex} seated with the '{genreName}' genre");
	}

	private void ApplyGenreDefaultPolicy(int playerIndex, string genreName, BotController bot)
	{
		if (!string.Equals(genreName, CustomGenreName, StringComparison.OrdinalIgnoreCase)) return;
		if (_injectedPolicyPlayers.Contains(playerIndex)) return;

		bot.DecisionPolicy = new UniformRandomDecisionPolicy();
	}

	public string GetGenre(int playerIndex)
	{
		return _controllers.TryGetValue(playerIndex, out BotController? bot) ? bot.GenreProvider.GenreName : DefaultGenreName;
	}

	public void RegisterCustomDecision(int playerIndex, string actionId, string intent, float[] featureVector, Vector3 position, string payload)
	{
		if (!_customDecisionsPerPlayer.TryGetValue(playerIndex, out List<GenericAffordance>? decisions))
		{
			decisions = new List<GenericAffordance>();
			_customDecisionsPerPlayer[playerIndex] = decisions;
		}

		if (!Enum.TryParse(intent, true, out CommandIntent commandIntent) || !Enum.IsDefined(commandIntent))
		{
			_log.Write($"player {playerIndex} registered a bot decision with an intent this build does not know: '{intent}'");
			return;
		}

		if (featureVector == null || featureVector.Length == 0)
		{
			_log.Write($"player {playerIndex} registered the bot decision '{actionId}' with no feature vector; it was dropped");
			return;
		}

		if (string.IsNullOrWhiteSpace(actionId))
		{
			_log.Write($"player {playerIndex} registered a bot decision without an action id; it was dropped");
			return;
		}

		decisions.Add(new GenericAffordance(Entity.Null, commandIntent, Entity.Null, position, actionId, payload, featureVector)
			.WithOrigin(AiCandidateOrigin.MapExtra));
		_mapCandidateFeatureCountByPlayer[playerIndex] = featureVector.Length;
		_reportedEmptyCandidates.Remove(playerIndex);
		ReportMapCandidateWeightsMismatch(playerIndex);
	}

	public int MapCandidateFeatureCount(int playerIndex)
	{
		return _mapCandidateFeatureCountByPlayer.TryGetValue(playerIndex, out int count) ? count : 0;
	}

	public void ClearCustomDecisions(int playerIndex)
	{
		if (_customDecisionsPerPlayer.TryGetValue(playerIndex, out List<GenericAffordance>? decisions)) decisions.Clear();
	}

	public void ForgetPlayer(int playerIndex)
	{
		_controllers.Remove(playerIndex);
		_customDecisionsPerPlayer.Remove(playerIndex);
		_mapCandidateFeatureCountByPlayer.Remove(playerIndex);
		_reportedEmptyCandidates.Remove(playerIndex);
		_reportedMapCandidateMismatch.RemoveWhere(reported => reported.Player == playerIndex);
	}

	private void ReportProfileWeightsRejection(int playerIndex, BotController bot)
	{
		if (bot.ProfileSchemaStatus != ProfileSchemaStatus.Legacy) return;

		_log.Write($"player {playerIndex} {bot.ProfileSchemaReason}");
	}

	private void ReportEmptyCandidates(int playerIndex, BotController bot)
	{
		if (bot.ConsecutiveEmptyScans < 5) return;
		if (!_reportedEmptyCandidates.Add(playerIndex)) return;

		_log.Write($"player {playerIndex} has had no candidate action for {bot.ConsecutiveEmptyScans} consecutive decisions; the engine enumeration and the '{bot.GenreProvider.GenreName}' genre both came back empty");
	}

	private void ApplyControllerOptions(int playerIndex, BotController bot)
	{
		bot.EngineDefaultsEnabled = _engineDefaultsEnabled;
		string[] disabled = DisabledPrefixesFor(playerIndex);
		bot.CandidateFilter = disabled.Length == 0 ? null : candidate => !MatchesDisabledFamily(candidate, disabled);
	}

	private string[] DisabledPrefixesFor(int playerIndex)
	{
		if (!_seatDisabledDecisionFamilies.TryGetValue(playerIndex, out string[]? seatPrefixes) || seatPrefixes.Length == 0)
		{
			return _disabledDecisionFamilies.Count == 0 ? Array.Empty<string>() : _disabledDecisionFamilies.ToArray();
		}

		var combined = new List<string>(_disabledDecisionFamilies.Count + seatPrefixes.Length);
		combined.AddRange(_disabledDecisionFamilies);
		combined.AddRange(seatPrefixes);
		return combined.ToArray();
	}

	private static bool MatchesDisabledFamily(GenericAffordance candidate, string[] disabledPrefixes)
	{
		string key = DecisionTelemetry.KeyOf(candidate);
		for (int index = 0; index < disabledPrefixes.Length; index++)
		{
			if (key.StartsWith(disabledPrefixes[index], StringComparison.OrdinalIgnoreCase)) return true;
		}

		return false;
	}

	private bool ExecuteScriptCommand(int playerIndex, Entity source, string actionId, string templateId, Vector3 position, CommandIntent intent)
	{
		return ScriptCommandRequested != null && ScriptCommandRequested(playerIndex, source, actionId, templateId, position, intent);
	}

	private void ReportMapCandidateWeightsMismatch(int playerIndex, BotController? bot = null)
	{
		if (!_mapCandidateFeatureCountByPlayer.TryGetValue(playerIndex, out int registeredFeatures)) return;
		if (bot == null && !_controllers.TryGetValue(playerIndex, out bot)) return;

		int profileWeights = bot.MapCandidateWeights.Length;
		if (profileWeights == 0 || profileWeights == registeredFeatures) return;
		if (!_reportedMapCandidateMismatch.Add((playerIndex, profileWeights, registeredFeatures))) return;

		_log.Write($"{MapCandidateWeightsMismatchMarker}: player {playerIndex} carries {profileWeights} map candidate weight(s) but the map registered {registeredFeatures} feature(s) per candidate; the bot is scoring them with equal weights instead of the trained ones");
	}

	public static string Train(string mapName, int generations, int populationSize, int matchesPerEvaluation, string genre, int seed = 0)
	{
		IAiGenreProvider provider = AiGenreRegistry.Get(genre);
		var trainer = new SelfPlayTrainer();
		return trainer.TrainSelfPlay(mapName, generations, populationSize, matchesPerEvaluation, genreProvider: provider, seed: seed, gameBuildNumber: RealmVersion.GameBuildNumber).ToJson();
	}

	public bool LoadSavedProfile(int playerIndex, BotController bot)
	{
		string path = Path.Combine(_dataDirectory, $"{_mapName}_bot.json");
		if (!File.Exists(path)) return false;

		try
		{
			BotProfile profile = BotProfile.FromJson(File.ReadAllText(path));
			FeatureSchema schema = BotProfileSchema.Resolve(AiGenreRegistry.Get(profile.Genre));
			ProfileSchemaValidation validation = BotProfileSchema.Validate(profile, schema);
			if (!validation.Usable)
			{
				_log.Write($"the saved profile '{path}' was rejected: {validation.Reason}. The seat falls back to the genre defaults");
				return false;
			}

			bot.LoadProfile(profile);
			ReportProfileWeightsRejection(playerIndex, bot);
			bot.DecisionPolicy = new LinearUtilityDecisionPolicy();
			ApplyHandicap(playerIndex, bot);
			_log.Write($"player {playerIndex} plays the profile saved as '{path}'");
			return true;
		}
		catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
		{
			_log.Write($"could not read the saved bot profile '{path}': {exception.Message}");
			return false;
		}
	}

	private BotController CreateDefaultController(int playerIndex)
	{
		var bot = new BotController(playerIndex, null, null, _context.MapRules);
		bot.CustomActionCallback = AnnounceCustomAction;
		bot.ScriptCommandExecutor = ExecuteScriptCommand;
		LoadSavedProfile(playerIndex, bot);
		ApplyHandicap(playerIndex, bot);
		AttachMapCandidates(playerIndex, bot);
		ApplyControllerOptions(playerIndex, bot);
		return bot;
	}

	private BotController GetOrCreateController(int playerIndex, BotProfile profile)
	{
		if (_controllers.TryGetValue(playerIndex, out BotController? existing)) return existing;

		var created = new BotController(playerIndex, profile, null, _context.MapRules);
		created.CustomActionCallback = AnnounceCustomAction;
		created.ScriptCommandExecutor = ExecuteScriptCommand;
		_controllers[playerIndex] = created;
		ApplyHandicap(playerIndex, created);
		AttachMapCandidates(playerIndex, created);
		ApplyControllerOptions(playerIndex, created);
		return created;
	}

	private void AttachMapCandidates(int playerIndex, BotController bot)
	{
		bot.MapCandidateSource = () => GetCustomDecisions(playerIndex);
	}

	private List<GenericAffordance>? GetCustomDecisions(int playerIndex)
	{
		return _customDecisionsPerPlayer.TryGetValue(playerIndex, out List<GenericAffordance>? decisions) ? decisions : null;
	}

	private void AnnounceCustomAction(int playerIndex, string actionId, Vector3 position, string intent, string payload)
	{
		CustomActionExecuted?.Invoke(playerIndex, actionId, intent, position, payload);
		ClearCustomDecisions(playerIndex);
	}

	private void ConfigureGenre(IAiGenreProvider genre, string? configJson, int playerIndex)
	{
		if (string.IsNullOrWhiteSpace(configJson)) return;

		try
		{
			Dictionary<string, string>? parameters = JsonSerializer.Deserialize<Dictionary<string, string>>(configJson);
			if (parameters != null) genre.ConfigureFromParameters(parameters);
		}
		catch (JsonException exception)
		{
			_log.Write($"player {playerIndex} was given a genre configuration this build cannot read, so the genre keeps its defaults: {exception.Message}");
		}
	}

}
