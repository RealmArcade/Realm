using System.Numerics;
using System.Text.Json;
using Realm.Ecs.AI.Genres.Common;
using Realm.Ecs.AI.Affordances;
using Realm.Ecs.AI.Policy;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;

namespace Realm.Ecs.AI.Genres;

/// <summary>
///     The tower defence genre for a bot opponent: it scans the build spots a map declares and the towers it already owns,
///     then offers one build, upgrade or sell action per affordable choice, described by the eight features below so a
///     weight vector can rank them.
/// </summary>
public class TowerDefenseGenreProvider : IAiGenreProvider
{
	public const int TdFeatureCount = 8;

	/// <summary>The genre name this provider registers under.</summary>
	public string GenreName => "tower_defense";

	/// <summary>How many features describe one tower defence action, which is the length of every weight vector.</summary>
	public int FeatureCount => TdFeatureCount;

	/// <summary>The feature names, in the order the vectors carry their values.</summary>
	public IReadOnlyList<string> FeatureNames { get; } = new string[]
	{
		"CostToBank",
		"CreepWaveThreat",
		"PositionStrategicValue",
		"DamagePerGoldEfficiency",
		"DamageTypeAffinity",
		"SlowSynergy",
		"CriticalLeakUrgency",
		"EconomyInterestThreshold"
	};

	/// <summary>The places the map lets a tower be placed, which a map states through its parameters.</summary>
	public List<Vector3> BuildSpots { get; } = new();

	/// <summary>The towers the map offers, each with its cost, damage and upgrade path.</summary>
	public List<TowerTypeDefinition> AvailableTowers { get; } = new();

	/// <summary>Whether the bot may sell a tower, which is refused unless the map states it allows it.</summary>
	public bool AllowSell { get; set; } = false;

	private readonly List<Entity> _existingTowers = new(32);
	private readonly List<Entity> _activeCreeps = new(64);
	private readonly QueryDescription _enemyCreepQuery = new QueryDescription().WithAll<Position, Health>().WithNone<Dead>();
	private readonly QueryDescription _playerResourcesQuery = new QueryDescription().WithAll<PlayerResources>();

	/// <summary>Starts with a small default tower set, which a map replaces by stating its own towers.</summary>
	public TowerDefenseGenreProvider()
	{
		AvailableTowers.Add(new TowerTypeDefinition { Id = "arrow_tower", Cost = 100, Damage = 25f, Range = 15f, DamageType = "Physical", NextUpgradeId = "sniper_tower", UpgradeCost = 150 });
		AvailableTowers.Add(new TowerTypeDefinition { Id = "cannon_tower", Cost = 175, Damage = 60f, Range = 12f, DamageType = "Siege", NextUpgradeId = "mortar_tower", UpgradeCost = 225 });
		AvailableTowers.Add(new TowerTypeDefinition { Id = "frost_tower", Cost = 125, Damage = 15f, Range = 14f, DamageType = "Magic", HasSlow = true, NextUpgradeId = "blizzard_tower", UpgradeCost = 200 });
	}

	/// <summary>
	///     The weights a fresh tower defence bot starts with, tilted towards answering a creeping wave and towards a creep
	///     that is close to leaking past the defence.
	/// </summary>
	/// <returns>One weight per feature, in feature order.</returns>
	public float[] GetDefaultWeights()
	{
		return new float[TdFeatureCount]
		{
			-0.45f,
			0.85f,
			0.65f,
			0.75f,
			0.50f,
			0.70f,
			0.95f,
			0.40f
		};
	}

	/// <summary>Builds the profile a bot plays this genre with on one map.</summary>
	/// <param name="mapName">The map the profile is kept under, so tuned weights stay with the map.</param>
	/// <returns>A profile carrying the genre, the map name, the decision interval and the default weights.</returns>
	public BotProfile CreateDefaultProfile(string mapName)
	{
		return new BotProfile
		{
			Genre = "tower_defense",
			MapName = mapName,
			DecisionIntervalSeconds = 1.25f,
			Weights = GetDefaultWeights()
		};
	}

	/// <summary>
	///     Reads the build spots, the towers and the sell permission a map states. A parameter the map leaves out keeps
	///     what this provider already holds, so a partial block does not erase the defaults.
	/// </summary>
	/// <param name="parameters">The genre parameters the map declared.</param>
	public void ConfigureFromParameters(IReadOnlyDictionary<string, string> parameters)
	{
		if (parameters == null) return;

		TryLoadBuildSpots(parameters);
		TryLoadTowers(parameters);
		TryLoadAllowSell(parameters);
	}

	private void TryLoadBuildSpots(IReadOnlyDictionary<string, string> parameters)
	{
		if (!parameters.TryGetValue("BuildSpotsJson", out var spotsJson) || string.IsNullOrWhiteSpace(spotsJson))
			return;

		try
		{
			var spots = JsonSerializer.Deserialize<List<Vector3>>(spotsJson);
			if (spots == null) return;

			BuildSpots.Clear();
			BuildSpots.AddRange(spots);
		}
		catch
		{
		}
	}

	private void TryLoadTowers(IReadOnlyDictionary<string, string> parameters)
	{
		if (!parameters.TryGetValue("TowersJson", out var towersJson) || string.IsNullOrWhiteSpace(towersJson))
			return;

		try
		{
			var towers = JsonSerializer.Deserialize<List<TowerTypeDefinition>>(towersJson);
			if (towers == null) return;

			AvailableTowers.Clear();
			AvailableTowers.AddRange(towers);
		}
		catch
		{
		}
	}

	private void TryLoadAllowSell(IReadOnlyDictionary<string, string> parameters)
	{
		if (parameters.TryGetValue("AllowSell", out var allowSellStr) && bool.TryParse(allowSellStr, out bool sellVal))
		{
			AllowSell = sellVal;
		}
	}

	/// <summary>
	///     Reads the units on the map and writes one affordance per affordable build, upgrade or sell action, so the
	///     decision policy can rank them. The destination list is emptied first and reused, which keeps the scan free of
	///     allocation on the decision tick.
	/// </summary>
	/// <param name="world">The world the match runs in.</param>
	/// <param name="playerIndex">The player the bot acts for.</param>
	/// <param name="destinationList">The list the actions are written to, emptied before the scan.</param>
	/// <param name="customContext">Context a genre may read; this genre needs none.</param>
	public void ScanAffordances(EcsWorld world, int playerIndex, List<GenericAffordance> destinationList, object? customContext = null)
	{
		destinationList.Clear();
		_existingTowers.Clear();
		_activeCreeps.Clear();

		AnalyzeEntities(world, playerIndex, out Vector3 creepCenter, out float minCreepDistToExit);

		int creepCount = _activeCreeps.Count;
		if (creepCount > 0) creepCenter /= creepCount;

		int playerGold = AiGenreUtils.GetPlayerGold(world, playerIndex, _playerResourcesQuery, 500);

		float waveThreat = Math.Clamp(creepCount / 20.0f, 0f, 1f);
		float leakUrgency = creepCount > 0 ? Math.Clamp((50.0f - minCreepDistToExit) / 50.0f, 0f, 1f) : 0f;
		float interestThreshold = Math.Clamp(playerGold / 1000.0f, 0f, 1f);

		var occupiedPositions = GetOccupiedPositions(world);

		EvaluateBuildSpots(destinationList, playerGold, creepCenter, creepCount, waveThreat, leakUrgency, interestThreshold, occupiedPositions);
		EvaluateExistingTowers(world, destinationList, playerGold, creepCenter, creepCount, waveThreat, leakUrgency, interestThreshold);
	}

	private void AnalyzeEntities(EcsWorld world, int playerIndex, out Vector3 creepCenter, out float minCreepDistToExit)
	{
		Vector3 center = Vector3.Zero;
		float minDist = float.MaxValue;

		world.Query(in _enemyCreepQuery, (Entity e, ref Position p, ref Health hp) =>
		{
			int ownerIndex = AiGenreUtils.GetOwnerIndex(world, e);

			if (ownerIndex == playerIndex)
			{
				_existingTowers.Add(e);
				return;
			}

			_activeCreeps.Add(e);
			center += p.Value;

			float distToExit = p.Value.Length();
			if (distToExit < minDist) minDist = distToExit;
		});

		creepCenter = center;
		minCreepDistToExit = minDist;
	}

	private List<Vector3> GetOccupiedPositions(EcsWorld world)
	{
		var occupiedPositions = new List<Vector3>(_existingTowers.Count);
		for (int i = 0; i < _existingTowers.Count; i++)
		{
			var tower = _existingTowers[i];
			if (world.IsAlive(tower) && world.Has<Position>(tower))
				occupiedPositions.Add(world.Get<Position>(tower).Value);
		}

		return occupiedPositions;
	}

	private void EvaluateBuildSpots(List<GenericAffordance> destinationList, int playerGold, Vector3 creepCenter, int creepCount, float waveThreat, float leakUrgency, float interestThreshold, List<Vector3> occupiedPositions)
	{
		for (int sIdx = 0; sIdx < BuildSpots.Count; sIdx++)
		{
			var spot = BuildSpots[sIdx];
			if (IsSpotOccupied(spot, occupiedPositions)) continue;

			float distToCreepCenter = creepCount > 0 ? Vector3.Distance(spot, creepCenter) : 50.0f;
			float strategicValue = Math.Clamp((60.0f - distToCreepCenter) / 60.0f, 0.1f, 1.0f);

			EvaluateTowerDef(destinationList, spot, playerGold, strategicValue, waveThreat, leakUrgency, interestThreshold);
		}
	}

	private bool IsSpotOccupied(Vector3 spot, List<Vector3> occupiedPositions)
	{
		for (int oIdx = 0; oIdx < occupiedPositions.Count; oIdx++)
		{
			if (Vector3.DistanceSquared(spot, occupiedPositions[oIdx]) < 4.0f) return true;
		}

		return false;
	}

	private void EvaluateTowerDef(List<GenericAffordance> destinationList, Vector3 spot, int playerGold, float strategicValue, float waveThreat, float leakUrgency, float interestThreshold)
	{
		for (int tIdx = 0; tIdx < AvailableTowers.Count; tIdx++)
		{
			var towerDef = AvailableTowers[tIdx];
			if (playerGold < towerDef.Cost) continue;

			float costRatio = Math.Clamp((float)towerDef.Cost / Math.Max(1, playerGold), 0f, 1f);
			float dps = towerDef.Damage * towerDef.AttackSpeed;
			float dpsPerGold = Math.Clamp((dps / towerDef.Cost) * 4.0f, 0f, 1f);
			float affinity = string.Equals(towerDef.DamageType, "Magic", StringComparison.OrdinalIgnoreCase) ? 0.8f : 0.6f;
			float slowFactor = towerDef.HasSlow ? 1.0f : 0.0f;

			float[] fVec = new float[TdFeatureCount]
			{
				costRatio,
				waveThreat,
				strategicValue,
				dpsPerGold,
				affinity,
				slowFactor,
				leakUrgency,
				interestThreshold
			};

			destinationList.Add(new GenericAffordance(Entity.Null, CommandIntent.Build, Entity.Null, spot, $"build_tower:{towerDef.Id}", fVec));
		}
	}

	private void EvaluateExistingTowers(EcsWorld world, List<GenericAffordance> destinationList, int playerGold, Vector3 creepCenter, int creepCount, float waveThreat, float leakUrgency, float interestThreshold)
	{
		for (int i = 0; i < _existingTowers.Count; i++)
		{
			var tower = _existingTowers[i];
			if (!world.IsAlive(tower)) continue;

			var towerPos = world.Has<Position>(tower) ? world.Get<Position>(tower).Value : Vector3.Zero;
			EvaluateTowerUpgrade(destinationList, tower, towerPos, playerGold, creepCenter, creepCount, waveThreat, leakUrgency, interestThreshold);
			EvaluateTowerSell(destinationList, tower, towerPos, playerGold, waveThreat, leakUrgency);
		}
	}

	private void EvaluateTowerUpgrade(List<GenericAffordance> destinationList, Entity tower, Vector3 towerPos, int playerGold, Vector3 creepCenter, int creepCount, float waveThreat, float leakUrgency, float interestThreshold)
	{
		TowerTypeDefinition? towerDef = AvailableTowers.Count > 0 ? AvailableTowers[0] : null;
		if (towerDef == null || string.IsNullOrEmpty(towerDef.NextUpgradeId) || playerGold < towerDef.UpgradeCost) return;

		float costRatio = Math.Clamp((float)towerDef.UpgradeCost / Math.Max(1, playerGold), 0f, 1f);
		float strategicValue = creepCount > 0 ? Math.Clamp((60.0f - Vector3.Distance(towerPos, creepCenter)) / 60.0f, 0.1f, 1f) : 0.5f;

		float[] fVec = new float[TdFeatureCount]
		{
			costRatio,
			waveThreat,
			strategicValue,
			0.9f,
			0.7f,
			towerDef.HasSlow ? 1.0f : 0.2f,
			leakUrgency,
			interestThreshold
		};

		destinationList.Add(new GenericAffordance(tower, CommandIntent.Interact, Entity.Null, towerPos, $"upgrade_tower:{towerDef.NextUpgradeId}", fVec));
	}

	private void EvaluateTowerSell(List<GenericAffordance> destinationList, Entity tower, Vector3 towerPos, int playerGold, float waveThreat, float leakUrgency)
	{
		if (!AllowSell || playerGold >= 100 || leakUrgency <= 0.7f) return;

		float[] fVec = new float[TdFeatureCount]
		{
			0.0f,
			waveThreat,
			0.1f,
			0.2f,
			0.0f,
			0.0f,
			leakUrgency,
			0.1f
		};

		destinationList.Add(new GenericAffordance(tower, CommandIntent.Transact, Entity.Null, towerPos, "sell_tower", fVec));
	}

	/// <summary>
	///     Carries one chosen action to the map, which owns what a tower defence build, upgrade or sell means. This genre
	///     keeps no rules of its own, so the action leaves the engine through the callback the map registered.
	/// </summary>
	/// <param name="world">The world the match runs in.</param>
	/// <param name="playerIndex">The player the bot acts for.</param>
	/// <param name="aff">The action the policy chose.</param>
	/// <param name="customActionCallback">The callback the map registered for bot actions.</param>
	public void ExecuteAction(EcsWorld world, int playerIndex, in GenericAffordance aff, Action<int, string, Vector3, string, string>? customActionCallback = null)
	{
		customActionCallback?.Invoke(playerIndex, aff.ActionId, aff.TargetPosition, aff.Intent.ToString(), aff.PayloadId);
	}
}