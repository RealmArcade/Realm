using System;
using System.Numerics;
using Realm.Ecs;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Services;
using Realm.Shared.Metadata;
using Realm.Shared.Simulation;

namespace Realm.Shared.Maps;

public enum BuildingPlacementRefusal
{
	None,

	TemplateNotDefined,

	BuildingSupplyReached,

	FoodCapReached,

	CannotPay
}

public static class BuildingPlacementService
{
	public static bool TryPlace(
		EcsWorld world,
		DefinitionCatalog catalog,
		string templateId,
		Vector3 position,
		PlayerEntity ownerPlayer,
		Entity workerEntity,
		out Entity buildingEntity,
		out BuildingPlacementRefusal refusal)
	{
		buildingEntity = Entity.Null;
		refusal = BuildingPlacementRefusal.None;
		if (string.IsNullOrEmpty(templateId)) return false;
		if (ownerPlayer.Value == Entity.Null || !world.IsAlive(ownerPlayer.Value)) return false;

		UnitMetadata? metadata = catalog.FindUnitOrBuilding(templateId);
		if (metadata == null)
		{
			refusal = BuildingPlacementRefusal.TemplateNotDefined;
			return false;
		}

		if (!CanPlaceWithinBuildingSupply(world, ownerPlayer))
		{
			refusal = BuildingPlacementRefusal.BuildingSupplyReached;
			return false;
		}

		if (!PlayerPopulationRules.FitsWithinCap(world, ownerPlayer.Value, metadata.PopCost))
		{
			refusal = BuildingPlacementRefusal.FoodCapReached;
			return false;
		}

		if (!PlayerResourceCost.TryCharge(world, ownerPlayer.Value, metadata))
		{
			refusal = BuildingPlacementRefusal.CannotPay;
			return false;
		}

		float buildSeconds = Math.Max(metadata.ProductionTime, 0f);

		bool builtByWorker = workerEntity != Entity.Null && world.IsAlive(workerEntity);

		buildingEntity = UnitEntityFactory.CreateFromMetadata(world, catalog, templateId, position, 0f, 0f, ownerPlayer, bypassPopulation: false);
		if (buildingEntity == Entity.Null) return false;

		if (world.TryGet<UnitOwnerPlayer>(ownerPlayer.Value, out UnitOwnerPlayer owner))
		{
			world.SetOrAdd(buildingEntity, owner);
		}

		if (!builtByWorker) return true;

		world.SetOrAdd(buildingEntity, new ConstructionState(buildSeconds));
		world.SetOrAdd(buildingEntity, new UnderConstruction());
		world.SetOrAdd(workerEntity, new BuildTask(buildingEntity, buildSeconds));
		world.SetOrAdd(workerEntity, new MoveTo(position));
		return true;
	}

	public static int CountBuildingsOwnedBy(EcsWorld world, PlayerEntity ownerPlayer)
	{
		if (ownerPlayer.Value == Entity.Null) return 0;

		int count = 0;
		foreach (Entity entity in world.Query<Owner, Building>())
		{
			if (!world.TryGet<Owner>(entity, out Owner owner)) continue;
			if (owner.PlayerEntity.Value != ownerPlayer.Value) continue;

			count++;
		}

		return count;
	}

	public static int GetBuildingSupply(EcsWorld world, PlayerEntity ownerPlayer)
	{
		if (ownerPlayer.Value == Entity.Null) return 0;
		if (!world.TryGet<PlayerBuildingLimit>(ownerPlayer.Value, out PlayerBuildingLimit buildingLimit)) return 0;

		return Math.Max(buildingLimit.Value, 0);
	}

	public static bool CanPlaceWithinBuildingSupply(EcsWorld world, PlayerEntity ownerPlayer)
	{
		int supply = GetBuildingSupply(world, ownerPlayer);
		if (supply <= 0) return true;

		return CountBuildingsOwnedBy(world, ownerPlayer) < supply;
	}
}
