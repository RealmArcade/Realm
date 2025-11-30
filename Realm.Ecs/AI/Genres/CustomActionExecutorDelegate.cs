using System.Numerics;
using Realm.Ecs.AI.Affordances;

namespace Realm.Ecs.AI.Genres;

/// <summary>
///     Carries out the action a bot chose on a map's behalf. A genre states how a chosen affordance becomes an order, and
///     the map's own callback receives it, so the genre never needs to know the map's rules.
/// </summary>
/// <param name="world">The world to write.</param>
/// <param name="playerIndex">The player the bot plays.</param>
/// <param name="affordance">The affordance the policy chose.</param>
/// <param name="customActionCallback">The map's own action handler.</param>
public delegate void CustomActionExecutorDelegate(EcsWorld world, int playerIndex, in GenericAffordance affordance, Action<int, string, Vector3, string, string>? customActionCallback);