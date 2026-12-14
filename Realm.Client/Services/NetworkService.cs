using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using Realm.Ecs;
using Godot;
using MemoryPack;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Client.Testing;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Combat;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Meta;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Components.Terrain;
using Realm.Ecs.Services;
using Realm.Client.UI;
using Realm.Ecs.Replication;
using Realm.Shared.Diagnostics;
using Realm.Shared.Network;

namespace Realm.Client.Services;

public class NetworkService
{
	// Every mapping query below needs a world; asking for one before it exists is a caller bug,
	// not a state this class can serve.
	private static EcsWorld World => GameContext.World
		?? throw new InvalidOperationException("NetworkService used before a world existed.");

	private readonly UnitVisibilityIndex _visibilityIndex = new();
	private readonly ReplicatedStateMirror _mirror = new();
	private readonly SnapshotComponentApplier _componentApplier;
	private readonly ReplicatedUnitLifecycle _unitSpawner;
	private readonly ReplicatedLootApplier _lootApplier;
	private readonly ReplicatedDriftAudit _driftAudit;
	private readonly BaselineReconciler _baselineReconciler;
	private int _appliedColdPayloadCount;
	private int _appliedAbilityStateCount;
	private int _appliedStaticTextCount;
	private int _appliedCatalogCount;
	private bool _fingerprintMatchLogged;

	private readonly PendingUnitSpawnQueue _pendingUnitSpawns = new();
	private readonly List<(int ServerEntityId, string Definition)> _pendingUnitReskins = new();
	private List<Entity> _pendingUnitKills = new();
	private List<Entity> _pendingUnitDespawns = new();



	public NetworkService()
	{
		_componentApplier = new SnapshotComponentApplier(_mirror, _references, TryGetLocalEntity, IsWaitingForUnitSpawn, FindWorldEntity);
		_driftAudit = new ReplicatedDriftAudit(_mirror, FindWorldEntity);
		_baselineReconciler = new BaselineReconciler(_references, RetireClientEntityForUntrackedServerId);
		_lootApplier = new ReplicatedLootApplier((mapping, serverEntityId) => RetireUnitReplicaForReusedServerId(mapping, serverEntityId));
		_unitSpawner = new ReplicatedUnitLifecycle(
			FindWorldEntity,
			() => LastAppliedSnapshotSequenceForDiagnostics,
			_pendingUnitSpawns,
			localEntity => _pendingUnitKills.Add(localEntity),
			RetireClientEntityForUntrackedServerId,
			(serverEntityId, definition) => _pendingUnitReskins.Add((serverEntityId, definition)));
	}

	public bool IsPaused { get; set; } = false;
	public int LastAppliedSnapshotSequenceForDiagnostics { get; private set; } = -1;
	public int LastAppliedBaselineSequenceForDiagnostics { get; private set; } = -1;

	public int PausedByPlayerIndex { get; set; } = -1;

	public int PauseResumeCountdownSeconds { get; set; }

	public int RemainingPauses { get; set; } = 3;

	public int PauseCooldownSecondsRemaining { get; set; }

	public void RemoveClientToServerMapping(int localEntityId)
	{
		_references.ForgetAllHeldBy(localEntityId);

		Entity worldEntity = GameContext.Simulation.WorldEntity;
		if (worldEntity == Entity.Null || !World.Has<NetworkMappingState>(worldEntity)) return;

		var mapping = World.Get<NetworkMappingState>(worldEntity);
		if (mapping.ClientToServerEntityMap.TryGetValue(localEntityId, out int serverEntityId))
		{
			mapping.ServerToClientEntityMap.Remove(serverEntityId);
			ReplicatedEntityReferences.Unregister(serverEntityId);
		}

		mapping.ClientToServerEntityMap.Remove(localEntityId);
	}


	public void Clear()
	{
		IsPaused = false;
		PausedByPlayerIndex = -1;
		PauseResumeCountdownSeconds = 0;
		RemainingPauses = 3;
		PauseCooldownSecondsRemaining = 0;
		_pendingUnitSpawns.Clear();
		_pendingUnitReskins.Clear();
		_pendingUnitKills.Clear();
		_pendingUnitDespawns.Clear();
		_componentApplier.Clear();
		GameContext.SnapshotTimeline.Clear();
		_references.Clear();
		_baselineReconciler.Reset();
		ReplicatedEntityReferences.Clear();
	}

	public bool TryGetServerEntityId(int localEntityId, out int serverEntityId)
	{
		serverEntityId = -1;
		Entity worldEntity = FindWorldEntity();
		if (worldEntity == Entity.Null || !World.Has<NetworkMappingState>(worldEntity)) return false;
		var mapping = World.Get<NetworkMappingState>(worldEntity);
		return mapping.ClientToServerEntityMap.TryGetValue(localEntityId, out serverEntityId);
	}

	public int GetServerEntityId(int localEntityId)
	{
		Entity worldEntity = FindWorldEntity();
		if (worldEntity != Entity.Null && World.Has<NetworkMappingState>(worldEntity))
		{
			var mapping = World.Get<NetworkMappingState>(worldEntity);
			if (mapping.ClientToServerEntityMap.TryGetValue(localEntityId, out int serverId))
			{
				return serverId;
			}
		}

		return -1;
	}

	public Entity FindServerEntity(int entityId, List<Unit3D> allUnits)
	{
		foreach (var unit in allUnits)
		{
			if (unit.Entity.Id == entityId)
			{
				return unit.Entity;
			}
		}

		return Entity.Null;
	}

	

	public int GetOwnerPlayerIndex(Entity unitEntity)
	{
		if (GameContext.World is not { } ownerWorld) return -1;
		if (unitEntity == Entity.Null || !ownerWorld.IsAlive(unitEntity)) return -1;
		if (!ownerWorld.Has<UnitOwnerPlayer>(unitEntity)) return -1;
		return ownerWorld.Get<UnitOwnerPlayer>(unitEntity).PlayerIndex;
	}

	public int GetOwnerPeerId(Entity unitEntity)
	{
		Entity worldEntity = FindWorldEntity();
		if (worldEntity == Entity.Null || !World.Has<NetworkMappingState>(worldEntity)) return -1;
		var mapping = World.Get<NetworkMappingState>(worldEntity);

		if (World.Has<UnitOwnerPlayer>(unitEntity))
		{
			int playerIndex = World.Get<UnitOwnerPlayer>(unitEntity).PlayerIndex;
			var lobby = GameContext.Lobby;
			if (lobby != null)
			{
				var players = lobby.PlayerList;
				for (int i = 0; i < players.Count; i++)
				{
					if (players[i].Slot == playerIndex)
					{
						return players[i].PeerId;
					}
				}
			}
		}

		if (!World.Has<Owner>(unitEntity)) return -1;
		var owner = World.Get<Owner>(unitEntity).PlayerEntity;
		foreach (var kvp in mapping.PeerIdToPlayerEntityMap)
		{
			if (kvp.Value == owner.Value)
			{
				return kvp.Key;
			}
		}

		return -1;
	}

	

	public bool IsUnitVisibleToPlayer(Entity playerEntity, Entity unitEntity)
	{
		if (IsShroudRevealed())
		{
			return true;
		}

		EcsWorld? world = GameContext.World;
		if (world == null || !world.IsAlive(unitEntity)) return false;

		if (world.Has<Owner>(unitEntity) && world.Get<Owner>(unitEntity).PlayerEntity.Value == playerEntity)
		{
			return true;
		}

		if (!world.Has<Position>(unitEntity)) return false;
		System.Numerics.Vector3 unitPosition = world.Get<Position>(unitEntity).Value;
		return _visibilityIndex.IsVisibleToPlayer(playerEntity.Id, unitPosition);
	}

	public bool IsShroudRevealed()
	{
		if (GameContext.World is not { } shroudWorld) return false;
		Entity worldEntity = FindWorldEntity();
		if (worldEntity == Entity.Null || !shroudWorld.IsAlive(worldEntity)) return false;
		if (!shroudWorld.Has<ShroudState>(worldEntity)) return false;
		return shroudWorld.Get<ShroudState>(worldEntity).VisibilityMode == ShroudVisibilityMode.None;
	}

	public bool IsServerEntityVisibleToEveryRemoteClient(int serverEntityId)
	{
		GameHost? gameHost = GameContext.Host;
		if (gameHost == null) return true;

		LobbyManager? lobby = GameContext.Lobby;
		if (lobby == null) return true;

		Entity worldEntity = FindWorldEntity();
		if (worldEntity == Entity.Null || !World.Has<NetworkMappingState>(worldEntity)) return true;

		var mapping = World.Get<NetworkMappingState>(worldEntity);
		Entity unitEntity = new(serverEntityId);
		int localPeerId = gameHost.Multiplayer.GetUniqueId();
		int remoteClientCount = 0;

		foreach (PlayerInfo player in lobby.PlayerList)
		{
			if (player.PeerId <= 0 || player.PeerId == localPeerId) continue;
			if (player.IsDisconnected) continue;
			if (!mapping.PeerIdToPlayerEntityMap.TryGetValue(player.PeerId, out Entity playerEntity)) continue;

			remoteClientCount++;
			if (!IsUnitVisibleToPlayer(playerEntity, unitEntity)) return false;
		}

		return remoteClientCount > 0;
	}

	public void UpdateClientTickDomain()
	{
		VerifyReplicatedEcsDriftDomain();
	}

	public void VerifyReplicatedEcsDriftDomain() => _driftAudit.Check();

	public (int CommandId, byte[] Payload) BuildClientCommand(string commandType, List<int> unitIds, System.Numerics.Vector3 targetPos, int targetEntityId, string argString)
	{
		Entity worldEntity = FindWorldEntity();
		if (worldEntity == Entity.Null || !World.Has<NetworkState>(worldEntity)) return (0, Array.Empty<byte>());

		// A command id is this peer's own counter, and the authority answers a repeat of one it already answered as a
		// duplicate. Minting a fallback id here re-sent an order that had already gone out, so nothing is authored
		// rather than something that might be a repeat.
		int commandId = World.Get<NetworkState>(worldEntity).NextCommandId;
		if (commandId <= 0) return (0, Array.Empty<byte>());

		ref var ns = ref World.Get<NetworkState>(worldEntity);
		ns.NextCommandId++;

		var cmd = new NetworkCommand
		{
			CommandId = commandId,
			CommandType = commandType,
			UnitEntityIds = unitIds,
			TargetPosition = new NetworkVector3(targetPos.X, targetPos.Y, targetPos.Z),
			TargetEntityId = targetEntityId,
			ArgString = argString
		};
		return (cmd.CommandId, MemoryPackSerializer.Serialize(cmd));
	}

	public void ApplySnapshotToWorld(WorldSnapshot snapshot)
	{
		long applyStarted = LagProbe.IsEnabled ? LagProbe.Timestamp() : 0L;
		if (LagProbe.IsEnabled)
		{
			if (snapshot.IsBaseline) LagProbe.Count(LagEvent.ClientBaselinesApplied);
			else LagProbe.Count(LagEvent.ClientDeltasApplied);
		}

		Entity worldEntity = FindWorldEntity();
		if (worldEntity == Entity.Null || !World.Has<NetworkMappingState>(worldEntity)) return;
		var mapping = World.Get<NetworkMappingState>(worldEntity);

		MultiplayerSyncDiagnostics.RecordClientSnapshotUnitPresence(snapshot.Sequence, snapshot.Units);

		ApplyReplicatedColdPayloads(snapshot);

		if (snapshot.IsBaseline)
		{
			_componentApplier.Clear();

			_baselineReconciler.SnapshotMismatches(snapshot, mapping);
			_baselineReconciler.ReconcileComponents(snapshot, mapping);
		}

		_lootApplier.Apply(snapshot, mapping);

		LastAppliedSnapshotSequenceForDiagnostics = snapshot.Sequence;
		GameContext.SnapshotTimeline.AdvanceTo(snapshot.Sequence);

		RetireUndescribedUnits(snapshot, mapping);

		foreach (var snap in snapshot.Units)
		{
			_unitSpawner.ApplyDescription(snap, snapshot.Sequence, mapping);
		}

		ApplyReplicatedComponentState(snapshot);
		_componentApplier.FlushPending(snapshot.Sequence);

		if (snapshot.IsBaseline) LastAppliedBaselineSequenceForDiagnostics = snapshot.Sequence;
		if (snapshot.IsBaseline || World.Get<NetworkState>(worldEntity).HasReceivedInitialBaseline)
		{
			MultiplayerSyncDiagnostics.RecordClientSnapshot(snapshot.IsBaseline);
		}
		GameContext.SnapshotApply.Acknowledge(snapshot.Sequence);

		if (applyStarted != 0L) LagProbe.Add(LagStage.ClientApplyMilliseconds, LagProbe.ElapsedMilliseconds(applyStarted));
	}

	private void RetireUndescribedUnits(WorldSnapshot snapshot, NetworkMappingState mapping)
	{
		if (snapshot.RetiredEntityIds == null || snapshot.RetiredEntityIds.Count == 0) return;

		for (int index = 0; index < snapshot.RetiredEntityIds.Count; index++)
		{
			int serverEntityId = snapshot.RetiredEntityIds[index];

			_pendingUnitSpawns.Remove(serverEntityId);

			if (!mapping.ServerToClientEntityMap.TryGetValue(serverEntityId, out Entity localEntity)) continue;

			RetireClientEntityForUntrackedServerId(mapping, localEntity, serverEntityId);
		}
	}






	public void RetireUnitReplicaForReusedServerId(NetworkMappingState mapping, int serverEntityId)
	{
		if (!mapping.ServerToClientEntityMap.TryGetValue(serverEntityId, out Entity localEntity)) return;
		if (!World.IsAlive(localEntity)) return;
		if (World.Has<GroundLoot>(localEntity)) return;

		// The identifier now names a different unit, so what this screen was told about the one that freed it is not
		// something the next one may be given. What a unit that merely left sight keeps is untouched here: it is still
		// the same unit, and it is owed everything it held when it comes back.
		_mirror.RemoveAbilitiesForEntity(serverEntityId);
		_unresolvedAbilityStateServerIds.Remove(serverEntityId);
		RetireClientEntityForUntrackedServerId(mapping, localEntity, serverEntityId);
	}

	private void RetireClientEntityForUntrackedServerId(NetworkMappingState mapping, Entity localEntity, int serverEntityId)
	{
		// A local identifier outlives the unit that held it, and the authority hands a freed one to whatever it spawns next,
		// so the identifier being retired here may already stand for another unit: a description that names the newcomer can
		// be applied before the one that names the unit it replaced as retired, and the two are only ever told apart by the
		// mapping. Retiring the newcomer on the strength of an identifier the authority recycled dropped its description, its
		// exceptions and its presentation, and the match had already recorded those as delivered, so nothing stated them
		// again and the unit rendered what it was first drawn with for the rest of the match.
		bool theLocalEntityStillStandsForTheRetiredUnit =
			!mapping.ClientToServerEntityMap.TryGetValue(localEntity.Id, out int locallyMappedServerId)
			|| locallyMappedServerId == serverEntityId;

		if (theLocalEntityStillStandsForTheRetiredUnit)
		{
			if (World.IsAlive(localEntity) && !World.Has<Dead>(localEntity))
			{
				_pendingUnitDespawns.Add(localEntity);
			}

			ForgetReferencesHeldBy(localEntity.Id);

			// The exceptions a map declared against a unit are held beside the replica, keyed by the local entity that carried
			// them, and a match recycles a local entity the moment one is freed: left here they would be read as the next
			// unit's own, withholding abilities it offers and offering the ones the map withheld from this one. A unit that only
			// left sight is owed them again, and they are still in the mirror: the description that builds it back replays them.
			GameContext.RegistryService?.ClearAbilityStateForUnit(new UnitId(localEntity.Id));

			GameContext.SnapshotTimeline.Reset(localEntity.Id);
			mapping.ClientToServerEntityMap.Remove(localEntity.Id);
		}

		mapping.ServerToClientEntityMap.Remove(serverEntityId);
		ReplicatedEntityReferences.Unregister(serverEntityId);
	}





	public Entity SpawnUnitFromSnapshot(UnitSnapshot snap, Func<string, bool, string> getFallbackModelPath, out string modelPath, out int playerIndex) =>
		_unitSpawner.Spawn(snap, getFallbackModelPath, out modelPath, out playerIndex);

	public bool HasPendingUnitSpawns => _pendingUnitSpawns.Count > 0;

	/// <summary>
	///     Takes one unit this screen is still waiting to build, oldest insertion first.
	/// </summary>
	public bool TryTakePendingUnitSpawn(out UnitSnapshot snapshot) => _pendingUnitSpawns.TryTakeAny(out snapshot);

	public bool IsWaitingForUnitSpawn(int serverEntityId) => _pendingUnitSpawns.Contains(serverEntityId);

	/// <summary>
	///     Takes one unit whose template a description replaced, so its view can be dressed as what it now is. The replica
	///     itself is retemplated as the description is applied, so this only carries the change to the node that draws it.
	/// </summary>
	/// <param name="serverEntityId">The unit whose template changed.</param>
	/// <param name="definition">The template it now stands as.</param>
	/// <returns>True when a changed unit was waiting.</returns>
	public bool TryTakePendingUnitReskin(out int serverEntityId, out string definition)
	{
		serverEntityId = -1;
		definition = string.Empty;
		if (_pendingUnitReskins.Count == 0) return false;

		(serverEntityId, definition) = _pendingUnitReskins[0];
		_pendingUnitReskins.RemoveAt(0);
		return true;
	}


	public IReadOnlyList<Entity> FlushPendingUnitKills() => SwapPending(ref _pendingUnitKills, ref _pendingUnitKillsTaken);

	public IReadOnlyList<Entity> FlushPendingUnitDespawns() => SwapPending(ref _pendingUnitDespawns, ref _pendingUnitDespawnsTaken);

	private List<Entity> _pendingUnitKillsTaken = new();
	private List<Entity> _pendingUnitDespawnsTaken = new();

	/// <summary>
	///     Hands back everything waiting in <paramref name="pending" /> and empties it by exchanging the two buffers rather
	///     than copying: a description that buries an army is read on every render frame, and a copy of it per frame is an
	///     allocation the size of the army. The buffer handed back belongs to this service and is refilled by the swap on the
	///     next call, so the caller reads what it was handed before calling again.
	/// </summary>
	private static IReadOnlyList<Entity> SwapPending(ref List<Entity> pending, ref List<Entity> taken)
	{
		if (pending.Count == 0) return Array.Empty<Entity>();

		taken.Clear();
		(pending, taken) = (taken, pending);
		return taken;
	}




	private void ApplyReplicatedColdPayloads(WorldSnapshot snapshot)
	{
		if (snapshot.ColdPayloads == null) return;

		for (int i = 0; i < snapshot.ColdPayloads.Count; i++)
		{
			ApplyColdPayloadDelta(snapshot.ColdPayloads[i]);
		}
	}



	/// <summary>
	///     Applies the component state a description carries. A component delta for a unit this screen has not built yet is
	///     queued by <see cref="SnapshotComponentApplier.Apply" /> and retried by <see cref="SnapshotComponentApplier.FlushPending" />, which
	///     is why this reports nothing: a component still owed is content, not a description that never arrived.
	/// </summary>
	private void ApplyReplicatedComponentState(WorldSnapshot snapshot)
	{
		if (snapshot.ComponentDeltas != null)
		{
			for (int i = 0; i < snapshot.ComponentDeltas.Count; i++)
			{
				_componentApplier.Apply(snapshot.ComponentDeltas[i], snapshot.Sequence);
			}
		}

		// The text table a description carries comes before the states that name abilities by it. An exception the map
		// declared against a slot is resolved to the ability the unit lists there, and that list is a list of text
		// identifiers: applied before the texts of the very description that first names them, every one of them resolved
		// to nothing, and the match had already recorded them as told.
		if (snapshot.Catalog != null)
		{
			var registry = GameContext.RegistryService;
			if (registry != null)
			{
				for (int i = 0; i < snapshot.Catalog.Count; i++)
				{
					var entry = snapshot.Catalog[i];
					registry.ApplyCatalogEntry(entry.Channel, entry.Key, entry.Value, entry.Number);
					_appliedCatalogCount++;
				}
			}
		}

		if (snapshot.AbilityStates != null)
		{
			for (int i = 0; i < snapshot.AbilityStates.Count; i++)
			{
				ApplyAbilityStateDelta(snapshot.AbilityStates[i]);
			}
			GameContext.RegistryService?.ClearAbilityStateDirty();
		}

		RetryUnresolvedAbilityStates();

		if (snapshot.StaticTexts != null)
		{
			for (int i = 0; i < snapshot.StaticTexts.Count; i++)
			{
				ApplyStaticTextDelta(snapshot.StaticTexts[i]);
			}
		}

		if (snapshot.IsBaseline && snapshot.StateFingerprint != 0u)
		{
			VerifyReplicatedStateFingerprint(snapshot.Sequence, snapshot.StateFingerprint);
		}
	}


	private void ApplyColdPayloadDelta(ColdPayloadDelta delta)
	{
		_mirror.RecordColdPayload(delta);
		if (delta.Destroyed != 0) return;

		switch ((ColdPayloadKind)delta.Kind)
		{
			case ColdPayloadKind.ContentIdPayload:
			{
				int registeredContentId = ContentIdStore.GetOrAddBytes(delta.ContentKind, delta.Bytes);
				if (registeredContentId != delta.ContentId)
				{
					GD.PushWarning($"[Network] Cold payload content id {delta.ContentId} registered as {registeredContentId}; the payload bytes disagree with the sender's handle.");
				}

				break;
			}
			case ColdPayloadKind.LeaderboardBoards:
			{
				ColdPayloadCodecs.ApplyLeaderboards(World, FindWorldEntity(), delta.Bytes);
				GameContext.Host?.RefreshReplicatedOverlayUi();
				break;
			}
			case ColdPayloadKind.SummaryTable:
			{
				ColdPayloadCodecs.ApplySummaryTable(World, FindWorldEntity(), delta.Bytes);
				GameContext.Host?.RefreshReplicatedOverlayUi();
				break;
			}
		}

		_appliedColdPayloadCount++;
	}









	private void ApplyAbilityStateDelta(AbilityStateDelta delta)
	{
		_mirror.RecordAbility(delta);
		_appliedAbilityStateCount++;

		// A slot the list cannot resolve yet is not a delivery this screen can make use of, and the match will not state it
		// again: it recorded the exception as told. The unit an exception could not be placed on is remembered here and the
		// entries the mirror holds for it are retried until they resolve, rather than dropped on the floor.
		if (!ApplyAbilityStateToUnit(delta.ServerEntityId, delta.AbilityIndex, delta.Flags, delta.AbilityId)) _unresolvedAbilityStateServerIds.Add(delta.ServerEntityId);
	}

	private bool ApplyAbilityStateToUnit(int serverEntityId, short abilityIndex, byte flags, string? namedAbilityId = null)
	{
		if (!TryGetLocalEntity(serverEntityId, out var localEntity)) return false;

		// A delta names a slot in the unit's ability list, so a list that was replaced renumbers every slot. A change about
		// an ability the unit does not list is named instead, which is how a build option the map withheld reaches a
		// screen even though the unit can never cast it.
		string? abilityId = string.IsNullOrEmpty(namedAbilityId) ? ResolveAbilityIdAt(localEntity, abilityIndex) : namedAbilityId;
		if (abilityId == null) return false;

		var unit = new UnitId(localEntity.Id);
		GameContext.RegistryService?.SetAbilityState(unit, abilityId, (flags & 1) != 0, (flags & 2) != 0);

		// The ability this statement is about is now known, so the mirror holds it once, under its name. A slot record
		// left beside it is a second state for the same ability, and the replay that follows a unit being built applies
		// both: the ability was drawn with whichever was written last instead of what was sent last.
		_mirror.RecordResolvedAbilityState(serverEntityId, abilityIndex, abilityId, flags);
		return true;
	}

	private readonly HashSet<int> _unresolvedAbilityStateServerIds = new();
	private readonly HashSet<int> _stillUnresolvedAbilityStateServerIds = new();

	/// <summary>
	///     Re-attempts the exceptions this screen was told about but could not place, and forgets the units that resolved.
	///     An exception arrives with the description that first names its ability, and the ability's text is resolved from
	///     the text table that description carries: one applied before that table is applied resolves to nothing, and the
	///     match has already recorded it as told, so nothing repeats it.
	/// </summary>
	private void RetryUnresolvedAbilityStates()
	{
		if (_unresolvedAbilityStateServerIds.Count == 0) return;

		_stillUnresolvedAbilityStateServerIds.Clear();
		foreach (var kvp in _mirror.Abilities)
		{
			if (!_unresolvedAbilityStateServerIds.Contains(kvp.Key.ServerEntityId)) continue;
			if (!ApplyAbilityStateToUnit(kvp.Key.ServerEntityId, kvp.Key.AbilityIndex, kvp.Value)) _stillUnresolvedAbilityStateServerIds.Add(kvp.Key.ServerEntityId);
		}

		foreach (var kvp in _mirror.AbilitiesById)
		{
			if (!_unresolvedAbilityStateServerIds.Contains(kvp.Key.ServerEntityId)) continue;
			ApplyAbilityStateToUnit(kvp.Key.ServerEntityId, -1, kvp.Value, kvp.Key.AbilityId);
		}

		_unresolvedAbilityStateServerIds.Clear();
		foreach (int serverEntityId in _stillUnresolvedAbilityStateServerIds) _unresolvedAbilityStateServerIds.Add(serverEntityId);

		GameContext.RegistryService?.ClearAbilityStateDirty();
	}

	private static string? ResolveAbilityIdAt(Entity localEntity, short abilityIndex)
	{
		if (!World.Has<AbilityState>(localEntity)) return null;

		string? abilityId = World.Get<AbilityState>(localEntity).Get(abilityIndex);
		return string.IsNullOrEmpty(abilityId) ? null : abilityId;
	}

	public void DescribeAbilityMirrorFor(int serverEntityId, out int slotStates, out int namedStates)
	{
		slotStates = 0;
		namedStates = 0;
		foreach (var key in _mirror.Abilities.Keys)
		{
			if (key.ServerEntityId == serverEntityId) slotStates++;
		}

		foreach (var key in _mirror.AbilitiesById.Keys)
		{
			if (key.ServerEntityId == serverEntityId) namedStates++;
		}
	}

	public void ReapplyAbilityStatesToUnits()
	{
		if (_mirror.Abilities.Count == 0 && _mirror.AbilitiesById.Count == 0) return;

		// A replayed exception the unit cannot place yet is held for another attempt exactly as a delivered one is. The
		// mirror is the only copy this screen has of it, and a unit whose list lands a description after its own spawn
		// answered nothing here: without recording the unit, nothing tried again and the grid offered every ability the
		// map withheld until the next description of everything.
		foreach (var kvp in _mirror.Abilities)
		{
			if (!ApplyAbilityStateToUnit(kvp.Key.ServerEntityId, kvp.Key.AbilityIndex, kvp.Value)) _unresolvedAbilityStateServerIds.Add(kvp.Key.ServerEntityId);
		}

		foreach (var kvp in _mirror.AbilitiesById)
		{
			if (!ApplyAbilityStateToUnit(kvp.Key.ServerEntityId, -1, kvp.Value, kvp.Key.AbilityId)) _unresolvedAbilityStateServerIds.Add(kvp.Key.ServerEntityId);
		}

		GameContext.RegistryService?.ClearAbilityStateDirty();
	}

	private void ApplyStaticTextDelta(StaticTextDelta delta)
	{
		_mirror.RecordText(delta);
		_appliedStaticTextCount++;
		GameContext.Host?.ApplyStaticTextDelta(delta);
	}

	private void VerifyReplicatedStateFingerprint(int sequence, uint hostFingerprint)
	{
		uint localFingerprint = _mirror.ComputeFingerprint(ReadPlayerComponentRecordsFromEcs());
		localFingerprint = ReplicatedStateFingerprint.CombineWeatherState(localFingerprint, World, FindWorldEntity());
		if (localFingerprint == hostFingerprint)
		{
			if (!_fingerprintMatchLogged)
			{
				_fingerprintMatchLogged = true;
				GameLog.LogToConsole($"[Replication] client fingerprint match at sequence {sequence} (deltas={_componentApplier.AppliedComponentDeltaCount}, abilities={_appliedAbilityStateCount}, texts={_appliedStaticTextCount}, catalog={_appliedCatalogCount})");
			}
			return;
		}

		GD.PushError($"[Network] Replicated state fingerprint mismatch at sequence {sequence}: host={hostFingerprint:x8} client={localFingerprint:x8}");
		MultiplayerSyncDiagnostics.RecordFingerprintMismatch(sequence, hostFingerprint, localFingerprint);
	}


	private List<(int Key, int ComponentTypeId, byte[] Bytes)> ReadPlayerComponentRecordsFromEcs()
	{
		var records = new List<(int Key, int ComponentTypeId, byte[] Bytes)>();
		Entity worldEntity = FindWorldEntity();
		if (worldEntity == Entity.Null || !World.Has<NetworkMappingState>(worldEntity)) return records;

		var mapping = World.Get<NetworkMappingState>(worldEntity);
		var codecs = ReplicatedComponents.All;
		for (int codecIndex = 0; codecIndex < codecs.Count; codecIndex++)
		{
			var codec = codecs[codecIndex];
			if (codec.Scope != ReplicatedScope.Player) continue;

			for (int slot = 0; slot < Realm.Ecs.EcsWorld.MAX_PLAYERS; slot++)
			{
				if (mapping.PlayerEntities == null || slot >= mapping.PlayerEntities.Length) continue;
				Entity playerEntity = mapping.PlayerEntities[slot];
				if (playerEntity == Entity.Null || !World.IsAlive(playerEntity)) continue;

				var bytes = new byte[codec.SizeInBytes];
				if (!codec.TryWrite(World, playerEntity, bytes)) continue;
				records.Add((slot, codec.ComponentTypeId, bytes));
			}
		}

		return records;
	}

	public bool TryGetLocalEntity(int serverEntityId, out Entity localEntity)
	{
		localEntity = Entity.Null;
		Entity worldEntity = FindWorldEntity();
		if (worldEntity == Entity.Null || !World.Has<NetworkMappingState>(worldEntity)) return false;
		var mapping = World.Get<NetworkMappingState>(worldEntity);
		return mapping.ServerToClientEntityMap.TryGetValue(serverEntityId, out localEntity);
	}

	public void SetBackupResources(float gold, float wood, float stone)
	{
		var worldQuery = QueryCache.AllReplayStateQuery;
		World.Query(in worldQuery, (Entity entity) =>
		{
			ref var state = ref World.Get<ReplayState>(entity);
			state.GoldBackup = gold;
			state.WoodBackup = wood;
			state.StoneBackup = stone;
		});
	}


	
	public ServerCommandResult ExecuteServerCommand(int peerId, NetworkCommand cmd)
	{
		return GameContext.CommandAuthority.ExecuteServerCommand(peerId, cmd);
	}

	public bool TryGetPlayerEntityForPeer(int peerId, out Entity playerEntity)
	{
		return GameContext.CommandAuthority.TryGetPlayerEntityForPeer(peerId, out playerEntity);
	}

	public bool ValidateSpellCommandForHarness(int peerId, NetworkCommand cmd, out string rejectionReason)
	{
		return GameContext.CommandAuthority.ValidateSpellCommandForHarness(peerId, cmd, out rejectionReason);
	}

	public ReplicatedReferenceIndex References => _references;

	private readonly ReplicatedReferenceIndex _references = new();


	public bool IsReferenceUnresolved(int localEntityId, int componentTypeId) =>
		_references.IsReferenceUnresolved(localEntityId, componentTypeId);

	public void ForgetReferencesHeldBy(int localEntityId) => _references.ForgetAllHeldBy(localEntityId);

	public Entity FindWorldEntity()
	{
		Entity worldEntity = GameContext.Simulation.WorldEntity;
		if (GameContext.World is not { } foundWorld || worldEntity == Entity.Null) return Entity.Null;
		if (!foundWorld.IsAlive(worldEntity)) return Entity.Null;
		return foundWorld.Has<NetworkState>(worldEntity) ? worldEntity : Entity.Null;
	}

	public bool WasClientInMultiplayer { get; private set; } = false;
	public bool IsConnectionLost { get; private set; } = false;

	public int LocalPeerId
	{
		get
		{
			var worldEntity = FindWorldEntity();
			return worldEntity != Entity.Null && World.Has<NetworkState>(worldEntity)
				? World.Get<NetworkState>(worldEntity).LocalPeerId
				: 1;
		}
		set
		{
			var worldEntity = FindWorldEntity();
			if (worldEntity != Entity.Null && World.Has<NetworkState>(worldEntity))
			{
				ref var state = ref World.Get<NetworkState>(worldEntity);
				state.LocalPeerId = value;
			}
		}
	}

	public float CommandSendTimer
	{
		get
		{
			var worldEntity = FindWorldEntity();
			return worldEntity != Entity.Null && World.Has<NetworkState>(worldEntity)
				? World.Get<NetworkState>(worldEntity).CommandSendTimer
				: 0f;
		}
		set
		{
			var worldEntity = FindWorldEntity();
			if (worldEntity != Entity.Null && World.Has<NetworkState>(worldEntity))
			{
				ref var state = ref World.Get<NetworkState>(worldEntity);
				state.CommandSendTimer = value;
			}
		}
	}

	public ulong LastSnapshotReceivedTime
	{
		get
		{
			var worldEntity = FindWorldEntity();
			return worldEntity != Entity.Null && World.Has<NetworkState>(worldEntity)
				? World.Get<NetworkState>(worldEntity).LastSnapshotReceivedTime
				: 0;
		}
		set
		{
			var worldEntity = FindWorldEntity();
			if (worldEntity != Entity.Null && World.Has<NetworkState>(worldEntity))
			{
				ref var state = ref World.Get<NetworkState>(worldEntity);
				state.LastSnapshotReceivedTime = value;
			}
		}
	}

	public void MarkClientEnteredMultiplayer()
	{
		WasClientInMultiplayer = true;
		LastSnapshotReceivedTime = Time.GetTicksMsec();
	}

	/// <summary>
	///     States that the authority said something, whatever it was. A paused match publishes no world, so the pause it
	///     keeps restating is the only thing arriving: counting only descriptions made a pause longer than the liveness
	///     window read as a match that had gone away.
	/// </summary>
	public void NoteAuthorityAlive() => LastSnapshotReceivedTime = Time.GetTicksMsec();

	public void BroadcastMessageDomainLogic(string message) => GameLog.LogToConsole($"[HOST BROADCAST] {message}");

	public void ReportAuthorityLost() => IsConnectionLost = true;

	public void UpdateConnectionStatus(bool multiplayerActive, bool isServer)
	{
		bool isLost;
		if (multiplayerActive && !isServer)
		{
			ulong now = Time.GetTicksMsec();
			ulong lastReceived = LastSnapshotReceivedTime;
			if (lastReceived > 0)
			{
				double timeSinceLastSnapshot = (now - lastReceived) / 1000.0;
				isLost = timeSinceLastSnapshot > 30.0;
			}
			else
			{
				isLost = false;
			}
		}
		else
		{
			isLost = false;
		}

		IsConnectionLost = isLost;
	}

	public static bool ArePlayerIndicesEnemies(int playerIndex1, int playerIndex2)
	{
		if (playerIndex1 == playerIndex2) return false;

		if (GameContext.SimulationService != null)
		{
			return GameContext.SimulationService.ArePlayersEnemies(playerIndex1, playerIndex2);
		}

		if (!HasActiveLobby()) return playerIndex1 != playerIndex2;

		int t1 = GetTeamIndexForPlayerIndex(playerIndex1, playerIndex1);
		int t2 = GetTeamIndexForPlayerIndex(playerIndex2, playerIndex2);
		return t1 != t2;
	}

	private static bool HasActiveLobby()
	{
		var lobby = GameContext.Lobby;
		if (lobby?.PlayerList == null) return false;
		return lobby.PlayerList.Count > 0;
	}

	private static int GetTeamIndexForPlayerIndex(int playerIndex, int defaultTeam)
	{
		var list = GameContext.Lobby?.PlayerList;
		if (list == null) return defaultTeam;

		for (int i = 0; i < list.Count; i++)
		{
			if (list[i].Slot == playerIndex)
			{
				return list[i].TeamIndex;
			}
		}
		return defaultTeam;
	}

	public void StartCountdownTimer(float duration, string label, bool multiplayerActive, bool isServerActive, Action<float, string> startView, Action<float, string> rpcAction)
	{
		startView?.Invoke(duration, label);
		if (multiplayerActive && isServerActive)
		{
			rpcAction?.Invoke(duration, label);
		}
	}

	public void BroadcastActionIfServer(bool isServer, Action rpcAction)
	{
		if (isServer && rpcAction != null)
		{
			rpcAction.Invoke();
		}
	}

	public void SetWeather(string weatherType, bool isMultiplayer, bool isServer, Action<string> viewAction, Action<string> rpcAction)
	{
		viewAction?.Invoke(weatherType);
		if (isMultiplayer && isServer) rpcAction?.Invoke(weatherType);
	}

	public void RemoveMultiplayerMapping(int entityId)
	{
		ForgetReferencesHeldBy(entityId);

		if (!World.TryGet<NetworkMappingState>(GameContext.Simulation.WorldEntity, out var mapState)) return;

		if (mapState.ClientToServerEntityMap.TryGetValue(entityId, out int serverEntityId))
		{
			mapState.ServerToClientEntityMap.Remove(serverEntityId);
			ReplicatedEntityReferences.Unregister(serverEntityId);
		}

		mapState.ClientToServerEntityMap.Remove(entityId);
	}
}
