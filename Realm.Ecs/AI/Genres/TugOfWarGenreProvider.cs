using System.Numerics;
using System.Text.Json;
using Realm.Ecs.AI.Affordances;
using Realm.Ecs.AI.Policy;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.AI.Genres.Common;

namespace Realm.Ecs.AI.Genres;

/// <summary>
///     Plays a lane-pushing map: the bot builds spawners along a lane, upgrades the ones it owns and spends the rest on
///     income and on waves it can send at the other side.
/// </summary>
public class TugOfWarGenreProvider : IAiGenreProvider
{
	/// <summary>The number of features this genre weighs, which is the length of every vector it builds.</summary>
	public const int FeatureVectorLength = 8;

	/// <summary>The name this genre is registered under, which a map states to have its bots play it.</summary>
	public string GenreName => "tug_of_war";

	/// <summary>How many features a decision weighs.</summary>
	public int FeatureCount => FeatureVectorLength;

	/// <summary>The meaning of each feature, in the order the vector carries it, so a saved profile stays readable.</summary>
	public IReadOnlyList<string> FeatureNames { get; } = new string[]
	{
		"CostToBank",
		"LanePressureRatio",
		"CounterAdvantage",
		"IncomeEfficiency",
		"SpawnerCapacityRatio",
		"TechTierUrgency",
		"SpecialWaveReadiness",
		"EmergencyDefense"
	};

	private readonly List<Vector3> _buildSpots = new(32);
	private readonly List<string> _spawnerTypes = new(16);
	private int _incomeUpgradeCost = 100;
	private bool _allowSell;
	private Vector3 _laneTarget = Vector3.Zero;

	private readonly List<Entity> _friendlySpawners = new(32);
	private readonly List<Entity> _friendlyUnits = new(64);
	private readonly List<Entity> _enemyUnits = new(64);
	private readonly QueryDescription _allPositionQuery = new QueryDescription().WithAll<Position>().WithNone<Dead>();
	private readonly QueryDescription _playerResourcesQuery = new QueryDescription().WithAll<PlayerResources>();

	/// <summary>
	///     The weights a bot of this genre starts with. Lane pressure, counter choice and emergency defence weigh most, and
	///     banking cost weighs least, so a bot reacts to a lane it is losing instead of hoarding.
	/// </summary>
	/// <returns>One weight per feature.</returns>
	public float[] GetDefaultWeights()
	{
		return new float[FeatureVectorLength]
		{
			-0.5f,
			0.8f,
			0.9f,
			0.7f,
			0.6f,
			0.5f,
			0.4f,
			0.9f
		};
	}

	/// <summary>Builds the profile a map's bots start from when the map states none of its own.</summary>
	/// <param name="mapName">The map the profile belongs to, which a saved tuning file is filed under.</param>
	/// <returns>A profile carrying this genre's default weights.</returns>
	public BotProfile CreateDefaultProfile(string mapName)
	{
		return new BotProfile
		{
			Genre = "tug_of_war",
			MapName = mapName,
			Weights = GetDefaultWeights()
		};
	}

	/// <summary>
	///     Reads the settings a map states for this genre: where spawners may be built, which spawner types exist, what an
	///     income upgrade costs, whether spawners may be sold and where the lane the map is defended on ends.
	/// </summary>
	/// <param name="parameters">The genre's parameters as the map declared them.</param>
	public void ConfigureFromParameters(IReadOnlyDictionary<string, string> parameters)
	{
		ConfigureBuildSpots(parameters);
		ConfigureSpawnerTypes(parameters);
		ConfigureIncomeUpgradeCost(parameters);
		ConfigureAllowSell(parameters);
		ConfigureLaneTarget(parameters);
	}

	private void ConfigureBuildSpots(IReadOnlyDictionary<string, string> parameters)
	{
		if (!parameters.TryGetValue("BuildSpotsJson", out var buildSpotsJson) || string.IsNullOrWhiteSpace(buildSpotsJson)) return;
		try
		{
			var spots = JsonSerializer.Deserialize<List<Vector3>>(buildSpotsJson);
			if (spots == null) return;
			_buildSpots.Clear();
			_buildSpots.AddRange(spots);
		}
		catch
		{
		}
	}

	private void ConfigureSpawnerTypes(IReadOnlyDictionary<string, string> parameters)
	{
		if (!parameters.TryGetValue("SpawnerTypesJson", out var spawnerTypesJson) || string.IsNullOrWhiteSpace(spawnerTypesJson)) return;
		try
		{
			var types = JsonSerializer.Deserialize<List<string>>(spawnerTypesJson);
			if (types == null) return;
			_spawnerTypes.Clear();
			_spawnerTypes.AddRange(types);
		}
		catch
		{
		}
	}

	private void ConfigureIncomeUpgradeCost(IReadOnlyDictionary<string, string> parameters)
	{
		if (!parameters.TryGetValue("IncomeUpgradeCost", out var incomeCostStr) || !int.TryParse(incomeCostStr, out var incomeCost)) return;
		_incomeUpgradeCost = incomeCost;
	}

	private void ConfigureAllowSell(IReadOnlyDictionary<string, string> parameters)
	{
		if (!parameters.TryGetValue("AllowSell", out var allowSellStr) || !bool.TryParse(allowSellStr, out var allowSell)) return;
		_allowSell = allowSell;
	}

	private void ConfigureLaneTarget(IReadOnlyDictionary<string, string> parameters)
	{
		if (!parameters.TryGetValue("LaneTargetJson", out var laneTargetJson) || string.IsNullOrWhiteSpace(laneTargetJson)) return;
		try
		{
			var target = JsonSerializer.Deserialize<Vector3>(laneTargetJson);
			_laneTarget = target;
		}
		catch
		{
		}
	}

	/// <summary>
	///     Collects what a bot could do next: build a spawner on a free spot, upgrade or sell one it owns, buy more income,
	///     or send a wave down the lane.
	/// </summary>
	/// <param name="world">The world to read.</param>
	/// <param name="playerIndex">The player the bot plays.</param>
	/// <param name="destinationList">The list the affordances are written to; it is cleared first.</param>
	/// <param name="customContext">Unused by this genre.</param>
	public void ScanAffordances(EcsWorld world, int playerIndex, List<GenericAffordance> destinationList, object? customContext = null)
	{
		destinationList.Clear();
		_friendlySpawners.Clear();
		_friendlyUnits.Clear();
		_enemyUnits.Clear();

		GatherEntities(world, playerIndex);

		int playerGold = GetPlayerGold(world, playerIndex);

		float lanePressureRatio = _enemyUnits.Count > 0
			? Math.Clamp((float)_enemyUnits.Count / Math.Max(1, _friendlyUnits.Count + _enemyUnits.Count), 0f, 1f)
			: 0.1f;

		float spawnerCapacity = _buildSpots.Count > 0
			? Math.Clamp((float)_friendlySpawners.Count / _buildSpots.Count, 0f, 1f)
			: 0f;

		GenerateBuildAffordances(world, destinationList, playerGold, lanePressureRatio, spawnerCapacity);
		GenerateUpgradeAffordances(world, destinationList, playerGold, lanePressureRatio, spawnerCapacity);
		GenerateEconomyAffordance(destinationList, playerGold, lanePressureRatio, spawnerCapacity);
		GenerateSpecialWaveAffordance(destinationList, playerGold, lanePressureRatio, spawnerCapacity);
	}

	private void GatherEntities(EcsWorld world, int playerIndex)
	{
		world.Query(in _allPositionQuery, (Entity entity, ref Position pos) =>
		{
			int ownerIndex = AiGenreUtils.GetOwnerIndex(world, entity);

			if (ownerIndex == playerIndex)
			{
				if (world.Has<ProductionQueue>(entity) || world.Has<Building>(entity))
				{
					_friendlySpawners.Add(entity);
				}
				else
				{
					_friendlyUnits.Add(entity);
				}
			}
			else if (ownerIndex >= 0)
			{
				_enemyUnits.Add(entity);
			}
		});
	}


	private int GetPlayerGold(EcsWorld world, int playerIndex)
	{
		Entity playerEntity = Entity.Null;
		world.Query(in _playerResourcesQuery, (Entity pe) =>
		{
			if (world.Has<UnitOwnerPlayer>(pe) && world.Get<UnitOwnerPlayer>(pe).PlayerIndex == playerIndex)
			{
				playerEntity = pe;
			}
			else if (playerEntity == Entity.Null)
			{
				playerEntity = pe;
			}
		});

		if (!world.IsAlive(playerEntity) || !world.Has<PlayerResources>(playerEntity)) return 100;

		return world.Get<PlayerResources>(playerEntity).Gold;
	}

	private bool IsSpotOccupied(EcsWorld world, Vector3 spot)
	{
		for (int fIdx = 0; fIdx < _friendlySpawners.Count; fIdx++)
		{
			var spawner = _friendlySpawners[fIdx];
			if (!world.IsAlive(spawner)) continue;
			if (Vector3.DistanceSquared(world.Get<Position>(spawner).Value, spot) < 9.0f)
			{
				return true;
			}
		}

		return false;
	}

	private void GenerateBuildAffordances(EcsWorld world, List<GenericAffordance> destinationList, int playerGold, float lanePressureRatio, float spawnerCapacity)
	{
		for (int sIdx = 0; sIdx < _buildSpots.Count; sIdx++)
		{
			var spot = _buildSpots[sIdx];
			if (IsSpotOccupied(world, spot)) continue;

			if (_spawnerTypes.Count > 0)
			{
				for (int tIdx = 0; tIdx < _spawnerTypes.Count; tIdx++)
				{
					var spawnerType = _spawnerTypes[tIdx];
					float costRatio = Math.Clamp(100.0f / Math.Max(1, playerGold), 0f, 1f);
					float counterAdvantage = 0.5f + (tIdx % 2 == 0 ? 0.3f : 0.1f);
					float[] fVec = CreateFeatureVector(costRatio, lanePressureRatio, counterAdvantage, 0.6f, spawnerCapacity, 0.4f, 0.0f, lanePressureRatio > 0.6f ? 0.8f : 0.2f);
					destinationList.Add(new GenericAffordance(Entity.Null, CommandIntent.Build, Entity.Null, spot, $"build_{spawnerType}_{sIdx}", fVec));
				}
			}
			else
			{
				float costRatio = Math.Clamp(100.0f / Math.Max(1, playerGold), 0f, 1f);
				float[] fVec = CreateFeatureVector(costRatio, lanePressureRatio, 0.7f, 0.6f, spawnerCapacity, 0.4f, 0.0f, lanePressureRatio > 0.6f ? 0.8f : 0.2f);
				destinationList.Add(new GenericAffordance(Entity.Null, CommandIntent.Build, Entity.Null, spot, $"build_spawner_{sIdx}", fVec));
			}
		}
	}

	private void GenerateUpgradeAffordances(EcsWorld world, List<GenericAffordance> destinationList, int playerGold, float lanePressureRatio, float spawnerCapacity)
	{
		for (int fIdx = 0; fIdx < _friendlySpawners.Count; fIdx++)
		{
			var spawner = _friendlySpawners[fIdx];
			if (!world.IsAlive(spawner)) continue;

			var pos = world.Get<Position>(spawner).Value;
			float costRatio = Math.Clamp(150.0f / Math.Max(1, playerGold), 0f, 1f);
			float[] fVec = CreateFeatureVector(costRatio, lanePressureRatio, 0.8f, 0.5f, spawnerCapacity, 0.9f, 0.1f, 0.4f);
			destinationList.Add(new GenericAffordance(spawner, CommandIntent.Train, Entity.Null, pos, $"upgrade_spawner_{spawner.Id}", fVec));

			if (!_allowSell) continue;

			float[] sellVec = CreateFeatureVector(0.0f, lanePressureRatio, 0.1f, 0.1f, 1.0f, 0.1f, 0.0f, lanePressureRatio > 0.8f ? 0.5f : 0.0f);
			destinationList.Add(new GenericAffordance(spawner, CommandIntent.Transact, Entity.Null, pos, $"sell_spawner_{spawner.Id}", sellVec));
		}
	}

	private void GenerateEconomyAffordance(List<GenericAffordance> destinationList, int playerGold, float lanePressureRatio, float spawnerCapacity)
	{
		if (_incomeUpgradeCost <= 0) return;

		float costRatio = Math.Clamp((float)_incomeUpgradeCost / Math.Max(1, playerGold), 0f, 1f);
		float[] incomeVec = CreateFeatureVector(costRatio, lanePressureRatio, 0.2f, 0.95f, spawnerCapacity, 0.6f, 0.1f, 0.1f);
		destinationList.Add(new GenericAffordance(Entity.Null, CommandIntent.Transact, Entity.Null, Vector3.Zero, "upgrade_income", incomeVec));
	}

	private void GenerateSpecialWaveAffordance(List<GenericAffordance> destinationList, int playerGold, float lanePressureRatio, float spawnerCapacity)
	{
		float specialWaveCostRatio = Math.Clamp(200.0f / Math.Max(1, playerGold), 0f, 1f);
		float[] waveVec = CreateFeatureVector(specialWaveCostRatio, 1.0f - lanePressureRatio, 0.8f, 0.3f, spawnerCapacity, 0.3f, 0.9f, 0.2f);
		destinationList.Add(new GenericAffordance(Entity.Null, CommandIntent.Transact, Entity.Null, _laneTarget, "send_mercenary_wave", waveVec));
	}

	/// <summary>
	///     Carries out one chosen affordance. A build, a transaction or an interaction is handed to the map's callback,
	///     which is how a map turns the bot's choice into its own order; a train queues the spawner's upgrade.
	/// </summary>
	/// <param name="world">The world to write.</param>
	/// <param name="playerIndex">The player the bot plays.</param>
	/// <param name="aff">The affordance the policy chose.</param>
	/// <param name="customActionCallback">The map's own action handler, called with the player, the action id, the position, the intent and the payload.</param>
	public void ExecuteAction(EcsWorld world, int playerIndex, in GenericAffordance aff, Action<int, string, Vector3, string, string>? customActionCallback = null)
	{
		if (aff.Intent == CommandIntent.Build || aff.Intent == CommandIntent.Transact || aff.Intent == CommandIntent.Interact)
		{
			customActionCallback?.Invoke(playerIndex, aff.ActionId, aff.TargetPosition, aff.Intent.ToString(), aff.PayloadId);
			return;
		}

		if (world.IsAlive(aff.SourceEntity) && aff.Intent == CommandIntent.Train)
		{
			if (world.Has<ProductionQueue>(aff.SourceEntity))
			{
				ref var q = ref world.Get<ProductionQueue>(aff.SourceEntity);
				if (q.Count < 5)
				{
					q.Enqueue("spawner_upgrade");
				}
			}

			customActionCallback?.Invoke(playerIndex, aff.ActionId, aff.TargetPosition, "Upgrade", aff.PayloadId);
		}
	}

	private static float[] CreateFeatureVector(float costToBank, float lanePressureRatio, float counterAdvantage, float incomeEfficiency, float spawnerCapacityRatio, float techTierUrgency, float specialWaveReadiness, float emergencyDefense)
	{
		return new float[FeatureVectorLength]
		{
			costToBank,
			lanePressureRatio,
			counterAdvantage,
			incomeEfficiency,
			spawnerCapacityRatio,
			techTierUrgency,
			specialWaveReadiness,
			emergencyDefense
		};
	}
}