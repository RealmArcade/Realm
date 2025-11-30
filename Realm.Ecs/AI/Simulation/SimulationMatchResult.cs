namespace Realm.Ecs.AI.Simulation;

/// <summary>
///     What one headless bot-versus-bot simulation settled: who won, how long it took, and how much each side trained.
/// </summary>
public class SimulationMatchResult
{
	/// <summary>The player that won, or -1 when the match reached no winner.</summary>
	public int WinnerPlayerIndex { get; set; } = -1;
	/// <summary>How many simulation ticks the match ran.</summary>
	public int TotalTicksExecuted { get; set; }
	/// <summary>How long the match took, in seconds of simulation time.</summary>
	public float MatchDurationSeconds { get; set; }
	/// <summary>How many units the first player trained, which shows whether its build order ran at all.</summary>
	public int Player0UnitsBuilt { get; set; }
	/// <summary>How many units the second player trained.</summary>
	public int Player1UnitsBuilt { get; set; }
}