using System.Collections.Generic;

namespace Realm.Ecs.Replication;

/// <summary>
///     Maps the host entity ids carried by replicated components onto the client entities that represent them.
/// </summary>
public static class ReplicatedEntityReferences
{
	private static readonly Dictionary<int, int> _localIdsByServerId = new();

	/// <summary>Records the client entity that stands for one entity the authority sent.</summary>
	/// <param name="serverEntityId">The identifier the authority gave the entity.</param>
	/// <param name="localEntityId">The identifier of the client entity that represents it.</param>
	public static void Register(int serverEntityId, int localEntityId)
	{
		if (serverEntityId < 0 || localEntityId < 0) return;
		_localIdsByServerId[serverEntityId] = localEntityId;
	}

	/// <summary>Forgets one entity, which it is no longer replicated.</summary>
	/// <param name="serverEntityId">The identifier the authority gave the entity.</param>
	public static void Unregister(int serverEntityId)
	{
		_localIdsByServerId.Remove(serverEntityId);
	}

	/// <summary>Forgets every entity, which is what a fresh match starts from.</summary>
	public static void Clear()
	{
		_localIdsByServerId.Clear();
	}

	/// <summary>Translates an entity the authority named into the client entity that represents it.</summary>
	/// <param name="serverEntity">The entity as the authority named it.</param>
	/// <returns>The client entity, or <see cref="Entity.Null" /> when no client entity represents it yet.</returns>
	public static Entity Resolve(Entity serverEntity)
	{
		if (serverEntity == Entity.Null) return Entity.Null;
		return _localIdsByServerId.TryGetValue(serverEntity.Id, out int localEntityId) ? new Entity(localEntityId) : Entity.Null;
	}
}
