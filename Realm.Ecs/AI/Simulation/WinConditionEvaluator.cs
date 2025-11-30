
namespace Realm.Ecs.AI.Simulation;

/// <summary>Decides who has won a simulated match, or reports that nobody has yet.</summary>
/// <param name="world">The world the match is played in.</param>
/// <param name="matchDurationSeconds">How long the match has run, in seconds of simulation time.</param>
/// <returns>The index of the winning player, or null while the match is undecided.</returns>
public delegate int? WinConditionEvaluator(EcsWorld world, float matchDurationSeconds);