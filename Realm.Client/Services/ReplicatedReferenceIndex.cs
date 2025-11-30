using System.Collections.Generic;
using Realm.Client.Core;
using Realm.Ecs;
using Realm.Ecs.Replication;
using Realm.Shared.Network;

namespace Realm.Client.Services;

public class ReplicatedReferenceIndex
{
	private readonly Dictionary<int, List<(int LocalEntityId, IReplicatedComponentCodec Codec)>> _referrersByServerEntityId = new();
	private readonly Dictionary<(int LocalEntityId, int ComponentTypeId), int> _referencedServerEntityIds = new();
	private readonly Dictionary<int, List<int>> _referencedComponentTypesByLocalEntity = new();

	public void Clear()
	{
		_referrersByServerEntityId.Clear();
		_referencedServerEntityIds.Clear();
		_referencedComponentTypesByLocalEntity.Clear();
	}

	public void Record(ComponentDelta delta, Entity referrer, IReplicatedComponentCodec codec)
	{
		if (codec is not INormalizingComponentCodec normalizing) return;

		if (delta.Bytes == null || delta.Bytes.Length == 0)
		{
			Forget(referrer.Id, codec.ComponentTypeId);
			return;
		}

		int referencedServerEntityId = normalizing.ReadReferencedServerEntityId(delta.Bytes);
		var referenceKey = (referrer.Id, codec.ComponentTypeId);
		if (_referencedServerEntityIds.TryGetValue(referenceKey, out int previousServerEntityId))
		{
			if (previousServerEntityId == referencedServerEntityId) return;
			Forget(referrer.Id, codec.ComponentTypeId);
		}

		if (referencedServerEntityId < 0) return;

		if (!_referrersByServerEntityId.TryGetValue(referencedServerEntityId, out var referrers))
		{
			referrers = new List<(int LocalEntityId, IReplicatedComponentCodec Codec)>(4);
			_referrersByServerEntityId[referencedServerEntityId] = referrers;
		}

		referrers.Add((referrer.Id, codec));
		_referencedServerEntityIds[referenceKey] = referencedServerEntityId;

		if (!_referencedComponentTypesByLocalEntity.TryGetValue(referrer.Id, out List<int>? componentTypeIds))
		{
			componentTypeIds = new List<int>(2);
			_referencedComponentTypesByLocalEntity[referrer.Id] = componentTypeIds;
		}

		if (!componentTypeIds.Contains(codec.ComponentTypeId)) componentTypeIds.Add(codec.ComponentTypeId);
	}

	public bool IsReferenceUnresolved(int localEntityId, int componentTypeId)
	{
		if (!_referencedServerEntityIds.TryGetValue((localEntityId, componentTypeId), out int serverEntityId)) return false;

		return ReplicatedEntityReferences.Resolve(new Entity(serverEntityId)) == Entity.Null;
	}

	public void ForgetAllHeldBy(int localEntityId)
	{
		if (!_referencedComponentTypesByLocalEntity.Remove(localEntityId, out List<int>? componentTypeIds)) return;

		for (int index = 0; index < componentTypeIds.Count; index++) Forget(localEntityId, componentTypeIds[index]);
	}

	public void Forget(int localEntityId, int componentTypeId)
	{
		var referenceKey = (localEntityId, componentTypeId);

		if (_referencedComponentTypesByLocalEntity.TryGetValue(localEntityId, out List<int>? heldComponentTypeIds))
		{
			heldComponentTypeIds.Remove(componentTypeId);
			if (heldComponentTypeIds.Count == 0) _referencedComponentTypesByLocalEntity.Remove(localEntityId);
		}

		if (!_referencedServerEntityIds.TryGetValue(referenceKey, out int serverEntityId)) return;

		_referencedServerEntityIds.Remove(referenceKey);
		if (!_referrersByServerEntityId.TryGetValue(serverEntityId, out var referrers)) return;

		for (int index = referrers.Count - 1; index >= 0; index--)
		{
			if (referrers[index].LocalEntityId != localEntityId || referrers[index].Codec.ComponentTypeId != componentTypeId) continue;
			referrers.RemoveAt(index);
		}

		if (referrers.Count == 0) _referrersByServerEntityId.Remove(serverEntityId);
	}

	public void Refix(int serverEntityId)
	{
		if (!_referrersByServerEntityId.TryGetValue(serverEntityId, out var referrers)) return;

		EcsWorld? world = GameContext.World;
		if (world == null) return;

		Entity reference = ReplicatedEntityReferences.Resolve(new Entity(serverEntityId));

		for (int index = 0; index < referrers.Count; index++)
		{
			var referrer = referrers[index];
			Entity localEntity = new(referrer.LocalEntityId);
			if (!world.IsAlive(localEntity)) continue;
			if (referrer.Codec is not INormalizingComponentCodec normalizing) continue;

			normalizing.Repoint(world, localEntity, reference);
		}
	}
}
