using System;
using System.Collections.Generic;
using Realm.Ecs;
using Godot;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Combat;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Meta;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Replication;
using Realm.Shared.Diagnostics;
using Realm.Shared.Network;

namespace Realm.Client.Services;

/// <summary>
///     Applies the component state a description carries: resolves the delta's scope to a local entity, applies or
///     removes the payload through its codec, and holds a delta for a unit this screen has not built yet until the unit
///     arrives, the grace for that identifier runs out, or the unit is reported as still on its way.
/// </summary>
public class SnapshotComponentApplier
{
	public delegate bool TryResolveEntity(int serverEntityId, out Entity localEntity);

	private const int UnplacedUnitDeltaGraceSequences = 4;

	private struct PendingUnitComponentDelta
	{
		public ComponentDelta Delta;
		public int FirstSeenSequence;
	}

	private readonly Dictionary<(int Key, int ComponentTypeId), PendingUnitComponentDelta> _pendingDeltas = new();
	private readonly List<(int Key, int ComponentTypeId)> _pendingKeys = new();
	private readonly ReplicatedStateMirror _mirror;
	private readonly ReplicatedReferenceIndex _references;
	private readonly TryResolveEntity _tryResolveEntity;
	private readonly Func<int, bool> _isWaitingForUnitSpawn;
	private readonly Func<Entity> _findWorldEntity;

	public int AppliedComponentDeltaCount { get; private set; }

	public SnapshotComponentApplier(ReplicatedStateMirror mirror, ReplicatedReferenceIndex references,
		TryResolveEntity tryResolveEntity, Func<int, bool> isWaitingForUnitSpawn, Func<Entity> findWorldEntity)
	{
		_mirror = mirror;
		_references = references;
		_tryResolveEntity = tryResolveEntity;
		_isWaitingForUnitSpawn = isWaitingForUnitSpawn;
		_findWorldEntity = findWorldEntity;
	}

	public void Clear()
	{
		_pendingDeltas.Clear();
		_pendingKeys.Clear();
	}

	public void Apply(ComponentDelta delta, int snapshotSequence)
	{
		if (GameContext.World is not { } world) return;

		var codec = ReplicatedComponents.Find(delta.ComponentTypeId);
		if (codec == null)
		{
			GD.PushWarning($"[Network] Received delta for unregistered component type {delta.ComponentTypeId}");
			return;
		}

		if (delta.Bytes == null || (delta.Bytes.Length != 0 && delta.Bytes.Length != codec.SizeInBytes))
		{
			GD.PushWarning($"[Network] Discarded {codec.ComponentName} delta with {(delta.Bytes?.Length ?? 0)} bytes, expected {codec.SizeInBytes}");
			return;
		}

		Entity targetEntity = Entity.Null;
		if ((ReplicatedScope)delta.Scope == ReplicatedScope.Player)
		{
			Entity worldEntity = _findWorldEntity();
			if (worldEntity == Entity.Null || !world.Has<NetworkMappingState>(worldEntity)) return;
			var mapping = world.Get<NetworkMappingState>(worldEntity);
			if (mapping.PlayerEntities == null || delta.Key < 0 || delta.Key >= mapping.PlayerEntities.Length) return;
			targetEntity = mapping.PlayerEntities[delta.Key];
		}
		else if ((ReplicatedScope)delta.Scope == ReplicatedScope.Unit)
		{
			if (!_tryResolveEntity(delta.Key, out targetEntity))
			{
				if (codec.ComponentTypeId != ComponentType<GroundLoot>.Id || delta.Bytes.Length == 0)
				{
					if (!_pendingDeltas.ContainsKey((delta.Key, delta.ComponentTypeId)))
					{
						_pendingDeltas[(delta.Key, delta.ComponentTypeId)] = new PendingUnitComponentDelta
						{
							Delta = delta,
							FirstSeenSequence = snapshotSequence
						};
					}

					return;
				}
				Entity worldEntity = _findWorldEntity();
				if (worldEntity == Entity.Null || !world.Has<NetworkMappingState>(worldEntity)) return;
				targetEntity = ReplicatedLootLifecycle.Create(delta.Key, world.Get<NetworkMappingState>(worldEntity), world);
			}
		}
		else if ((ReplicatedScope)delta.Scope == ReplicatedScope.World)
		{
			targetEntity = GameContext.Simulation.WorldEntity;
		}

		if (targetEntity == Entity.Null || !world.IsAlive(targetEntity)) return;

		// Whether a description changes which abilities this unit lists, rather than merely saying them again. The
		// exceptions a map declares against a unit are addressed by slot in its own ability list, so they only mean
		// anything against the list that declared them - but it is the list changing that invalidates them, not the
		// component being stated. A description restates a unit's components when the peer stopped hearing about it and
		// when its first description could not be placed yet, and treating those as a new list left the unit holding no
		// exceptions at all while the match believed every one of them had been told, which is how an ability the map
		// withheld came back on the screen.
		bool describesUnitAbilityList = (ReplicatedScope)delta.Scope == ReplicatedScope.Unit && delta.ComponentTypeId == ComponentType<AbilityState>.Id;
		int abilityListHandleBefore = describesUnitAbilityList && world.Has<AbilityState>(targetEntity) ? world.Get<AbilityState>(targetEntity).Handle : 0;

		if (delta.Bytes.Length == 0)
		{
			codec.Remove(GameContext.World, targetEntity);

			if (codec.ComponentTypeId == ComponentType<GroundLoot>.Id)
			{
				Entity worldEntity = _findWorldEntity();
				if (worldEntity != Entity.Null && world.Has<NetworkMappingState>(worldEntity))
				{
					ReplicatedLootLifecycle.Destroy(delta.Key, targetEntity, world.Get<NetworkMappingState>(worldEntity), world);
				}
			}
		}
		else
		{
			codec.Apply(GameContext.World, targetEntity, delta.Bytes);

			if (codec.ComponentTypeId == ComponentType<PlayerRelationshipMatrix>.Id)
			{
				GameContext.SimulationService?.MarkRelationshipsAuthoritative();
			}

			if (codec.ComponentTypeId == ComponentType<MoveTo>.Id && world.Has<PreviewMoveTo>(targetEntity))
			{
				world.Remove<PreviewMoveTo>(targetEntity);
			}

			if (codec.ComponentTypeId == ComponentType<GroundLoot>.Id) GameContext.Host?.SyncReplicatedLootNode(delta.Key, targetEntity);
		}

		// Whether this unit still holds a move order is stated by the delta that changed it rather than by asking the world
		// once the whole description is applied. A description's unit records are applied before its component state, so
		// asking there answered what the description before it had said: the lead an order draws was acquired a sequence
		// late and released one sequence past the moment the completion was drawn.
		if (codec.ComponentTypeId == ComponentType<MoveTo>.Id && (ReplicatedScope)delta.Scope == ReplicatedScope.Unit)
		{
			NoteLocalOrderState(targetEntity, delta.Bytes.Length != 0, snapshotSequence);
		}

		_references.Record(delta, targetEntity, codec);

		_mirror.RecordComponent(delta);
		AppliedComponentDeltaCount++;
		if (describesUnitAbilityList)
		{
			int abilityListHandleAfter = world.Has<AbilityState>(targetEntity) ? world.Get<AbilityState>(targetEntity).Handle : 0;
			if (abilityListHandleAfter != abilityListHandleBefore)
			{
				// The mirror holds the exceptions by slot, so the new list does invalidate it. The registry holds the same
				// exceptions by ability identifier, which no renumbering touches: only the abilities this unit stopped
				// listing mean nothing against the new one, and those are all that go. Clearing the unit's exceptions here
				// instead left the grid drawing every ability the map withheld whenever a description re-registered the
				// same list under a new identifier, and only the next description of everything brought them back.
				_mirror.RemoveAbilitiesForEntity(delta.Key);

				if (world.Has<AbilityState>(targetEntity))
				{
					var listedAbilityIds = new List<string>(world.Get<AbilityState>(targetEntity).Count);
					world.Get<AbilityState>(targetEntity).CopyTo(listedAbilityIds);
					GameContext.RegistryService?.PruneAbilityStatesForUnit(new UnitId(targetEntity.Id), listedAbilityIds);
				}
			}
		}
	}

	public void FlushPending(int sequence)
	{
		if (_pendingDeltas.Count == 0) return;

		_pendingKeys.Clear();
		foreach ((int Key, int ComponentTypeId) key in _pendingDeltas.Keys) _pendingKeys.Add(key);

		bool anUnplaceableChangeWasDropped = false;
		for (int index = 0; index < _pendingKeys.Count; index++)
		{
			(int Key, int ComponentTypeId) key = _pendingKeys[index];
			if (!_pendingDeltas.TryGetValue(key, out PendingUnitComponentDelta pending)) continue;

			if (_tryResolveEntity(key.Key, out _))
			{
				_pendingDeltas.Remove(key);
				Apply(pending.Delta, sequence);
				continue;
			}

			// A unit this screen is still waiting to build is not one it has given up on: its description is held and will be
			// built, so the grace below is for an identifier that resolved to nothing rather than for a spawn backlog. Those
			// two were indistinguishable, and a full backlog spent the grace on every unit behind it and answered a slow
			// first description with requests for the whole world.
			if (_isWaitingForUnitSpawn(key.Key)) continue;

			if (sequence - pending.FirstSeenSequence < UnplacedUnitDeltaGraceSequences) continue;

			_pendingDeltas.Remove(key);
			anUnplaceableChangeWasDropped = true;
		}

		if (anUnplaceableChangeWasDropped)
		{
			LagProbe.Count(LagEvent.ClientBaselinesBecauseUnplaceableChange);
			GameContext.SnapshotApply.RequestBaseline();
		}
	}

	private static void NoteLocalOrderState(Entity localEntity, bool holdsMoveOrder, int sequence)
	{
		if (GameContext.World is not { } world) return;

		int localPlayerIndex = GameContext.Host?.LocalPlayerIndex ?? -1;
		if (localPlayerIndex < 0) return;
		if (!world.Has<UnitOwnerPlayer>(localEntity)) return;
		if (world.Get<UnitOwnerPlayer>(localEntity).PlayerIndex != localPlayerIndex) return;

		GameContext.SnapshotTimeline.NoteConfirmedOrder(localEntity.Id, holdsMoveOrder, sequence);
	}
}
