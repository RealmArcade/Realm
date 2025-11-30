using Realm.Ecs.AI.Genres;

namespace Realm.Ecs.AI.Affordances;

/// <summary>
/// Scans the ECS world for candidate affordances (legal actions) available to a specific player.
/// Generates normalized feature vectors for each affordance.
/// </summary>
public class AffordanceScanner : StandardRtsGenreProvider, IAffordanceScanner
{
	public new const int FeatureCount = StandardFeatureCount;

	/// <summary>Collects what the player can do right now into a new list.</summary>
	/// <param name="world">The world the player plays in.</param>
	/// <param name="playerIndex">The player the scan is for.</param>
	/// <returns>The affordances the player has, each with its feature vector.</returns>
	public List<GenericAffordance> ScanAffordances(EcsWorld world, int playerIndex)
	{
		var affordances = new List<GenericAffordance>(32);
		ScanAffordances(world, playerIndex, affordances, null);
		return affordances;
	}

	/// <summary>
	/// Collects what the player can do right now, reading definitions through the manager it is handed. When the manager
	/// is itself a list, that list is filled and returned, so a caller can reuse one buffer.
	/// </summary>
	/// <param name="world">The world the player plays in.</param>
	/// <param name="playerIndex">The player the scan is for.</param>
	/// <param name="definitionManager">The definition manager to read, or a list to fill.</param>
	/// <returns>The affordances the player has.</returns>
	public List<GenericAffordance> ScanAffordances(EcsWorld world, int playerIndex, object? definitionManager)
	{
		if (definitionManager is List<GenericAffordance> destList)
		{
			ScanAffordances(world, playerIndex, destList, null);
			return destList;
		}

		var affordances = new List<GenericAffordance>(32);
		ScanAffordances(world, playerIndex, affordances, definitionManager);
		return affordances;
	}

	/// <summary>Fills the destination list with what the player can do right now.</summary>
	/// <param name="world">The world the player plays in.</param>
	/// <param name="playerIndex">The player the scan is for.</param>
	/// <param name="destinationList">The list to fill.</param>
	public void ScanAffordances(EcsWorld world, int playerIndex, List<GenericAffordance> destinationList)
	{
		ScanAffordances(world, playerIndex, destinationList, null);
	}
}