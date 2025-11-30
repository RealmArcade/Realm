using Realm.Ecs.AI.Affordances;
using Realm.Ecs.AI.Policy;

namespace Realm.Ecs.AI.Genres;

/// <summary>
///     What a genre adds to a bot: the features it describes its actions with, the weights it starts from, and the
///     parameters a map states for it. It scans and executes through the affordance interfaces it extends, so a bot
///     treats every genre the same way.
/// </summary>
public interface IAiGenreProvider : IAffordanceScanner, IActionExecutor
{
	/// <summary>The genre name this provider registers under, and the name a map and a profile refer to it by.</summary>
	string GenreName { get; }

	/// <summary>The weights a fresh bot of this genre starts with, one per feature.</summary>
	/// <returns>One weight per feature, in the order the provider describes its features.</returns>
	float[] GetDefaultWeights();

	/// <summary>Builds the profile a bot plays this genre with on one map.</summary>
	/// <param name="mapName">The map the profile is kept under.</param>
	/// <returns>The profile the bot plays with until it is tuned.</returns>
	BotProfile CreateDefaultProfile(string mapName);

	/// <summary>Reads the parameters a map declares for this genre, such as the places a tower may be built.</summary>
	/// <param name="parameters">The genre parameters the map declared.</param>
	void ConfigureFromParameters(IReadOnlyDictionary<string, string> parameters);
}