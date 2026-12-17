
namespace Realm.Ecs.AI.Simulation;

/// <summary>
/// Fills a world before a simulated match starts, so a map can place its own units and buildings instead of the default
/// two-base game.
/// </summary>
/// <param name="world">The world to fill, which the caller has already created.</param>
public delegate void MapSimulationInitializer(EcsWorld world);