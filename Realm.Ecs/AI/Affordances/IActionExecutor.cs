using System.Numerics;

namespace Realm.Ecs.AI.Affordances;

/// <summary>A thing that can carry out an affordance a policy chose, on behalf of one player.</summary>
public interface IActionExecutor
{
	/// <summary>Carries out the chosen affordance.</summary>
	/// <param name="world">The world the action is taken in.</param>
	/// <param name="playerIndex">The player that acts.</param>
	/// <param name="affordance">The affordance to carry out.</param>
	/// <param name="customActionCallback">The map's callback for intents the executor does not handle itself.</param>
	void ExecuteAction(EcsWorld world, int playerIndex, in GenericAffordance affordance, Action<int, string, Vector3, string, string>? customActionCallback = null);
}