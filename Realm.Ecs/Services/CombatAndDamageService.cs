using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Realm.Ecs;
using DotRecast.Detour;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Combat;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Components.Terrain;
using Realm.Ecs.Services;

namespace Realm.Ecs.Services
{
	/// <summary>
	///     Resolves every attack in a match: it acquires targets, applies damage through resistance and mitigation, runs
	///     splash, healing and alerts, and asks the presentation layer to draw what it decided. The service reads and
	///     writes the world directly and keeps its own scratch buffers, so a tick allocates nothing.
	/// </summary>
	public partial class CombatAndDamageService
	{
		private readonly SimulationContext _context;

		/// <summary>Answers whether the match is running with cooldowns switched off, which a cheat sets and a server does not.</summary>
		public Func<bool>? UnlimitedPowerProvider { get; set; }

		/// <summary>The tuning the match is running under, resolved per call so a map can change it between ticks.</summary>
		public CombatConfig Config => _context.ActiveCombatConfig;

		private const float UnderAttackAlertCooldown = 8f;

		private static float Distance(Vector3 a, Vector3 b)
		{
			return (a - b).Length();
		}

		private bool IsFlying(Entity entity)
		{
			return _context.World.Has<TraversableTerrain>(entity)
			       && ((TerrainPathingFlags)_context.World.Get<TraversableTerrain>(entity).Value & TerrainPathingFlags.Flying) != 0;
		}

		private bool CanAttackTarget(Entity attacker, Entity target)
		{
			if (!IsFlying(target))
			{
				return true;
			}

			if (!_context.World.Has<CombatTargeting>(attacker))
			{
				return true;
			}

			return _context.World.Get<CombatTargeting>(attacker).CanTargetAir;
		}

		/// <summary>
		///     One enemy captured during an acquisition scan, holding the values the scan and the range check need so the
		///     decision is made from the snapshot instead of re-reading the world per candidate.
		/// </summary>
		public readonly struct TargetCandidateSnapshot
		{
			/// <summary>The enemy entity this snapshot describes.</summary>
			public readonly Entity Entity;
			/// <summary>Where the enemy stood when the scan captured it.</summary>
			public readonly Vector3 Position;
			/// <summary>Seat the enemy belongs to, so an ally is skipped without reading its owner again.</summary>
			public readonly int PlayerIndex;
			/// <summary>Whether the enemy flies, which decides whether an attacker that cannot hit air skips it.</summary>
			public readonly bool IsFlying;
			/// <summary>Authored collision radius of the enemy, used to measure edge-to-edge distance.</summary>
			public readonly float TargetCollisionRadius;
			/// <summary>Contact radius the enemy is treated as having, which a melee attacker closes to.</summary>
			public readonly float UnitContactRadius;

			/// <summary>Captures one enemy for the rest of the scan, so no field of it is read from the world again.</summary>
			public TargetCandidateSnapshot(Entity entity, Vector3 position, int playerIndex, bool isFlying, float targetCollisionRadius, float unitContactRadius)
			{
				Entity = entity;
				Position = position;
				PlayerIndex = playerIndex;
				IsFlying = isFlying;
				TargetCollisionRadius = targetCollisionRadius;
				UnitContactRadius = unitContactRadius;
			}
		}

		/// <summary>
		///     Everything one attacker needs for a target scan, copied out once so the scan does not re-read the attacker's
		///     components for every enemy it considers.
		/// </summary>
		public struct AttackerSnapshot
		{
			/// <summary>The attacking entity.</summary>
			public Entity Entity;
			/// <summary>Where the attacker stood when the scan captured it.</summary>
			public Vector3 Position;
			/// <summary>Furthest distance the attacker may strike at.</summary>
			public float AttackRange;
			/// <summary>Seat the attacker fights for, so its allies are skipped.</summary>
			public int PlayerIndex;
			/// <summary>Whether the attacker flies.</summary>
			public bool IsFlying;
			/// <summary>Whether the attacker may strike a flying target at all.</summary>
			public bool CanTargetAir;
			/// <summary>Whether the attacker fights on foot at contact distance, which decides how it closes in.</summary>
			public bool IsGroundMelee;
			/// <summary>Squared distance to scan for enemies, already enlarged by the attacker's reach.</summary>
			public float ScanMaxDistSq;
			/// <summary>Authored collision radius of the attacker.</summary>
			public float TargetCollisionRadius;
			/// <summary>Contact radius of the attacker, which a melee fight closes to.</summary>
			public float UnitContactRadius;
			/// <summary>Navmesh query flags the attacker may path over when it judges reachability.</summary>
			public int IncludeFlags;
			/// <summary>The target the attacker already had, so it is kept instead of replaced by a nearer enemy.</summary>
			public Entity SelectedTarget;
		}

		/// <summary>
		///     One enemy found by the grid-free local scan, carrying the squared distance it was found at so the nearest can be
		///     chosen without measuring it again.
		/// </summary>
		private struct LocalScanCandidate
		{
			/// <summary>The enemy the scan found.</summary>
			public Entity Enemy;
			/// <summary>Where the enemy stood when the scan found it.</summary>
			public Vector3 Position;
			/// <summary>Authored collision radius of the enemy.</summary>
			public float TargetCollisionRadius;
			/// <summary>Contact radius the enemy is treated as having.</summary>
			public float UnitContactRadius;
			/// <summary>Whether the enemy flies.</summary>
			public bool IsFlying;
			/// <summary>Squared distance to the attacker that scanned it.</summary>
			public float DistSq;
		}

		private TargetCandidateSnapshot[] _targetCandidateArray = new TargetCandidateSnapshot[512];

		private int _targetCandidateCount = 0;

		private AttackerSnapshot[] _attackerArray = new AttackerSnapshot[256];

		private int _attackerCount = 0;

		private DtNavMesh? _currentNavMesh;

		private DtNavMeshQuery? _currentNavMeshQuery;

		private readonly ThreadLocal<NavMeshPathfinder> _threadLocalPathfinder = new(() => new NavMeshPathfinder());

		private readonly ThreadLocal<(DtNavMesh? Mesh, DtNavMeshQuery? Query)> _threadLocalNavQuery = new();

		private readonly List<(Entity Attacker, AttackTarget Target)> _tickNewAttackTargets = new();

		private readonly List<(Entity Target, Entity Attacker)> _tickActionsToAddLastAttacker = new();

		private readonly List<Entity> _tickActionsToRemoveTarget = new();

		private readonly List<(Entity Attacker, Vector3 TargetPos)> _tickActionsToChase = new();

		private readonly List<Entity> _tickActionsToStopChasing = new();

		private readonly List<Entity> _tickUnitsToKill = new();

		private readonly List<Entity> _clearedReferenceEntities = new();

		private readonly QueryDescription _attackTargetReferenceQuery = new QueryDescription().WithAll<AttackTarget>();

		private readonly QueryDescription _followReferenceQuery = new QueryDescription().WithAll<Follow>();

		private readonly QueryDescription _lastAttackerReferenceQuery = new QueryDescription().WithAll<LastAttacker>();

		private readonly EntityCallback<AttackTarget> _attackTargetReferenceDelegate;

		private readonly EntityCallback<Follow> _followReferenceDelegate;

		private readonly EntityCallback<LastAttacker> _lastAttackerReferenceDelegate;

		private Entity _clearedReferenceTarget;

		private readonly List<Entity> _tickHealRemoveTargets = new();

		private readonly List<(Entity Healer, Vector3 TargetPos)> _tickHealChaseTargets = new();

		private readonly List<Entity> _tickHealStopChasing = new();

		private float _combatDelta = 0f;

		private float _combatTotalTime = 0f;

		private const float ChaseProgressEpsilon = 0.1f;

		private const float AbandonedTargetCooldownSeconds = 5.0f;

		private const float MeleeRangeThreshold = 3.0f;

		private const float DefaultMeleeVerticalReach = 1.5f;

		private const float MeleeContactReachSafetyMargin = 1.05f;

		private const float VerticalReachTolerance = 1.0f;

		private const float ChaseRetargetDistance = 1.0f;

		private readonly Dictionary<Entity, float> _chaseStuckTime = new();

		private readonly Dictionary<Entity, float> _lastChaseDist = new();

		private readonly Dictionary<Entity, (Entity Target, float Remaining)> _abandonedTargetCooldown = new();

		private const float RouteCacheAttackerMoveLimit = 8.0f;

		private const float RouteCacheTargetMoveLimit = 4.0f;

		private const float RouteReachMargin = 1.5f;

		private const float RouteCacheMaxAge = 1.5f;

		private const float RouteCacheNegativeMaxAge = 6.0f;

		private readonly Dictionary<(Entity Attacker, Entity Target), RouteReachabilityEntry> _routeReachabilityCache = new();

		private const int MaxAcquisitionCandidates = 4;

		private readonly QueryDescription _enemyQuery = QueryCache.AllPositionAndOwnerNoneDeadQuery;

		private readonly QueryDescription _targetAcquisitionQuery = QueryCache.AllPositionAndAttackAndOwnerNoneAttackTargetAndDeadQuery;

		private readonly QueryDescription _combatQuery = QueryCache.AllPositionAndAttackAndAttackTargetAndOwnerNoneDeadQuery;

		private readonly QueryDescription _healingExecutionQuery = QueryCache.AllPositionAndAttackAndHealingTargetAndOwnerNoneDeadQuery;

		private EntityCallback<Position, Attack, AttackTarget, Owner> _combatQueryDelegate;

		private EntityCallback<Position, Attack, HealingTarget, Owner> _healingExecutionQueryDelegate;

		private readonly List<Entity> _tickExpiredAbandonedCooldowns = new();

		private readonly List<(Entity Attacker, Entity Target)> _staleRouteReachabilityEntries = new();

		private readonly List<Entity> _aoeKillList = new();

		private readonly List<(Entity Target, Entity Attacker)> _aoeLastAttackerList = new();

		private int _combatTickCount = 0;

		private MovementAndPathfindingService? _currentMovementService;

		private Entity _splashAttacker;

		private Entity _splashPrimaryTarget;

		private Vector3 _splashImpactPos;

		private float _splashBaseDamage;

		private Attack _splashAtk;

		private Owner _splashAttackerOwner;

		private int _splashAttackerPlayer;

		private readonly MovementAndPathfindingService.SpatialGridEntryCallback _splashCandidateCallback;

		private Vector3 _aoePosition;

		private float _aoeRadius;

		private float _aoeDamage;

		private Entity _aoeCasterEntity;

		private bool _aoeEnemyOnly;

		private int _aoeCasterPlayer;

		private readonly MovementAndPathfindingService.SpatialGridEntryCallback _aoeDamageCandidateCallback;

		private Vector3 _healPosition;

		private float _healRadius;

		private float _healAmount;

		private Entity _healCasterEntity;

		private int _healCasterPlayer;

		private readonly MovementAndPathfindingService.SpatialGridEntryCallback _healCandidateCallback;

		private readonly Action<int> _evaluateAttackerSpatialDelegate;

		private readonly Action<int> _evaluateAttackerFallbackDelegate;

		/// <summary>Asks the presentation layer to draw an arrow from the first point to the second.</summary>
		public Action<Vector3, Vector3>? OnArrowProjectileRequested;

		/// <summary>
			///     Asks the presentation layer to launch a projectile for one attack: the two points, the weapon id, the target,
			///     the owning seat, the shooter and whether the shot can be dodged.
			/// </summary>
		public Action<Vector3, Vector3, string?, Entity, int, Entity, bool>? OnWeaponProjectileRequested;

		/// <summary>Answers how a weapon's shot reaches its target, from the weapon id.</summary>
		public Func<string, ProjectileTargetMode>? WeaponTargetModeProvider;

		/// <summary>Answers how fast a weapon's projectile flies, in metres per second, from the weapon id.</summary>
		public Func<string, float>? WeaponProjectileSpeedProvider;

		/// <summary>Answers how long a weapon's projectile lives before it gives up, in seconds, from the weapon id.</summary>
		public Func<string, float>? WeaponProjectileMaxLifetimeProvider;

		/// <summary>Answers how far a weapon's projectile may travel before it gives up, in metres, from the weapon id.</summary>
		public Func<string, float>? WeaponProjectileFailsafeRangeProvider;

		/// <summary>Answers the weapon ids a unit definition carries, so an attack knows which weapon it fires.</summary>
		public Func<string, string[]?>? UnitWeaponsProvider;

		/// <summary>Asks the presentation layer to flash a unit that just took damage.</summary>
		public Action<Entity>? OnDamageFlashRequested;

		/// <summary>Asks the presentation layer to draw a heal effect from the healer to the healed unit.</summary>
		public Action<Vector3, Vector3>? OnHealEffectRequested;

		/// <summary>Asks the presentation layer to flash a unit that was healed.</summary>
		public Action<Entity>? OnHealFlashRequested;

		/// <summary>
		///     Called with (victim, attacker, dealt damage, damage before the victim's mitigation), so a rule can weigh what
		///     was swung rather than what landed.
		/// </summary>
		public Action<Entity, Entity, float, float>? OnUnitDamagedCallback;

		/// <summary>
		///     Answers the multiplier this hit's damage carries, which is how a rule scales one seat's damage against
		///     another. A null provider, or one answering a value that is not a finite, non-negative number, leaves the damage
		///     as resolved; zero is a stated multiplier like any other and means the hit lands for nothing.
		/// </summary>
		public Func<Entity, Entity, float>? DamageEffectivenessProvider;

		/// <summary>Raised with the healer, the healed unit and the amount, so a map script can react to a heal.</summary>
		public Action<Entity, Entity, float>? OnUnitHealedCallback;

		/// <summary>Raised with the attacker and its target when a hit lands, which a map script turns into a trigger.</summary>
		public Action<Entity, Entity>? OnUnitAttackedCallback;

		/// <summary>Asks for the alert a seat sees when one of its units is attacked: the seat and the unit id.</summary>
		public Action<int, string>? OnUnderAttackAlertRequested;

		/// <summary>
			///     Asks for a unit to be killed, after the world already marked it dead, so the owner can run whatever a kill
			///     means outside the world: score, drops and cleanup.
			/// </summary>
		public Action<Entity>? OnKillUnitRequested;

		/// <summary>
			///     Creates the service and binds its query and candidate callbacks once, so the tick reuses the same delegates
			///     instead of allocating closures.
			/// </summary>
		/// <param name="context">The simulation the service acts in.</param>
		public CombatAndDamageService(SimulationContext context)
		{
			_context = context;
			_combatQueryDelegate = CombatQueryAction;
			_healingExecutionQueryDelegate = HealingExecutionQueryAction;

			_splashCandidateCallback = OnSplashCandidateFound;
			_aoeDamageCandidateCallback = OnAoeDamageCandidateFound;
			_healCandidateCallback = OnAoeHealCandidateFound;
			_evaluateAttackerSpatialDelegate = EvaluateAttackerSpatialAction;
			_evaluateAttackerFallbackDelegate = EvaluateAttackerFallbackAction;
			_attackTargetReferenceDelegate = CollectAttackTargetOfClearedUnit;
			_followReferenceDelegate = CollectFollowOfClearedUnit;
			_lastAttackerReferenceDelegate = CollectLastAttackerOfClearedUnit;
		}

		/// <summary>
		///     Decides whether this service is the one that applies the damage it computed. A client takes every unit's
		///     health from the authority's descriptions and never owns the outcome, so it answers no; the authoritative
		///     process answers yes and owns the damage it resolves.
		/// </summary>
		public Func<bool>? AuthoritativeProvider { get; set; }

		/// <summary>
		///     Decides whether an entity takes part in combat resolution. A client narrows this to the units this player
		///     owns, whose presentation it is responsible for; an authoritative context leaves it unset and resolves every
		///     entity in the world.
		/// </summary>
		public Func<Entity, bool>? SimulateEntityFilter { get; set; }

		/// <summary>Answers the weapons an inventory item grants, so an item that arms a unit is armed on screen as well.</summary>
		public Func<string, string[]?>? ItemGrantedWeaponsProvider { get; set; }

		/// <summary>
		///     Answers whether two players are enemies when the world carries no relationship matrix, which is what a
		///     lobby that has not started yet looks like. A match that has a matrix never asks.
		/// </summary>
		public Func<int, int, bool>? EnemyPredicate { get; set; }
	}
}