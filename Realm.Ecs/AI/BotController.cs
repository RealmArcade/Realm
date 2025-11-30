using System.Numerics;
using Realm.Ecs.AI.Affordances;
using Realm.Ecs.AI.Genres;
using Realm.Ecs.AI.Policy;

namespace Realm.Ecs.AI;

/// <summary>
///     Runs one computer-controlled seat: on its decision interval it asks the genre provider for the actions it could
///     take, scores them with the profile weights and hands the choice back to the provider to execute. The controller
///     owns no world state, so a seat can change genre or profile between decisions.
/// </summary>
public class BotController
{
	private IAiGenreProvider _genreProvider = new StandardRtsGenreProvider();
	private IBotDecisionPolicy _decisionPolicy = new LinearUtilityDecisionPolicy();
	private readonly IBotDecisionPolicy _uniformPolicy = new UniformRandomDecisionPolicy();
	private readonly List<GenericAffordance> _affordanceBuffer = new(64);

	private BotProfile _profile = BotProfile.CreateDefault();
	private float[] _weights = Array.Empty<float>();
	private float[] _mapCandidateWeights = Array.Empty<float>();
	private float[] _equalFeatureWeights = Array.Empty<float>();
	private float _decisionInterval = 1.0f;
	private float _aggressionMultiplier = 1.0f;
	private float _actionTemperature = 0.0f;
	private float _mistakeChance = 0.0f;
	private float _timer = 0.0f;
	private int _playerIndex;

	/// <summary>Seat index this controller decides for, updated by the last tick.</summary>
	public int PlayerIndex => _playerIndex;
	/// <summary>Weights applied to the genre provider's feature vector, in its feature order.</summary>
	public float[] Weights => _weights;
	/// <summary>Weights applied to the candidates a map supplies through <see cref="MapCandidateSource" />.</summary>
	public float[] MapCandidateWeights => _mapCandidateWeights;
	/// <summary>Seconds between two decisions.</summary>
	public float DecisionInterval => _decisionInterval;
	/// <summary>Multiplier that makes the seat pick fights more or less readily.</summary>
	public float AggressionMultiplier => _aggressionMultiplier;
	/// <summary>Softmax temperature over the candidate scores; zero always takes the best one.</summary>
	public float ActionTemperature => _actionTemperature;

	/// <summary>Chance from zero to one that a decision takes a random action instead, which keeps the bot beatable.</summary>
	public float MistakeChance
	{
		get => _mistakeChance;
		set => _mistakeChance = Math.Clamp(value, 0.0f, 1.0f);
	}
	/// <summary>The profile the seat is playing, whose values were copied into the fields above on load.</summary>
	public BotProfile Profile => _profile;

	/// <summary>Provider that scans the world for candidates and executes the chosen one; never null.</summary>
	public IAiGenreProvider GenreProvider
	{
		get => _genreProvider;
		set => _genreProvider = value ?? new StandardRtsGenreProvider();
	}

	/// <summary>Policy that scores and picks a candidate; never null.</summary>
	public IBotDecisionPolicy DecisionPolicy
	{
		get => _decisionPolicy;
		set => _decisionPolicy = value ?? new LinearUtilityDecisionPolicy();
	}

	/// <summary>
	///     Receives the action id, target position, intent name and payload id of a candidate that has no source entity,
	///     which lets a map run its own actions the engine cannot execute.
	/// </summary>
	public Action<int, string, Vector3, string, string>? CustomActionCallback { get; set; }

	/// <summary>
	/// Supplies candidate actions a map registered for this player. Whoever owns the world sets it once, so a seat
	/// keeps receiving them when its genre changes. While the list comes back non-empty it takes the seat's
	/// decision for that tick, because its candidates carry their own feature vector and are scored with
	/// <see cref="MapCandidateWeights"/>; the genre scan resumes once the map clears what it registered.
	/// </summary>
	public Func<List<GenericAffordance>?>? MapCandidateSource { get; set; }

	/// <summary>True when the loaded profile's weights did not fit the genre's feature count and the defaults were used.</summary>
	public bool ProfileWeightsRejected { get; private set; }

	/// <summary>Creates the seat and loads a profile, falling back to the genre's default weights.</summary>
	/// <param name="playerIndex">Seat the controller decides for.</param>
	/// <param name="profile">Profile to play; a null profile loads the default for the genre.</param>
	/// <param name="genreProvider">Provider to scan and execute with; a null provider keeps the standard RTS one.</param>
	public BotController(int playerIndex = 0, BotProfile? profile = null, IAiGenreProvider? genreProvider = null)
	{
		_playerIndex = playerIndex;
		if (genreProvider != null)
		{
			_genreProvider = genreProvider;
		}

		LoadProfile(profile ?? BotProfile.CreateDefault("GenericMap", _genreProvider.GenreName));
	}

	/// <summary>
	///     Takes over a profile: it swaps in the profile's genre provider, applies its custom parameters and copies the
	///     interval, multipliers and weights. A weight array shorter than the feature count is refused and reported through
	///     <see cref="ProfileWeightsRejected" />, so a stale profile plays with the genre defaults instead of misreading
	///     features.
	/// </summary>
	/// <param name="profile">The profile to play.</param>
	public void LoadProfile(BotProfile profile)
	{
		if (profile == null)
		{
			return;
		}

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

		int requiredFeatures = _genreProvider.FeatureCount;
		if (profile.Weights != null && profile.Weights.Length >= requiredFeatures)
		{
			_weights = (float[])profile.Weights.Clone();
			ProfileWeightsRejected = false;
		}
		else
		{
			_weights = _genreProvider.GetDefaultWeights();
			ProfileWeightsRejected = profile.Weights != null && profile.Weights.Length > 0;
		}

		_mapCandidateWeights = profile.MapCandidateWeights != null && profile.MapCandidateWeights.Length > 0
			? (float[])profile.MapCandidateWeights.Clone()
			: Array.Empty<float>();
	}

	/// <summary>
	///     Advances the decision timer and, once the interval elapses, takes and executes one decision. Candidates the map
	///     supplies win over the genre scan for that tick.
	/// </summary>
	/// <param name="world">The world the seat decides in.</param>
	/// <param name="playerIndex">Seat being ticked.</param>
	/// <param name="delta">Seconds since the previous tick.</param>
	public void Tick(EcsWorld world, int playerIndex, float delta)
	{
		_playerIndex = playerIndex;
		_timer += delta;
		if (_timer < _decisionInterval)
		{
			return;
		}

		_timer = 0.0f;

		List<GenericAffordance>? mapCandidates = MapCandidateSource?.Invoke();
		if (mapCandidates != null && mapCandidates.Count > 0)
		{
			IBotDecisionPolicy candidatePolicy = _mistakeChance > 0.0f && SeededRandom.Shared.NextDouble() < _mistakeChance
				? _uniformPolicy
				: _decisionPolicy;
			GenericAffordance? chosenCandidate = candidatePolicy.SelectAction(
				mapCandidates,
				ResolveMapCandidateWeights(mapCandidates[0].FeatureVector.Length),
				0.0f,
				1.0f,
				SeededRandom.Shared);

			if (chosenCandidate.HasValue)
			{
				ExecuteSelected(world, playerIndex, chosenCandidate.Value);
				return;
			}
		}

		_genreProvider.ScanAffordances(world, playerIndex, _affordanceBuffer);

		IBotDecisionPolicy policy = _mistakeChance > 0.0f && SeededRandom.Shared.NextDouble() < _mistakeChance
			? _uniformPolicy
			: _decisionPolicy;
		var action = policy.SelectAction(_affordanceBuffer, _weights, _actionTemperature, _aggressionMultiplier, SeededRandom.Shared);

		if (!action.HasValue)
		{
			return;
		}

		ExecuteSelected(world, playerIndex, action.Value);
	}

	private void ExecuteSelected(EcsWorld world, int playerIndex, in GenericAffordance selected)
	{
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