using System.Diagnostics;
using System.Numerics;
using Realm.Ecs.AI.Genres.Common;
using Realm.Ecs.Components.Combat;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;

namespace Realm.Ecs.AI.Affordances;

/// <summary>
/// Enumerates the commands a map's own units expose without asking the map author to write any AI code: the abilities
/// a unit carries, the units and buildings its production declares, and the movement and combat orders every mobile
/// unit can be given. Masking comes from ECS state and template metadata, never from reflection, and the enumeration
/// is bounded with an explicit, documented order so a candidate id and its tie-break are predictable.
/// </summary>
public class EngineCommandDecisionProvider
{
	public const int MaximumCandidates = 48;
	public const int MaximumAbilitiesPerUnit = 6;
	public const int MaximumAttackTargetsPerUnit = 2;
	public const float RetreatHealthFraction = 0.35f;
	public const int ProductionQueueLimit = 5;

	private readonly AiCommandCatalogue _catalogue;
	private readonly List<(Entity Unit, Vector3 Position, float HealthRatio, bool CanFight, bool CanMove)> _friendlyUnits = new(64);
	private readonly List<(Entity Unit, Vector3 Position, float Damage)> _enemyUnits = new(48);
	private readonly QueryDescription _positionQuery = new QueryDescription().WithAll<Position>().WithNone<Dead>();
	private readonly QueryDescription _playerResourcesQuery = new QueryDescription().WithAll<PlayerResources>();

	public EngineCommandDecisionProvider(AiCommandCatalogue? catalogue = null)
	{
		_catalogue = catalogue ?? new AiCommandCatalogue();
	}

	public FeatureSchema Schema => FeatureSchemaCatalog.EngineDefaults;

	public int LastCandidateCount { get; private set; }

	public int LastPrunedCount { get; private set; }

	public long LastScanTicks { get; private set; }

	public double LastScanMilliseconds => LastScanTicks * 1000.0 / Stopwatch.Frequency;

	/// <summary>
	/// How many scans this provider ran, which is the n behind the aggregate cost below. The per-decision budget is one
	/// second; these numbers are what a run reports instead of the cost being measurable only inside the process.
	/// </summary>
	public int ScanCount { get; private set; }

	public long TotalScanTicks { get; private set; }

	public long MaxScanTicks { get; private set; }

	public long TotalCandidates { get; private set; }

	public int TotalPruned { get; private set; }

	public double MeanScanMilliseconds => ScanCount == 0 ? 0.0 : TotalScanTicks * 1000.0 / Stopwatch.Frequency / ScanCount;

	public double MaxScanMilliseconds => MaxScanTicks * 1000.0 / Stopwatch.Frequency;

	public double MeanCandidateCount => ScanCount == 0 ? 0.0 : (double)TotalCandidates / ScanCount;

	public int Scan(EcsWorld world, int playerIndex, List<GenericAffordance> destination)
	{
		long started = Stopwatch.GetTimestamp();
		destination.Clear();
		_friendlyUnits.Clear();
		_enemyUnits.Clear();

		Vector3 enemyCenterAccumulator = Vector3.Zero;
		Vector3 friendlyCenterAccumulator = Vector3.Zero;

		foreach (Entity entity in world.Query(in _positionQuery))
		{
			ref Position position = ref world.Get<Position>(entity);
			int ownerIndex = AiGenreUtils.GetOwnerIndex(world, entity);
			if (ownerIndex == playerIndex)
			{
				_friendlyUnits.Add((entity, position.Value, HealthRatioOf(world, entity), CanFight(world, entity), !world.Has<Building>(entity)));
				friendlyCenterAccumulator += position.Value;
			}
			else if (ownerIndex > 0)
			{
				_enemyUnits.Add((entity, position.Value, AttackDamageOf(world, entity)));
				enemyCenterAccumulator += position.Value;
			}
		}

		Vector3 enemyCenter = _enemyUnits.Count > 0 ? enemyCenterAccumulator / _enemyUnits.Count : Vector3.Zero;
		Vector3 friendlyCenter = _friendlyUnits.Count > 0 ? friendlyCenterAccumulator / _friendlyUnits.Count : Vector3.Zero;
		int playerGold = PlayerGoldOf(world, playerIndex);

		for (int unitIndex = 0; unitIndex < _friendlyUnits.Count; unitIndex++)
		{
			(Entity unit, Vector3 unitPosition, float healthRatio, _, _) = _friendlyUnits[unitIndex];
			if (!world.IsAlive(unit)) continue;
			AddAbilityCandidates(world, unit, unitPosition, healthRatio, playerGold, destination);
		}

		for (int unitIndex = 0; unitIndex < _friendlyUnits.Count; unitIndex++)
		{
			(Entity unit, Vector3 unitPosition, float healthRatio, _, _) = _friendlyUnits[unitIndex];
			if (!world.IsAlive(unit)) continue;
			AddProductionCandidates(world, unit, unitPosition, healthRatio, playerGold, destination);
		}

		for (int unitIndex = 0; unitIndex < _friendlyUnits.Count; unitIndex++)
		{
			(Entity unit, Vector3 unitPosition, float healthRatio, bool canFight, _) = _friendlyUnits[unitIndex];
			if (!world.IsAlive(unit) || !canFight || _enemyUnits.Count == 0) continue;
			AddAttackCandidates(unit, unitPosition, healthRatio, playerGold, destination);
		}

		for (int unitIndex = 0; unitIndex < _friendlyUnits.Count; unitIndex++)
		{
			(Entity unit, Vector3 unitPosition, float healthRatio, _, bool canMove) = _friendlyUnits[unitIndex];
			if (!world.IsAlive(unit) || !canMove) continue;
			if (healthRatio > RetreatHealthFraction) continue;

			Vector3 retreatTarget = ResolveRetreatPosition(unitPosition, enemyCenter, friendlyCenter);
			float distance = Vector3.Distance(unitPosition, retreatTarget);
			destination.Add(new GenericAffordance(unit, CommandIntent.MoveTo, Entity.Null, retreatTarget, "engine/retreat", Features(healthRatio, 0.1f, distance / 50.0f, 0.0f, 0.0f, playerGold, distance, 0.95f))
				.WithGroupingKey("engine/retreat")
				.WithOrigin(AiCandidateOrigin.EngineDefaults));
		}

		for (int unitIndex = 0; unitIndex < _friendlyUnits.Count; unitIndex++)
		{
			(Entity unit, Vector3 unitPosition, float healthRatio, _, bool canMove) = _friendlyUnits[unitIndex];
			if (!world.IsAlive(unit) || !canMove || _enemyUnits.Count == 0) continue;

			float distance = Vector3.Distance(unitPosition, enemyCenter);
			destination.Add(new GenericAffordance(unit, CommandIntent.MoveTo, Entity.Null, enemyCenter, "engine/move", Features(healthRatio, 0.5f, distance / 50.0f, 0.0f, 0.0f, playerGold, distance, 0.4f))
				.WithGroupingKey("engine/move")
				.WithOrigin(AiCandidateOrigin.EngineDefaults));
		}

		LastCandidateCount = destination.Count;
		LastPrunedCount = Math.Max(0, destination.Count - MaximumCandidates);
		ScanCount++;
		TotalCandidates += LastCandidateCount;
		TotalPruned += LastPrunedCount;

		FeatureSchema schema = Schema;
		for (int candidateIndex = 0; candidateIndex < destination.Count; candidateIndex++)
		{
			destination[candidateIndex] = destination[candidateIndex].WithSchema(schema);
		}

		if (destination.Count > MaximumCandidates) destination.RemoveRange(MaximumCandidates, destination.Count - MaximumCandidates);

		LastScanTicks = Stopwatch.GetTimestamp() - started;
		TotalScanTicks += LastScanTicks;
		if (LastScanTicks > MaxScanTicks) MaxScanTicks = LastScanTicks;
		return destination.Count;
	}

	private void AddAbilityCandidates(EcsWorld world, Entity unit, Vector3 unitPosition, float healthRatio, int playerGold, List<GenericAffordance> destination)
	{
		if (!world.Has<AbilityState>(unit)) return;

		ref AbilityState abilities = ref world.Get<AbilityState>(unit);
		int abilityCount = Math.Min(abilities.Count, MaximumAbilitiesPerUnit);
		for (int abilityIndex = 0; abilityIndex < abilityCount; abilityIndex++)
		{
			string? abilityId = abilities.Get(abilityIndex);
			if (string.IsNullOrWhiteSpace(abilityId)) continue;
			if (!IsAbilityReady(world, unit, abilityId)) continue;

			Vector3 targetPosition = unitPosition;
			float targetThreat = 0.0f;
			if (TryFindNearestEnemy(unitPosition, out Vector3 enemyPosition, out float enemyThreat))
			{
				targetPosition = enemyPosition;
				targetThreat = enemyThreat;
			}

			float distance = Vector3.Distance(unitPosition, targetPosition);
			// The genre providers key a cast as 'ability/<id>'. A map's AbilityState carries the bare id, so it is given
			// the same family prefix here: otherwise '--decision-family ability/' would not disable the engine's own cast
			// candidates, and a balance run would compare two seats that both still had every ability.
			string groupingKey = abilityId.StartsWith("ability/", StringComparison.OrdinalIgnoreCase) ? abilityId : "ability/" + abilityId;
			destination.Add(new GenericAffordance(unit, CommandIntent.Cast, Entity.Null, targetPosition, abilityId, Features(healthRatio, targetThreat, distance / 50.0f, 0.0f, 1.0f, playerGold, distance, 1.0f))
				.WithGroupingKey(groupingKey)
				.WithTemplate(abilityId, 0.0f)
				.WithOrigin(AiCandidateOrigin.EngineDefaults));
		}
	}

	private void AddProductionCandidates(EcsWorld world, Entity unit, Vector3 unitPosition, float healthRatio, int playerGold, List<GenericAffordance> destination)
	{
		if (!world.Has<ProductionQueue>(unit) || !world.Has<DefinitionId>(unit)) return;

		ref ProductionQueue queue = ref world.Get<ProductionQueue>(unit);
		if (queue.Count >= ProductionQueueLimit) return;

		string definitionId = world.Get<DefinitionId>(unit).Value;
		IReadOnlyList<string> options = _catalogue.ProductionOptions(definitionId);
		for (int optionIndex = 0; optionIndex < options.Count; optionIndex++)
		{
			AiCommandDescriptor descriptor = _catalogue.DescribeProductionOption(options[optionIndex]);
			destination.Add(new GenericAffordance(unit, descriptor.Verb, Entity.Null, unitPosition, descriptor.ActionId, Features(healthRatio, 0.5f, 0.0f, 0.3f, 0.0f, playerGold, 0.0f, 0.8f))
				.WithGroupingKey(descriptor.GroupingKey)
				.WithTemplate(descriptor.TemplateId, descriptor.Cost)
				.WithOrigin(AiCandidateOrigin.EngineDefaults));
		}
	}

	private void AddAttackCandidates(Entity unit, Vector3 unitPosition, float healthRatio, int playerGold, List<GenericAffordance> destination)
	{
		if (_enemyUnits.Count == 0) return;

		(Entity Unit, Vector3 Position, float Damage) nearest = default;
		(Entity Unit, Vector3 Position, float Damage) secondNearest = default;
		float nearestDistanceSquared = float.MaxValue;
		float secondDistanceSquared = float.MaxValue;

		for (int index = 0; index < _enemyUnits.Count; index++)
		{
			(Entity enemy, Vector3 position, float damage) = _enemyUnits[index];
			float distanceSquared = Vector3.DistanceSquared(unitPosition, position);
			if (distanceSquared < nearestDistanceSquared)
			{
				secondNearest = nearest;
				secondDistanceSquared = nearestDistanceSquared;
				nearest = (enemy, position, damage);
				nearestDistanceSquared = distanceSquared;
			}
			else if (distanceSquared < secondDistanceSquared)
			{
				secondNearest = (enemy, position, damage);
				secondDistanceSquared = distanceSquared;
			}
		}

		AddAttackCandidate(unit, unitPosition, healthRatio, playerGold, nearest.Unit, nearest.Position, nearest.Damage, "engine/attack", 0.9f, destination);
		if (MaximumAttackTargetsPerUnit > 1 && secondNearest.Unit != Entity.Null)
		{
			AddAttackCandidate(unit, unitPosition, healthRatio, playerGold, secondNearest.Unit, secondNearest.Position, secondNearest.Damage, "engine/attack_second", 0.85f, destination);
		}
	}

	private void AddAttackCandidate(Entity unit, Vector3 unitPosition, float healthRatio, int playerGold, Entity target, Vector3 targetPosition, float targetDamage, string groupingKey, float priority, List<GenericAffordance> destination)
	{
		if (target == Entity.Null) return;

		float distance = Vector3.Distance(unitPosition, targetPosition);
		destination.Add(new GenericAffordance(unit, CommandIntent.Attack, target, targetPosition, groupingKey, Features(healthRatio, Math.Clamp(targetDamage / 100.0f, 0.0f, 1.0f), distance / 50.0f, 0.0f, 0.0f, playerGold, distance, priority))
			.WithGroupingKey(groupingKey)
			.WithOrigin(AiCandidateOrigin.EngineDefaults));
	}

	private bool TryFindNearestEnemy(Vector3 unitPosition, out Vector3 nearestPosition, out float threat)
	{
		nearestPosition = Vector3.Zero;
		threat = 0.0f;
		float nearestDistanceSquared = float.MaxValue;
		bool found = false;

		for (int index = 0; index < _enemyUnits.Count; index++)
		{
			(Entity enemy, Vector3 position, float damage) = _enemyUnits[index];
			float distanceSquared = Vector3.DistanceSquared(unitPosition, position);
			if (enemy == Entity.Null || distanceSquared >= nearestDistanceSquared) continue;

			nearestDistanceSquared = distanceSquared;
			nearestPosition = position;
			threat = Math.Clamp(damage / 100.0f, 0.0f, 1.0f);
			found = true;
		}

		return found;
	}

	private static Vector3 ResolveRetreatPosition(Vector3 unitPosition, Vector3 enemyCenter, Vector3 friendlyCenter)
	{
		Vector3 awayFromEnemy = unitPosition - enemyCenter;
		if (awayFromEnemy.LengthSquared() < 0.0001f) awayFromEnemy = friendlyCenter - unitPosition;
		if (awayFromEnemy.LengthSquared() < 0.0001f) awayFromEnemy = Vector3.UnitX;

		return unitPosition + Vector3.Normalize(awayFromEnemy) * 15.0f;
	}

	private static bool IsAbilityReady(EcsWorld world, Entity unit, string abilityId)
	{
		if (!world.Has<SpellCooldowns>(unit)) return true;

		ref SpellCooldowns cooldowns = ref world.Get<SpellCooldowns>(unit);
		return !cooldowns.TryGetValue(abilityId, out float remaining) || remaining <= 0.0f;
	}

	private static bool CanFight(EcsWorld world, Entity unit)
	{
		return world.Has<Attack>(unit) && world.Get<Attack>(unit).Damage > 0.0f;
	}

	private static float HealthRatioOf(EcsWorld world, Entity entity)
	{
		if (!world.Has<Health>(entity)) return 1.0f;

		ref Health health = ref world.Get<Health>(entity);
		return Math.Clamp(health.Current / Math.Max(1.0f, health.Max), 0.0f, 1.0f);
	}

	private static float AttackDamageOf(EcsWorld world, Entity entity)
	{
		return world.Has<Attack>(entity) ? world.Get<Attack>(entity).Damage : 0.0f;
	}

	private int PlayerGoldOf(EcsWorld world, int playerIndex)
	{
		int gold = 0;
		bool found = false;

		foreach (Entity playerEntity in world.Query(in _playerResourcesQuery))
		{
			if (world.Has<UnitOwnerPlayer>(playerEntity) && world.Get<UnitOwnerPlayer>(playerEntity).PlayerIndex == playerIndex)
			{
				return world.Get<PlayerResources>(playerEntity).Gold;
			}

			if (!found)
			{
				gold = world.Get<PlayerResources>(playerEntity).Gold;
				found = true;
			}
		}

		return found ? gold : 0;
	}

	private float[] Features(float healthRatio, float targetThreat, float rangeFactor, float costToBank, float cooldownReady, int playerGold, float distance, float groupingPriority)
	{
		return new float[8]
		{
			Math.Clamp(healthRatio, 0.0f, 1.0f),
			Math.Clamp(targetThreat, 0.0f, 1.0f),
			Math.Clamp(rangeFactor, 0.0f, 1.0f),
			Math.Clamp(costToBank, 0.0f, 1.0f),
			Math.Clamp(cooldownReady, 0.0f, 1.0f),
			Math.Clamp(playerGold / 1000.0f, 0.0f, 1.0f),
			Math.Clamp(distance / 100.0f, 0.0f, 1.0f),
			Math.Clamp(groupingPriority, 0.0f, 1.0f)
		};
	}
}
