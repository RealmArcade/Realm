using System;
using System.Numerics;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Core;
using Realm.Ecs.AI.Affordances;

namespace Realm.Ecs.AI.Genres.Common;

/// <summary>
///     The steps several genres share: whose entity one is, how much a player holds, how a chosen cast is carried out and
///     how a feature vector is built.
/// </summary>
public static class AiGenreUtils
{
	/// <summary>Finds the player slot that owns an entity, following its owner entity when it does not name a slot itself.</summary>
	/// <param name="world">The world to read.</param>
	/// <param name="entity">The entity to ask about.</param>
	/// <returns>The player slot that owns the entity, or minus one when no player does.</returns>
	public static int GetOwnerIndex(EcsWorld world, Entity entity)
	{
		if (world.Has<UnitOwnerPlayer>(entity))
		{
			return world.Get<UnitOwnerPlayer>(entity).PlayerIndex;
		}

		if (!world.Has<Owner>(entity)) return -1;

		var pEnt = world.Get<Owner>(entity).PlayerEntity.Value;
		if (world.IsAlive(pEnt) && world.Has<UnitOwnerPlayer>(pEnt))
		{
			return world.Get<UnitOwnerPlayer>(pEnt).PlayerIndex;
		}

		return -1;
	}

	/// <summary>Reads a player's gold from the entity that carries the stockpile.</summary>
	/// <param name="world">The world to read.</param>
	/// <param name="playerEntity">The entity that carries the player's resources.</param>
	/// <param name="fallback">The gold to answer with when the entity is missing or carries no stockpile.</param>
	/// <returns>The player's gold, or the fallback.</returns>
	public static int GetPlayerGold(EcsWorld world, Entity playerEntity, int fallback = 1000)
	{
		if (!world.IsAlive(playerEntity) || !world.Has<PlayerResources>(playerEntity)) return fallback;

		return world.Get<PlayerResources>(playerEntity).Gold;
	}

	/// <summary>
	///     Reads a player's gold by slot, searching the query for the stockpile that names the slot. A genre that already
	///     holds the query passes it in rather than building one per decision.
	/// </summary>
	/// <param name="world">The world to read.</param>
	/// <param name="playerIndex">The player slot to read.</param>
	/// <param name="playerResourcesQuery">The query that finds the entities carrying player resources.</param>
	/// <param name="fallback">The gold to answer with when no stockpile names the slot.</param>
	/// <returns>The player's gold, or the fallback.</returns>
	public static int GetPlayerGold(EcsWorld world, int playerIndex, in QueryDescription playerResourcesQuery, int fallback = 500)
	{
		Entity playerEntity = Entity.Null;
		world.Query(in playerResourcesQuery, (Entity pe) =>
		{
			if (world.Has<UnitOwnerPlayer>(pe) && world.Get<UnitOwnerPlayer>(pe).PlayerIndex == playerIndex)
			{
				playerEntity = pe;
			}
			else if (playerEntity == Entity.Null)
			{
				playerEntity = pe;
			}
		});

		if (world.IsAlive(playerEntity) && world.Has<PlayerResources>(playerEntity))
		{
			return world.Get<PlayerResources>(playerEntity).Gold;
		}

		return fallback;
	}

	/// <summary>
	///     Carries out a chosen cast: the caster's cooldown starts and the map's own action handler is called, because only
	///     the map knows what its abilities do.
	/// </summary>
	/// <param name="world">The world to write.</param>
	/// <param name="playerIndex">The player whose bot chose the cast.</param>
	/// <param name="aff">The affordance the policy chose.</param>
	/// <param name="customActionCallback">The map's own action handler, called with the player, the action id, the position, the intent and the payload.</param>
	public static void HandleCastIntent(EcsWorld world, int playerIndex, in GenericAffordance aff, Action<int, string, Vector3, string, string>? customActionCallback)
	{
		if (!string.IsNullOrEmpty(aff.ActionId) && world.Has<SpellCooldowns>(aff.SourceEntity))
		{
			ref var cooldowns = ref world.Get<SpellCooldowns>(aff.SourceEntity);
			cooldowns.Set(aff.ActionId, 5.0f, 5.0f);
		}

		customActionCallback?.Invoke(playerIndex, aff.ActionId, aff.TargetPosition, "Cast", aff.PayloadId);
	}

	/// <summary>Builds a feature vector from up to eight named features, dropping the ones past the stated length.</summary>
	/// <param name="f0">The first feature.</param>
	/// <param name="f1">The second feature.</param>
	/// <param name="f2">The third feature.</param>
	/// <param name="f3">The fourth feature.</param>
	/// <param name="f4">The fifth feature.</param>
	/// <param name="f5">The sixth feature.</param>
	/// <param name="f6">The seventh feature.</param>
	/// <param name="f7">The eighth feature.</param>
	/// <param name="featureCount">The length the vector is built at, which may be shorter than the eight features offered.</param>
	/// <returns>The feature vector.</returns>
	public static float[] CreateFeatureVector(float f0, float f1, float f2, float f3, float f4, float f5, float f6, float f7, int featureCount = 8)
	{
		var fVec = new float[featureCount];
		if (featureCount > 0) fVec[0] = f0;
		if (featureCount > 1) fVec[1] = f1;
		if (featureCount > 2) fVec[2] = f2;
		if (featureCount > 3) fVec[3] = f3;
		if (featureCount > 4) fVec[4] = f4;
		if (featureCount > 5) fVec[5] = f5;
		if (featureCount > 6) fVec[6] = f6;
		if (featureCount > 7) fVec[7] = f7;
		return fVec;
	}
}
