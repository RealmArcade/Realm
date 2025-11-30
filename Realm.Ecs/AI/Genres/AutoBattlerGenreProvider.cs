using System.Numerics;
using System.Text.Json;
using Realm.Ecs.AI.Affordances;
using Realm.Ecs.AI.Policy;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Resources;

namespace Realm.Ecs.AI.Genres;

/// <summary>
///     The auto-battler rule set a bot plays by. It reads a gold balance, a shop and a board, and offers buying, rerolling
///     and levelling as affordances; what a purchase does to the world stays with the map.
/// </summary>
public class AutoBattlerGenreProvider : IAiGenreProvider
{
	/// <summary>How many features each auto-battler affordance carries, which is the length of a weight array.</summary>
	public const int AbFeatureCount = 8;
	/// <summary>The name the genre registry and saved profiles use for this genre.</summary>
	public string GenreName => "auto_battler";

	/// <summary>How many features an affordance of this genre carries.</summary>
	public int FeatureCount => AbFeatureCount;

	/// <summary>The feature names in the order a weight array indexes them, so a saved profile stays readable.</summary>
	public IReadOnlyList<string> FeatureNames { get; } = new string[]
	{
		"CostToBank",
		"SynergyTraitScore",
		"UpgradeProximity",
		"BoardPositioningBalance",
		"EconomyInterestThreshold",
		"ShopRerollVsLevelUtility",
		"HpPreservationUrgency",
		"ItemEquipSynergy"
	};

	/// <summary>The board positions a bought unit may stand on.</summary>
	public List<Vector3> BoardSlots { get; } = new();
	/// <summary>The bench positions a bought unit may wait in before it is placed on the board.</summary>
	public List<Vector3> BenchSlots { get; } = new();
	/// <summary>Every unit the shop may offer, with the cost and traits a decision reads.</summary>
	public List<AutoBattlerUnitDef> ShopPool { get; } = new();
	/// <summary>The unit ids the shop offers this round, which a reroll replaces.</summary>
	public List<string> CurrentShopOfferings { get; } = new();
	/// <summary>The gold one reroll costs.</summary>
	public int RerollCost { get; set; } = 2;
	/// <summary>The gold one level costs.</summary>
	public int LevelUpCost { get; set; } = 4;
	/// <summary>How many units the board may hold at once.</summary>
	public int MaxBoardUnits { get; set; } = 6;

	private readonly List<Entity> _friendlyBoardUnits = new(16);
	private readonly List<Entity> _friendlyBenchUnits = new(16);
	private readonly QueryDescription _playerResourcesQuery = new QueryDescription().WithAll<PlayerResources>();

	/// <summary>Fills the shop pool with the genre's default roster and opens the first offer from it.</summary>
	public AutoBattlerGenreProvider()
	{
		ShopPool.Add(new AutoBattlerUnitDef { Id = "footman", Cost = 1, PrimaryTrait = "Warrior", OriginTrait = "Human", IsFrontline = true });
		ShopPool.Add(new AutoBattlerUnitDef { Id = "archer", Cost = 1, PrimaryTrait = "Ranger", OriginTrait = "Elf", IsFrontline = false });
		ShopPool.Add(new AutoBattlerUnitDef { Id = "mage", Cost = 2, PrimaryTrait = "Mage", OriginTrait = "Human", IsFrontline = false });
		ShopPool.Add(new AutoBattlerUnitDef { Id = "knight", Cost = 3, PrimaryTrait = "Warrior", OriginTrait = "Human", IsFrontline = true });
		ShopPool.Add(new AutoBattlerUnitDef { Id = "assassin", Cost = 2, PrimaryTrait = "Rogue", OriginTrait = "Undead", IsFrontline = true });

		for (int i = 0; i < 5; i++)
		{
			CurrentShopOfferings.Add(ShopPool[i % ShopPool.Count].Id);
		}
	}

	/// <summary>The weight this genre gives each feature before a profile overrides it.</summary>
	/// <returns>One weight per feature of this genre.</returns>
	public float[] GetDefaultWeights()
	{
		return new float[AbFeatureCount]
		{
			-0.35f,
			0.90f,
			0.85f,
			0.70f,
			0.60f,
			0.50f,
			0.80f,
			0.40f
		};
	}

	/// <summary>The profile this genre starts a map with when the map states no weights of its own.</summary>
	/// <param name="mapName">The map the profile belongs to, which keeps saved profiles apart.</param>
	/// <returns>A profile holding the genre's default weights.</returns>
	public BotProfile CreateDefaultProfile(string mapName)
	{
		return new BotProfile
		{
			Genre = "auto_battler",
			MapName = mapName,
			DecisionIntervalSeconds = 1.0f,
			Weights = GetDefaultWeights()
		};
	}

	/// <summary>Takes the board, the bench, the shop and the costs the map declared as parameters.</summary>
	/// <param name="parameters">The map's parameter table, keyed by name.</param>
	public void ConfigureFromParameters(IReadOnlyDictionary<string, string> parameters)
	{
		if (parameters == null) return;

		TryUpdateListFromJson(parameters, "BoardSlotsJson", BoardSlots);
		TryUpdateListFromJson(parameters, "BenchSlotsJson", BenchSlots);
		TryUpdateListFromJson(parameters, "ShopOfferingsJson", CurrentShopOfferings);

		if (parameters.TryGetValue("RerollCost", out var rCost) && int.TryParse(rCost, out int rc))
		{
			RerollCost = rc;
		}

		if (parameters.TryGetValue("LevelUpCost", out var lCost) && int.TryParse(lCost, out int lc))
		{
			LevelUpCost = lc;
		}
	}

	private static void TryUpdateListFromJson<T>(IReadOnlyDictionary<string, string> parameters, string key, List<T> targetList)
	{
		if (!parameters.TryGetValue(key, out var json) || string.IsNullOrWhiteSpace(json)) return;

		try
		{
			var items = JsonSerializer.Deserialize<List<T>>(json);
			if (items != null)
			{
				targetList.Clear();
				targetList.AddRange(items);
			}
		}
		catch
		{
		}
	}

	/// <summary>Offers every action the current shop, a reroll and the level-up button make possible right now.</summary>
	/// <param name="world">The world the bot decides for.</param>
	/// <param name="playerIndex">The player the bot acts as.</param>
	/// <param name="destinationList">The list the affordances are written to; it is cleared first.</param>
	/// <param name="customContext">A context the caller passes through, unused by this genre.</param>
	public void ScanAffordances(EcsWorld world, int playerIndex, List<GenericAffordance> destinationList, object? customContext = null)
	{
		destinationList.Clear();
		_friendlyBoardUnits.Clear();
		_friendlyBenchUnits.Clear();

		Entity playerEntity = FindPlayerEntity(world, playerIndex);
		(int playerGold, int playerHealth) = GetPlayerStats(world, playerEntity);

		float hpUrgency = Math.Clamp((100 - playerHealth) / 100.0f, 0f, 1f);
		float interestThreshold = Math.Clamp((playerGold % 10) / 10.0f, 0f, 1f);

		ScanShopOfferings(playerGold, hpUrgency, interestThreshold, destinationList);
		ScanRerollAffordance(playerGold, hpUrgency, interestThreshold, destinationList);
		ScanLevelUpAffordance(playerGold, hpUrgency, interestThreshold, destinationList);
	}

	private Entity FindPlayerEntity(EcsWorld world, int playerIndex)
	{
		Entity foundEntity = Entity.Null;
		world.Query(in _playerResourcesQuery, (Entity pe) =>
		{
			if (world.Has<UnitOwnerPlayer>(pe) && world.Get<UnitOwnerPlayer>(pe).PlayerIndex == playerIndex)
			{
				foundEntity = pe;
			}
			else if (foundEntity == Entity.Null)
			{
				foundEntity = pe;
			}
		});
		return foundEntity;
	}

	private static (int gold, int health) GetPlayerStats(EcsWorld world, Entity playerEntity)
	{
		int gold = 25;
		int health = 100;

		if (!world.IsAlive(playerEntity)) return (gold, health);

		if (world.Has<PlayerResources>(playerEntity))
		{
			gold = world.Get<PlayerResources>(playerEntity).Gold;
		}

		if (world.Has<Health>(playerEntity))
		{
			health = (int)world.Get<Health>(playerEntity).Current;
		}

		return (gold, health);
	}

	private void ScanShopOfferings(int playerGold, float hpUrgency, float interestThreshold, List<GenericAffordance> destinationList)
	{
		for (int sIdx = 0; sIdx < CurrentShopOfferings.Count; sIdx++)
		{
			string offeringId = CurrentShopOfferings[sIdx];

			AutoBattlerUnitDef? matched = null;
			for (int poolIndex = 0; poolIndex < ShopPool.Count; poolIndex++)
			{
				AutoBattlerUnitDef candidate = ShopPool[poolIndex];
				if (!string.Equals(candidate.Id, offeringId, StringComparison.OrdinalIgnoreCase)) continue;

				matched = candidate;
				break;
			}

			AutoBattlerUnitDef unitDef = matched ?? new AutoBattlerUnitDef { Id = offeringId, Cost = 1 };

			if (playerGold < unitDef.Cost) continue;

			float costRatio = Math.Clamp((float)unitDef.Cost / Math.Max(1, playerGold), 0f, 1f);
			float synergyScore = string.Equals(unitDef.PrimaryTrait, "Warrior", StringComparison.OrdinalIgnoreCase) ? 0.85f : 0.6f;
			float upgradeProx = 0.7f;
			float posBalance = unitDef.IsFrontline ? 0.8f : 0.6f;

			float[] fVec = new float[AbFeatureCount]
			{
				costRatio,
				synergyScore,
				upgradeProx,
				posBalance,
				interestThreshold,
				0.4f,
				hpUrgency,
				0.5f
			};

			destinationList.Add(new GenericAffordance(
				Entity.Null,
				CommandIntent.Transact,
				Entity.Null,
				Vector3.Zero,
				$"buy_shop_unit:{unitDef.Id}:{sIdx}",
				fVec
			));
		}
	}

	private void ScanRerollAffordance(int playerGold, float hpUrgency, float interestThreshold, List<GenericAffordance> destinationList)
	{
		if (playerGold < RerollCost) return;

		float costRatio = Math.Clamp((float)RerollCost / Math.Max(1, playerGold), 0f, 1f);
		float[] fVec = new float[AbFeatureCount]
		{
			costRatio,
			0.3f,
			0.5f,
			0.3f,
			interestThreshold,
			0.75f,
			hpUrgency,
			0.2f
		};

		destinationList.Add(new GenericAffordance(
			Entity.Null,
			CommandIntent.Interact,
			Entity.Null,
			Vector3.Zero,
			"reroll_shop",
			fVec
		));
	}

	private void ScanLevelUpAffordance(int playerGold, float hpUrgency, float interestThreshold, List<GenericAffordance> destinationList)
	{
		if (playerGold < LevelUpCost) return;

		float costRatio = Math.Clamp((float)LevelUpCost / Math.Max(1, playerGold), 0f, 1f);
		float[] fVec = new float[AbFeatureCount]
		{
			costRatio,
			0.6f,
			0.2f,
			0.5f,
			interestThreshold,
			0.65f,
			hpUrgency,
			0.3f
		};

		destinationList.Add(new GenericAffordance(
			Entity.Null,
			CommandIntent.Interact,
			Entity.Null,
			Vector3.Zero,
			"levelup_shop",
			fVec
		));
	}

	/// <summary>
	///     Hands the chosen affordance to the map, which owns what a shop purchase, a reroll or a level actually changes.
	/// </summary>
	/// <param name="world">The world the action is taken in.</param>
	/// <param name="playerIndex">The player that acts.</param>
	/// <param name="aff">The affordance the policy chose.</param>
	/// <param name="customActionCallback">The map's callback that performs the action, when it registered one.</param>
	public void ExecuteAction(EcsWorld world, int playerIndex, in GenericAffordance aff, Action<int, string, Vector3, string, string>? customActionCallback = null)
	{
		customActionCallback?.Invoke(playerIndex, aff.ActionId, aff.TargetPosition, aff.Intent.ToString(), aff.PayloadId);
	}
}