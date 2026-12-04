using System.Numerics;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Services;

namespace Realm.Ecs.AI.Affordances;

/// <summary>
/// Executes the commands the engine itself enumerated. Orders that ECS alone can carry (move, attack, hold, queue a
/// trained unit) are applied directly; a command whose effect belongs to a map script or the authority (a cast, a
/// placement) is handed to the injected executor, and the decision is only counted as made when something accepted it.
/// </summary>
public static class EngineCommandExecutor
{
	public static bool Execute(EcsWorld world, int playerIndex, in GenericAffordance affordance, AiScriptCommandExecutor? scriptExecutor)
	{
		switch (affordance.Intent)
		{
			case CommandIntent.Attack:
				if (!world.IsAlive(affordance.SourceEntity) || !world.IsAlive(affordance.TargetEntity)) return false;
				UnitOrderService.Attack(world, affordance.SourceEntity, affordance.TargetEntity);
				return true;

			case CommandIntent.MoveTo:
				if (!world.IsAlive(affordance.SourceEntity)) return false;
				UnitOrderService.MoveTo(world, affordance.SourceEntity, affordance.TargetPosition);
				return true;

			case CommandIntent.Train:
				return TryQueueProduction(world, affordance.SourceEntity, affordance.TemplateId);

			case CommandIntent.Build:
			case CommandIntent.Cast:
			case CommandIntent.Draft:
			case CommandIntent.Interact:
			case CommandIntent.Transact:
				return scriptExecutor != null && scriptExecutor(playerIndex, affordance.SourceEntity, affordance.ActionId, affordance.TemplateId, affordance.TargetPosition, affordance.Intent);

			default:
				return false;
		}
	}

	public static bool TryQueueProduction(EcsWorld world, Entity producer, string? templateId)
	{
		if (string.IsNullOrWhiteSpace(templateId)) return false;
		if (!world.IsAlive(producer) || !world.Has<ProductionQueue>(producer)) return false;

		ref ProductionQueue queue = ref world.Get<ProductionQueue>(producer);
		if (queue.Count >= EngineCommandDecisionProvider.ProductionQueueLimit) return false;
		return queue.Enqueue(templateId);
	}

	public static Vector3 RetreatTarget(Vector3 position, Vector3 enemyCenter)
	{
		Vector3 away = position - enemyCenter;
		if (away.LengthSquared() < 0.0001f) away = Vector3.UnitX;
		return position + Vector3.Normalize(away) * 15.0f;
	}
}
