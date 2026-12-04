using System.Diagnostics;
using System.Numerics;
using Realm.Ecs.AI.Affordances;
using Realm.Ecs.AI.Genres;
using Realm.Ecs.AI.Policy;
using Realm.Ecs.Services;

namespace Realm.Ecs.AI;

/// <summary>
/// One seat's brain: the profile it plays, the schema its weights were trained against, the providers its candidates
/// come from, the value model that ranks them, and the per-decision counters a balance run reads. Every decision is
/// scored against the schema of the candidate that carries it, so a genre vector and an engine vector never share a
/// meaning by accident.
/// </summary>
public class BotController
{
	private IAiGenreProvider _genreProvider = new StandardRtsGenreProvider();
	private IBotDecisionPolicy _decisionPolicy = new LinearUtilityDecisionPolicy();
	private readonly IBotDecisionPolicy _uniformPolicy = new UniformRandomDecisionPolicy();
	private readonly List<GenericAffordance> _candidateBuffer = new(96);
	private readonly Func<GenericAffordance, float[]> _weightsResolver;

	private BotProfile _profile = BotProfile.CreateDefault();
	private FeatureSchema _schema = FeatureSchemaCatalog.Rts;
	private IAiValueModel _valueModel = new LinearValueModel();
	private float[] _weights = Array.Empty<float>();
	private float[] _engineWeights = Array.Empty<float>();
	private float[] _mapCandidateWeights = Array.Empty<float>();
	private float[] _equalFeatureWeights = Array.Empty<float>();
	private float _decisionInterval = 1.0f;
	private float _aggressionMultiplier = 1.0f;
	private float _actionTemperature = 0.0f;
	private float _mistakeChance = 0.0f;
	private float _timer = 0.0f;
	private int _playerIndex;

	public BotController(int playerIndex = 0, BotProfile? profile = null, IAiGenreProvider? genreProvider = null, MapRulesCatalog? mapRules = null)
	{
		_playerIndex = playerIndex;
		_weightsResolver = WeightsFor;
		Providers = new AiDecisionProviderSet(new EngineCommandDecisionProvider(new AiCommandCatalogue(mapRules)));

		if (genreProvider != null) _genreProvider = genreProvider;

		LoadProfile(profile ?? BotProfile.CreateDefault("GenericMap", _genreProvider.GenreName));
	}

	public int PlayerIndex => _playerIndex;

	public float[] Weights => _weights;

	public float[] MapCandidateWeights => _mapCandidateWeights;

	public float DecisionInterval => _decisionInterval;

	public float AggressionMultiplier => _aggressionMultiplier;

	public float ActionTemperature => _actionTemperature;

	public float MistakeChance
	{
		get => _mistakeChance;
		set => _mistakeChance = Math.Clamp(value, 0.0f, 1.0f);
	}

	public BotProfile Profile => _profile;

	public FeatureSchema FeatureSchema => _schema;

	public ProfileSchemaStatus ProfileSchemaStatus { get; private set; } = ProfileSchemaStatus.Legacy;

	public string ProfileSchemaReason { get; private set; } = string.Empty;

	public string? ProfileRejectionReason { get; private set; }

	public DecisionTelemetry Telemetry { get; } = new();

	public int ConsecutiveEmptyScans { get; private set; }

	public int LastCandidateCount => Providers.LastGenreCandidates + Providers.LastEngineCandidates - Providers.LastDeduplicated;

	/// <summary>
	/// The cost of this seat's decisions so far, for a run that reports the enumeration's per-decision budget.
	/// </summary>
	public DecisionCostSnapshot DecisionCosts()
	{
		EngineCommandDecisionProvider engine = Providers.Engine;
		return new DecisionCostSnapshot(
			Telemetry.Scans,
			(float)Telemetry.MeanCandidateCount,
			(float)Telemetry.MeanDecisionMicroseconds,
			Telemetry.MaxDecisionMicroseconds,
			engine.ScanCount,
			(float)engine.MeanScanMilliseconds,
			(float)engine.MaxScanMilliseconds,
			(float)engine.MeanCandidateCount,
			engine.TotalPruned);
	}

	public AiDecisionProviderSet Providers { get; }

	public bool EngineDefaultsEnabled
	{
		get => Providers.EngineDefaultsEnabled;
		set => Providers.EngineDefaultsEnabled = value;
	}

	public Predicate<GenericAffordance>? CandidateFilter
	{
		get => Providers.CandidateFilter;
		set => Providers.CandidateFilter = value;
	}

	public IAiValueModel ValueModel
	{
		get => _valueModel;
		set
		{
			_valueModel = value ?? new LinearValueModel();
			if (_decisionPolicy is LinearUtilityDecisionPolicy linear) linear.ValueModel = _valueModel;
		}
	}

	public IAiGenreProvider GenreProvider
	{
		get => _genreProvider;
		set
		{
			_genreProvider = value ?? new StandardRtsGenreProvider();
			_schema = BotProfileSchema.Resolve(_genreProvider);
			_weights = _genreProvider.GetDefaultWeights();
			ProfileSchemaStatus = ProfileSchemaStatus.Legacy;
			ProfileSchemaReason = $"the seat adopted the '{_genreProvider.GenreName}' genre, so it plays that genre's default weights against {_schema.Version} ({_schema.Hash})";
			ProfileRejectionReason = null;
		}
	}

	public IBotDecisionPolicy DecisionPolicy
	{
		get => _decisionPolicy;
		set => _decisionPolicy = value ?? new LinearUtilityDecisionPolicy();
	}

	public Action<int, string, Vector3, string, string>? CustomActionCallback { get; set; }

	/// <summary>
	/// Executes a command whose effect belongs to the map script or the authority, such as a cast or a placement.
	/// </summary>
	public AiScriptCommandExecutor? ScriptCommandExecutor { get; set; }

	/// <summary>
	/// Supplies candidate actions a map registered for this player. Whoever owns the world sets it once, so a seat
	/// keeps receiving them when its genre changes. While the list comes back non-empty it takes the seat's
	/// decision for that tick, because its candidates carry their own feature vector and are scored with
	/// <see cref="MapCandidateWeights"/>; the genre and engine scans resume once the map clears what it registered.
	/// </summary>
	public Func<List<GenericAffordance>?>? MapCandidateSource { get; set; }

	public bool ProfileWeightsRejected => ProfileRejectionReason != null;

	public void LoadProfile(BotProfile profile)
	{
		if (profile == null) return;

		_profile = profile;
		if (!string.IsNullOrWhiteSpace(profile.Genre)
			&& !string.Equals(_genreProvider.GenreName, profile.Genre, StringComparison.OrdinalIgnoreCase))
		{
			_genreProvider = AiGenreRegistry.Get(profile.Genre);
		}

		if (profile.CustomParameters != null && profile.CustomParameters.Count > 0)
		{
			_genreProvider.ConfigureFromParameters(profile.CustomParameters);
		}

		_decisionInterval = profile.DecisionIntervalSeconds > 0.05f ? profile.DecisionIntervalSeconds : 1.0f;
		_aggressionMultiplier = profile.AggressionMultiplier > 0.0f ? profile.AggressionMultiplier : 1.0f;
		_actionTemperature = Math.Clamp(profile.ActionTemperature, 0.0f, 2.0f);
		_mistakeChance = Math.Clamp(profile.MistakeChance, 0.0f, 1.0f);

		_schema = BotProfileSchema.Resolve(_genreProvider);
		ProfileSchemaValidation validation = BotProfileSchema.Validate(profile, _schema);
		ProfileSchemaStatus = validation.Status;
		ProfileSchemaReason = validation.Reason;
		ProfileRejectionReason = validation.Usable ? null : validation.Reason;
		_weights = validation.Usable && validation.Weights != null ? validation.Weights : _genreProvider.GetDefaultWeights();

		_engineWeights = profile.EngineWeights != null && profile.EngineWeights.Length == FeatureSchemaCatalog.EngineDefaults.Count
			? (float[])profile.EngineWeights.Clone()
			: FeatureSchemaCatalog.EngineDefaultWeights();

		_mapCandidateWeights = profile.MapCandidateWeights != null && profile.MapCandidateWeights.Length > 0
			? (float[])profile.MapCandidateWeights.Clone()
			: Array.Empty<float>();

		Telemetry.Reset();
	}

	public void Tick(EcsWorld world, int playerIndex, float delta)
	{
		_playerIndex = playerIndex;
		_timer += delta;
		if (_timer < _decisionInterval) return;

		_timer = 0.0f;

		List<GenericAffordance>? mapCandidates = MapCandidateSource?.Invoke();
		if (mapCandidates != null && mapCandidates.Count > 0)
		{
			Decide(world, playerIndex, mapCandidates);
			return;
		}

		Providers.Collect(world, playerIndex, _genreProvider, _schema, _candidateBuffer);
		if (_candidateBuffer.Count == 0)
		{
			ConsecutiveEmptyScans++;
			return;
		}

		Decide(world, playerIndex, _candidateBuffer);
	}

	private void Decide(EcsWorld world, int playerIndex, IReadOnlyList<GenericAffordance> candidates)
	{
		long started = Stopwatch.GetTimestamp();
		IBotDecisionPolicy policy = _mistakeChance > 0.0f && SeededRandom.Shared.NextDouble() < _mistakeChance
			? _uniformPolicy
			: _decisionPolicy;

		GenericAffordance? selected = policy is IWeightAwareDecisionPolicy weightAware
			? weightAware.SelectAction(candidates, _weightsResolver, _actionTemperature, _aggressionMultiplier, SeededRandom.Shared)
			: policy.SelectAction(candidates, ResolveDefaultWeights(candidates), _actionTemperature, _aggressionMultiplier, SeededRandom.Shared);

		int elapsedMicroseconds = (int)((Stopwatch.GetTimestamp() - started) * 1_000_000L / Stopwatch.Frequency);
		Telemetry.RecordScan(candidates, elapsedMicroseconds);

		if (!selected.HasValue) return;
		ConsecutiveEmptyScans = 0;

		Telemetry.RecordChosen(selected.Value);
		ExecuteSelected(world, playerIndex, selected.Value);
	}

	private float[] ResolveDefaultWeights(IReadOnlyList<GenericAffordance> candidates)
	{
		return candidates.Count > 0 ? WeightsFor(candidates[0]) : _weights;
	}

	private float[] WeightsFor(GenericAffordance affordance)
	{
		if (affordance.Origin == AiCandidateOrigin.MapExtra) return ResolveMapCandidateWeights(affordance.FeatureVector?.Length ?? 0);
		if (affordance.Schema != null && !string.Equals(affordance.Schema.Hash, _schema.Hash, StringComparison.OrdinalIgnoreCase)) return _engineWeights;
		return _weights;
	}

	private void ExecuteSelected(EcsWorld world, int playerIndex, in GenericAffordance selected)
	{
		if (selected.Origin == AiCandidateOrigin.EngineDefaults)
		{
			EngineCommandExecutor.Execute(world, playerIndex, selected, ScriptCommandExecutor);
			return;
		}

		if (selected.SourceEntity.IsNull && CustomActionCallback != null)
		{
			CustomActionCallback(playerIndex, selected.ActionId, selected.TargetPosition, selected.Intent.ToString(), selected.PayloadId);
			return;
		}

		_genreProvider.ExecuteAction(world, playerIndex, selected, CustomActionCallback);
	}

	private float[] ResolveMapCandidateWeights(int featureCount)
	{
		if (featureCount <= 0) return Array.Empty<float>();
		if (_mapCandidateWeights.Length == featureCount) return _mapCandidateWeights;

		if (_equalFeatureWeights.Length != featureCount)
		{
			_equalFeatureWeights = new float[featureCount];
			Array.Fill(_equalFeatureWeights, 1.0f);
		}

		return _equalFeatureWeights;
	}
}
