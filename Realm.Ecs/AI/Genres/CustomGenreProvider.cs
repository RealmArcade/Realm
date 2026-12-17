using System.Numerics;
using Realm.Ecs.AI.Affordances;
using Realm.Ecs.AI.Policy;

namespace Realm.Ecs.AI.Genres;

/// <summary>
/// The genre a map supplies itself. The map states what a bot can see in its world and what it may do, so a map is
/// not limited to the genres the engine ships.
/// </summary>
public class CustomGenreProvider : IAiGenreProvider
{
	/// <summary>The genre name a bot profile states to select this provider.</summary>
	public string GenreName => "custom";

	/// <summary>How many features an affordance carries, which sizes the bot's weight vector.</summary>
	public int FeatureCount { get; set; } = 8;

	/// <summary>The feature names, in the order the map fills them, for diagnostics.</summary>
	public IReadOnlyList<string> FeatureNames { get; set; } = Array.Empty<string>();

	/// <summary>The delegate the map supplies to fill the list of what a player can do.</summary>
	public CustomAffordanceScannerDelegate? CustomScanner { get; set; }

	/// <summary>The delegate the map supplies to perform a chosen affordance.</summary>
	public CustomActionExecutorDelegate? CustomExecutor { get; set; }

	/// <summary>The weights a new bot profile starts with, or empty for even weights.</summary>
	public float[] DefaultWeights { get; set; } = Array.Empty<float>();

	/// <summary>Returns the weights a new bot profile starts with, which is a copy the caller may tune.</summary>
	/// <returns>The weights for this genre, one per feature.</returns>
	public float[] GetDefaultWeights()
	{
		if (DefaultWeights != null && DefaultWeights.Length == FeatureCount)
		{
			return (float[])DefaultWeights.Clone();
		}

		var weights = new float[FeatureCount];
		for (int i = 0; i < FeatureCount; i++)
		{
			weights[i] = 0.5f;
		}

		return weights;
	}

	/// <summary>Creates the profile a bot runs before map tuning or training.</summary>
	/// <param name="mapName">The map the profile belongs to, which the profile states for the bot's record.</param>
	/// <returns>A profile carrying this genre's default weights.</returns>
	public BotProfile CreateDefaultProfile(string mapName)
	{
		return new BotProfile
		{
			Genre = "custom",
			MapName = mapName,
			Weights = GetDefaultWeights()
		};
	}

	/// <summary>
	/// Takes the lobby settings this genre reads. This genre reads none, because the map configures it through its own
	/// delegates instead.
	/// </summary>
	/// <param name="parameters">The settings a lobby or a bot profile carries.</param>
	public void ConfigureFromParameters(IReadOnlyDictionary<string, string> parameters)
	{
	}

	/// <summary>Fills the destination list with what the player can do in its world right now, through the map's scanner.</summary>
	/// <param name="world">The world the player plays in.</param>
	/// <param name="playerIndex">The player the bot decides for.</param>
	/// <param name="destinationList">The list to fill. It is cleared first, so a caller may reuse it every tick.</param>
	/// <param name="customContext">What the map's scanner may read to judge the world, or null.</param>
	public void ScanAffordances(EcsWorld world, int playerIndex, List<GenericAffordance> destinationList, object? customContext = null)
	{
		destinationList.Clear();
		CustomScanner?.Invoke(world, playerIndex, destinationList, customContext);
	}

	/// <summary>Performs one affordance through the map's executor, or reports it to the caller when the map supplies none.</summary>
	/// <param name="world">The world the player plays in.</param>
	/// <param name="playerIndex">The player the bot decides for.</param>
	/// <param name="aff">The affordance the bot chose.</param>
	/// <param name="customActionCallback">The callback that reports the action when the map supplies no executor.</param>
	public void ExecuteAction(EcsWorld world, int playerIndex, in GenericAffordance aff, Action<int, string, Vector3, string, string>? customActionCallback = null)
	{
		if (CustomExecutor != null)
		{
			CustomExecutor(world, playerIndex, aff, customActionCallback);
		}
		else
		{
			customActionCallback?.Invoke(playerIndex, aff.ActionId, aff.TargetPosition, aff.Intent.ToString(), aff.PayloadId);
		}
	}
}