using System;
using Realm.Ecs;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Services;
using Realm.Shared.Network;

namespace Realm.Shared.Simulation;

public partial class CommandAuthorityService
{
	public Action<Entity>? ConstructionCancelledSink { get; set; }

	private bool DispatchConstructionCommand(int peerId, NetworkCommand cmd, ref string rejectionReason)
	{
		if (cmd.CommandType != "cancel_construction") return false;

		HandleCancelConstructionCommand(peerId, cmd, ref rejectionReason);
		return true;
	}

	private void HandleCancelConstructionCommand(int peerId, NetworkCommand cmd, ref string rejectionReason)
	{
		foreach (int serverId in cmd.UnitEntityIds)
		{
			Entity site = _targets.Resolve(serverId);
			if (site == Entity.Null || !IsClientAuthorized(peerId, site))
			{
				if (string.IsNullOrEmpty(rejectionReason)) rejectionReason = $"entity {serverId} is not owned by peer {peerId}";
				continue;
			}

			if (!_context.World.Has<UnderConstruction>(site) || !_context.World.Has<ConstructionState>(site))
			{
				if (string.IsNullOrEmpty(rejectionReason)) rejectionReason = "the unit is not a site that is being raised";
				continue;
			}

			string? templateId = _context.World.TryGet<DefinitionId>(site, out DefinitionId definition) ? definition.Value : null;
			if (!_context.World.TryGet<Owner>(site, out Owner owner) || owner.PlayerEntity.Value == Entity.Null)
			{
				if (string.IsNullOrEmpty(rejectionReason)) rejectionReason = "the site states no owner to be paid back";
				continue;
			}

			Entity ownerEntity = owner.PlayerEntity.Value;
			RefundSiteCost(ownerEntity, templateId);

			_context.World.Destroy(site);

			ConstructionCancelledSink?.Invoke(site);
		}
	}

	private void RefundSiteCost(Entity ownerEntity, string? templateId)
	{
		if (!TryGetProductionCosts(templateId, out ProductionCosts costs)) return;
		if (!_context.World.TryGet<PlayerResources>(ownerEntity, out PlayerResources resources)) return;

		resources.Gold += (int)costs.Gold;
		resources.Wood += (int)costs.Wood;
		resources.Stone += (int)costs.Stone;
		_context.World.Set(ownerEntity, resources);
	}
}
