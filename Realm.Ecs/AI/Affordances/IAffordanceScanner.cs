
namespace Realm.Ecs.AI.Affordances;

/// <summary>A source of the choices one player may take right now, described as affordances a policy can score.</summary>
public interface IAffordanceScanner
{
	/// <summary>How many features each affordance this scanner offers carries.</summary>
	int FeatureCount { get; }
	/// <summary>The feature names in the order a weight array indexes them.</summary>
	IReadOnlyList<string> FeatureNames { get; }
	/// <summary>Collects every choice the current state offers.</summary>
	/// <param name="world">The world the choices are read from.</param>
	/// <param name="playerIndex">The player the choices belong to.</param>
	/// <param name="destinationList">The list the affordances are written to; it is cleared first.</param>
	/// <param name="customContext">A context the genre needs, or null.</param>
	void ScanAffordances(EcsWorld world, int playerIndex, List<GenericAffordance> destinationList, object? customContext = null);
}