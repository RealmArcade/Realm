using System.Collections.Generic;
using System.Numerics;
using Realm.Ecs;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Utils;
using Realm.Shared.Network;

namespace Realm.Shared.Simulation;

public partial class CommandAuthorityService
{
	private const float DropOnUnitReach = 80f;

	private void HandleDropItemCommand(int peerId, NetworkCommand cmd, List<int> rejectedServerEntityIds, ref string rejectionReason)
	{
		DropItemArgument.Parse(cmd.ArgString, out string itemId, out int charges, out int recipientEntityId);
		var targetPosition = new Vector3(cmd.TargetPosition.X, cmd.TargetPosition.Y, cmd.TargetPosition.Z);

		if (itemId.Length == 0)
		{
			const string noItemReason = "no item was named";
			for (int index = 0; index < cmd.UnitEntityIds.Count; index++)
			{
				RecordCommandRejection(rejectedServerEntityIds, cmd.UnitEntityIds[index], noItemReason);
			}

			if (string.IsNullOrEmpty(rejectionReason)) rejectionReason = noItemReason;
			return;
		}

		foreach (int serverId in cmd.UnitEntityIds)
		{
			var entity = _targets.Resolve(serverId);
			if (entity == Entity.Null || !IsClientAuthorized(peerId, entity))
			{
				RecordCommandRejection(rejectedServerEntityIds, serverId, $"entity {serverId} is not owned by peer {peerId}");
				if (string.IsNullOrEmpty(rejectionReason)) rejectionReason = $"entity {serverId} is not owned by peer {peerId}";
				continue;
			}

			if (RejectsPlayerOrder(entity, serverId, rejectedServerEntityIds, ref rejectionReason)) continue;

			if (!_context.World.Has<Inventory>(entity) || !_context.World.Get<Inventory>(entity).HasItem(itemId))
			{
				RecordCommandRejection(rejectedServerEntityIds, serverId, $"entity {serverId} does not carry that item");
				if (string.IsNullOrEmpty(rejectionReason)) rejectionReason = $"entity {serverId} does not carry that item";
				continue;
			}

			if (_context.World.TryGet<SoulboundItems>(entity, out SoulboundItems bound) && bound.Contains(itemId))
			{
				RecordCommandRejection(rejectedServerEntityIds, serverId, $"entity {serverId} has '{itemId}' bound to it");
				if (string.IsNullOrEmpty(rejectionReason)) rejectionReason = $"entity {serverId} has '{itemId}' bound to it";
				continue;
			}

			Entity recipient = ResolveDropRecipient(entity, recipientEntityId, targetPosition);
			ApplyDropOrder(entity, itemId, charges, targetPosition, recipient);
		}
	}

	private Entity ResolveDropRecipient(Entity giving, int recipientEntityId, Vector3 targetPosition)
	{
		if (recipientEntityId > 0)
		{
			var named = _targets.Resolve(recipientEntityId);
			if (named != Entity.Null && ReceivesHandover(named)) return named;
		}

		Entity best = Entity.Null;
		float bestDistance = DropOnUnitReach;

		var query = new QueryDescription().WithAll<Position, Health>().WithNone<Dead, Building>();
		_context.World.Query(in query, (Entity candidate, ref Position candidatePosition) =>
		{
			if (candidate == giving) return;
			if (!ReceivesHandover(candidate)) return;

			float distance = (candidatePosition.Value - targetPosition).Length();
			if (distance > bestDistance) return;

			bestDistance = distance;
			best = candidate;
		});

		return best;
	}

	private bool ReceivesHandover(Entity unit)
	{
		return unit != Entity.Null
			&& _context.World.IsAlive(unit)
			&& _context.World.Has<Position>(unit)
			&& !_context.World.Has<Dead>(unit)
			&& !_context.World.Has<Building>(unit);
	}

	private void ApplyDropOrder(Entity entity, string itemId, int charges, Vector3 targetPosition, Entity recipient)
	{
		ClearUnitOrders(entity);
		_context.World.SetOrAdd(entity, new DropItemTask(itemId, charges, targetPosition, recipient));
		_context.World.SetOrAdd(entity, new MoveTo(targetPosition));
	}
}
