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

/// <summary>drop orders: a unit walking an item it carries to a spot and putting it down there, or handing it over.</summary>
public partial class CommandAuthorityService
{
	/// <summary>
	///     How far the unit a drop was pointed at may stand from the spot the click landed on. A click resolves only the
	///     ground behind a unit, so the spot is a shadow of the unit and sits a body length or two from it.
	/// </summary>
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

	/// <summary>
	///     Reads the unit a drop was pointed at. A client that names the unit it clicked resolves it to that unit, while
	///     one that only sends the spot it clicked is matched to a unit of the same player standing on that spot, so a
	///     drop aimed at a unit hands the pieces over however the sender phrased the order.
	/// </summary>
	/// <param name="giving">The unit letting the pieces go, which is never its own recipient.</param>
	/// <param name="recipientEntityId">The server entity id the client named, or zero.</param>
	/// <param name="targetPosition">The spot the click landed on.</param>
	/// <returns>The unit the pieces go to, or <see cref="Entity.Null" /> when they go to the ground.</returns>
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

	/// <summary>
	///     Answers whether a unit can take pieces handed to it: it has to be alive and whole rather than a building,
	///     which has no inventory to hand into.
	/// </summary>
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
