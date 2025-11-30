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
