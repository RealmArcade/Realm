using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core
{
	/// <summary>
	///     Holds mapping dictionaries between server/client entities and peer ID to player entities.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public struct NetworkMappingState
	{
		/// <summary>Handle of the payload mapping a server entity id to the client entity that presents it.</summary>
		public int ServerToClientHandle;
		/// <summary>Handle of the payload mapping a client entity id back to its server entity id.</summary>
		public int ClientToServerHandle;
		/// <summary>Handle of the payload mapping a network peer id to the entity that plays for it.</summary>
		public int PeerIdToPlayerHandle;
		/// <summary>Handle of the payload holding one player entity per seat index.</summary>
		public int PlayerEntitiesHandle;

		/// <summary>
		///     Registers the given maps as payloads, so the struct itself only carries handles into the payload store.
		/// </summary>
		/// <param name="serverToClientEntityMap">Server entity id to client entity.</param>
		/// <param name="clientToServerEntityMap">Client entity id to server entity id.</param>
		/// <param name="peerIdToPlayerEntityMap">Network peer id to the player entity.</param>
		public NetworkMappingState(
			Dictionary<int, Entity> serverToClientEntityMap,
			Dictionary<int, int> clientToServerEntityMap,
			Dictionary<int, Entity> peerIdToPlayerEntityMap)
		{
			ServerToClientHandle = ColdPayloadRegistry<Dictionary<int, Entity>>.Register(serverToClientEntityMap);
			ClientToServerHandle = ColdPayloadRegistry<Dictionary<int, int>>.Register(clientToServerEntityMap);
			PeerIdToPlayerHandle = ColdPayloadRegistry<Dictionary<int, Entity>>.Register(peerIdToPlayerEntityMap);
			PlayerEntitiesHandle = ColdPayloadRegistry<Entity[]>.Register(new Entity[25]);
		}

		/// <summary>Server entity id to client entity; the setter registers a new payload, so old readers keep their view.</summary>
		public Dictionary<int, Entity> ServerToClientEntityMap
		{
			get => ColdPayloadRegistry<Dictionary<int, Entity>>.Get(ServerToClientHandle)!;
			set => ServerToClientHandle = ColdPayloadRegistry<Dictionary<int, Entity>>.Register(value);
		}

		/// <summary>Client entity id to server entity id; the setter registers a new payload rather than editing in place.</summary>
		public Dictionary<int, int> ClientToServerEntityMap
		{
			get => ColdPayloadRegistry<Dictionary<int, int>>.Get(ClientToServerHandle)!;
			set => ClientToServerHandle = ColdPayloadRegistry<Dictionary<int, int>>.Register(value);
		}

		/// <summary>Network peer id to the entity that plays for it; the setter registers a new payload.</summary>
		public Dictionary<int, Entity> PeerIdToPlayerEntityMap
		{
			get => ColdPayloadRegistry<Dictionary<int, Entity>>.Get(PeerIdToPlayerHandle)!;
			set => PeerIdToPlayerHandle = ColdPayloadRegistry<Dictionary<int, Entity>>.Register(value);
		}

		/// <summary>One player entity per seat index; the setter registers a new array.</summary>
		public Entity[] PlayerEntities
		{
			get => ColdPayloadRegistry<Entity[]>.Get(PlayerEntitiesHandle)!;
			set => PlayerEntitiesHandle = ColdPayloadRegistry<Entity[]>.Register(value);
		}
	}
}
