using System;
using System.Collections.Generic;
using Realm.Ecs.Components.Abilities;
using Realm.Ecs.Components.Combat;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Meta;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Stats;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Components.Terrain;

namespace Realm.Ecs;

/// <summary>
///     The identifier each component type is known by inside this process. The canonical types are registered up front and
///     take the index of their entry in that list, so their identifiers are fixed and comparable between builds. Any other
///     type is assigned the next identifier the first time it is touched, which means the identifier depends on first-touch
///     order and is therefore only meaningful in this process: canonical identifiers are the ones that cross the wire,
///     through the replicated component table, and a dynamic identifier never does.
///     <para>
///         The registry is owned by whichever thread touches a type first, and the lock is what makes that first touch
///         single. A canonical identifier is assigned once while the type is loaded, so the lock is not on any steady-state
///         path; a dynamic type is the case to keep out of a publish lane, because assigning one there also creates the
///         component buffer on that lane, and the world refuses a structural change made under a worker lease.
///     </para>
/// </summary>
public static class ComponentTypeRegistry
{
	private static readonly Dictionary<string, int> _typeIds = new(StringComparer.Ordinal);
	private static readonly object _lock = new();
	private static int _nextDynamicId;

	static ComponentTypeRegistry()
	{
		RegisterCanonicalTypes();
	}

	private static void RegisterCanonicalTypes()
	{
		var canonicalTypes = new[]
		{
			typeof(Position),
			typeof(PreviousPosition),
			typeof(Health),
			typeof(Owner),
			typeof(Mana),
			typeof(ManaRegen),
			typeof(CollisionRadius),
			typeof(CollisionScale),
			typeof(Cooldowns),
			typeof(SpellCooldowns),
			typeof(ConsumableAttachment),
			typeof(DefinitionId),
			typeof(CustomMetadata),
			typeof(CombatAlertState),
			typeof(CountdownState),
			typeof(DecalIdentity),
			typeof(DecalSpawnRequest),
			typeof(EditorState),
			typeof(GroundLoot),
			typeof(InputState),
			typeof(Inventory),
			typeof(LeaderboardState),
			typeof(ModifierState),
			typeof(NetworkMappingState),
			typeof(NetworkState),
			typeof(OccupiedZones),
			typeof(PlayerPopulation),
			typeof(PlayerUpgrades),
			typeof(ProductionQueue),
			typeof(PropIdentity),
			typeof(PropSpawnRequest),
			typeof(RallyPoint),
			typeof(ReplayState),
			typeof(ScriptPlayer),
			typeof(ScriptPlayersState),
			typeof(ScriptZonesState),
			typeof(SpectatorPerspective),
			typeof(SummaryTableState),
			typeof(TowerUpgradeLevel),
			typeof(UnitOwnerPlayer),
			typeof(UnitSpawnRequest),
			typeof(VFXQueue),
			typeof(VFXRequest),
			typeof(WorldState),
			typeof(ZoneBounds),
			typeof(Attack),
			typeof(AutoCombatState),
			typeof(CombatTargeting),
			typeof(Weapon),
			typeof(Weapons),
			typeof(Resistances),
			typeof(TargetIntel),
			typeof(Ability),
			typeof(HasAbilities),
			typeof(AbilityState),
			typeof(AutoCastState),
			typeof(Realm.Ecs.Components.Core.CastTarget),
			typeof(BuffState),
			typeof(Buffs),
			typeof(MovementStats),
			typeof(MoveTo),
			typeof(Velocity),
			typeof(AttackMove),
			typeof(Follow),
			typeof(HoldPosition),
			typeof(LatestDescription),
			typeof(RenderPosition),
			typeof(TraversableTerrain),
			typeof(Patrol),
			typeof(WaypointBuffer),
			typeof(WaypointQueue),
			typeof(PlayerResources),
			typeof(Gatherer),
			typeof(ResourceNode),
			typeof(ResourceCost),
			typeof(BuildQueue),
			typeof(BuildTask),
			typeof(ConstructionState),
			typeof(Food),
			typeof(Gold),
			typeof(Stone),
			typeof(Wood),
			typeof(ArmorStat),
			typeof(AttackDamage),
			typeof(Realm.Ecs.Components.Combat.AttackSpeedMultiplier),
			typeof(Realm.Ecs.Components.Stats.AttackSpeedStat),
			typeof(DerivedCombatStats),
			typeof(HealthStat),
			typeof(MovementSpeed),
			typeof(StatModifier),
			typeof(Stats),
			typeof(UnitAttributes),
			typeof(UnitBaseStats),
			typeof(Attackable),
			typeof(Building),
			typeof(BypassPopulationTag),
			typeof(Caster),
			typeof(Dead),
			typeof(Hero),
			typeof(Invulnerable),
			typeof(Movable),
			typeof(Player),
			typeof(Prop),
			typeof(SpellImmune),
			typeof(UnderConstruction),
			typeof(Unit),
			typeof(Experience),
			typeof(Icon),
			typeof(Level),
			typeof(Model),
			typeof(ModelScale),
			typeof(Name),
			typeof(ReplayAnimationState),
			typeof(Rotation3D),
			typeof(RotationY),
			typeof(PreviousRotationY),
			typeof(ShroudState),
			typeof(TerrainCell),
			typeof(TerrainColorsState),
			typeof(TerrainPathingFlags),
			typeof(TerrainState),
			typeof(TerrainSwatchConfig),
			typeof(WeatherState),
			typeof(PlayerRelationshipMatrix),
			typeof(PlayerTeam),
			typeof(CommandsFrozen),
			typeof(OverheadBarsHidden),
			typeof(AnimationsFrozen),
			typeof(AttackTarget),
			typeof(LastAttacker),
			typeof(AbsorbShield),
			typeof(AttackSpeedStat),
			typeof(OverheadBadge),
			typeof(PlayerDamageEffectiveness),
			typeof(PlayerOrdersLocked),
			typeof(Dormant),
			typeof(RepairableBuilding),
			typeof(RepairWorker),
			typeof(RepairTask),
			typeof(Worker),
			typeof(PickupTask),
			typeof(DropItemTask),
			typeof(SoulboundItems),
			typeof(IncludeInDefaultHotkeySelection),
			typeof(StandardCommandsHidden),
			typeof(SelectionRadius)
		};

		for (int i = 0; i < canonicalTypes.Length; i++)
		{
			string key = canonicalTypes[i].FullName ?? canonicalTypes[i].Name;
			_typeIds[key] = i;
		}

		_nextDynamicId = canonicalTypes.Length;
		VerifySharedComponentIds();
	}

	/// <summary>
	///     Fails the registry when a component a map script reaches through shared memory is not registered under the
	///     identifier <see cref="ComponentIds" /> declares for it.
	/// </summary>
	/// <remarks>
	///     The canonical identifiers come from this list's order, while a map script uses the constants, so inserting a type
	///     above, removing one or reordering the list silently moves every later identifier and leaves the script reading the
	///     wrong array or mask bit. Refusing to start states which type drifted instead of leaving a map to misbehave.
	/// </remarks>
	private static void VerifySharedComponentIds()
	{
		(Type Type, int DeclaredId)[] sharedComponents =
		{
			(typeof(Position), ComponentIds.Position),
			(typeof(PreviousPosition), ComponentIds.PreviousPosition),
			(typeof(Health), ComponentIds.Health),
			(typeof(Mana), ComponentIds.Mana),
			(typeof(PlayerPopulation), ComponentIds.PlayerPopulation),
			(typeof(ScriptPlayer), ComponentIds.ScriptPlayer),
			(typeof(UnitOwnerPlayer), ComponentIds.UnitOwnerPlayer),
			(typeof(Attack), ComponentIds.Attack),
			(typeof(Resistances), ComponentIds.Resistances),
			(typeof(MovementStats), ComponentIds.MovementStats),
			(typeof(PlayerResources), ComponentIds.PlayerResources),
			(typeof(Building), ComponentIds.Building),
			(typeof(Dead), ComponentIds.Dead),
			(typeof(Hero), ComponentIds.Hero),
			(typeof(Worker), ComponentIds.Worker),
			(typeof(Invulnerable), ComponentIds.Invulnerable),
			(typeof(Unit), ComponentIds.Unit),
			(typeof(Experience), ComponentIds.Experience),
			(typeof(Level), ComponentIds.Level),
			(typeof(ModelScale), ComponentIds.ModelScale),
			(typeof(RotationY), ComponentIds.RotationY),
			(typeof(PreviousRotationY), ComponentIds.PreviousRotationY),
			(typeof(CommandsFrozen), ComponentIds.CommandsFrozen),
			(typeof(AnimationsFrozen), ComponentIds.AnimationsFrozen),
			(typeof(OverheadBarsHidden), ComponentIds.OverheadBarsHidden),
			(typeof(PlayerDamageEffectiveness), ComponentIds.PlayerDamageEffectiveness),
			(typeof(PlayerOrdersLocked), ComponentIds.PlayerOrdersLocked),
			(typeof(StandardCommandsHidden), ComponentIds.StandardCommandsHidden)
		};

		for (int index = 0; index < sharedComponents.Length; index++)
		{
			Type type = sharedComponents[index].Type;
			int declaredId = sharedComponents[index].DeclaredId;
			string key = type.FullName ?? type.Name;
			if (_typeIds[key] == declaredId) continue;

			throw new InvalidOperationException($"Component '{key}' is registered under identifier {_typeIds[key]}, but ComponentIds declares {declaredId}. A map script reaches that component through shared memory by the declared identifier, so the canonical list and ComponentIds have to name the same identifier.");
		}
	}

	/// <summary>Reads the identifier a component type already holds, without registering a new one.</summary>
	/// <typeparam name="T">The component type.</typeparam>
	/// <returns>The identifier the type holds.</returns>
	public static int GetId<T>() => ComponentType<T>.Id;

	/// <summary>
	/// Assigns the identifier a component type is known by, or returns the one it already holds. A type outside the
	/// canonical list takes the next free identifier, which ties that identifier to the order types are first touched.
	/// </summary>
	/// <typeparam name="T">The component type.</typeparam>
	/// <returns>The identifier the type is registered under.</returns>
	public static int AssignId<T>()
	{
		string key = typeof(T).FullName ?? typeof(T).Name;
		lock (_lock)
		{
			if (_typeIds.TryGetValue(key, out int existingId))
			{
				return existingId;
			}

			int id = _nextDynamicId++;
			if (id >= 256)
			{
				throw new InvalidOperationException($"Exceeded maximum component type limit of 256. Attempted ID: {id} for {key}");
			}
			_typeIds[key] = id;
			return id;
		}
	}

	/// <summary>How many component types this process has registered.</summary>
	public static int Count
	{
		get
		{
			lock (_lock)
			{
				return _nextDynamicId;
			}
		}
	}
}

/// <summary>
/// The identifier one component type is registered under, resolved once when the type is first touched so every read of
/// it costs nothing and every reader sees the same value.
/// </summary>
/// <typeparam name="T">The component type.</typeparam>
public static class ComponentType<T>
{
	/// <summary>The identifier the component type is registered under in this process.</summary>
	public static readonly int Id = ComponentTypeRegistry.AssignId<T>();
}
