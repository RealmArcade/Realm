using System.Text.Json;
using Realm.Ecs.AI.Genres;

namespace Realm.Ecs.AI.Policy;

/// <summary>
///     The tuned behaviour of one AI opponent, saved as JSON so a trainer can write profiles outside the game and a match
///     can load them. The weights index the feature vector the genre provider defines, so a profile only fits the genre
///     that produced it.
/// </summary>
public class BotProfile
{
	/// <summary>Version of the profile layout, so a reader can refuse a shape it does not know.</summary>
	public string SchemaVersion { get; set; } = "1.0.0";
	/// <summary>Map the profile was trained for.</summary>
	public string MapName { get; set; } = "GenericMap";
	/// <summary>Genre provider the weights belong to, such as rts or auto_battler.</summary>
	public string Genre { get; set; } = "rts";
	/// <summary>Build that wrote the profile; it is provenance and does not stop the profile from loading.</summary>
	public string GameBuildNumber { get; set; } = "0.0.1";
	/// <summary>Name that identifies this profile among the profiles of one map.</summary>
	public string ProfileId { get; set; } = "Default";
	/// <summary>Who or what produced the profile, such as a trainer run.</summary>
	public string Author { get; set; } = "AutoTrainer";
	/// <summary>Seconds between two decisions, which trades reaction time against thinking cost.</summary>
	public float DecisionIntervalSeconds { get; set; } = 1.0f;
	/// <summary>Multiplier that makes the bot pick fights more or less readily than the raw scores suggest.</summary>
	public float AggressionMultiplier { get; set; } = 1.0f;
	/// <summary>Softmax temperature over the scores; zero always takes the best candidate and higher values add variety.</summary>
	public float ActionTemperature { get; set; } = 0.0f;
	/// <summary>Chance from zero to one that the bot takes a worse candidate on purpose, to look less than perfect.</summary>
	public float MistakeChance { get; set; } = 0.0f;
	public string FeatureSchemaHash { get; set; } = string.Empty;
	public string FeatureSchemaVersion { get; set; } = string.Empty;
	/// <summary>Weight of each candidate feature, in the order the genre provider names them.</summary>
	public float[] Weights { get; set; } = Array.Empty<float>();
	public Dictionary<string, float> NamedWeights { get; set; } = new();
	public float[] EngineWeights { get; set; } = Array.Empty<float>();
	/// <summary>Weight of each feature used to rank places on the board before a unit is picked.</summary>
	public float[] MapCandidateWeights { get; set; } = Array.Empty<float>();
	/// <summary>Score the trainer recorded for this profile, so a better run can replace a worse one.</summary>
	public float FitnessScore { get; set; } = 0.0f;
	/// <summary>How many training epochs produced these weights.</summary>
	public int TrainedEpochs { get; set; } = 0;
	/// <summary>Free-form settings a genre provider or trainer needs and the profile schema does not name.</summary>
	public Dictionary<string, string> CustomParameters { get; set; } = new();

	/// <summary>Writes the profile as indented JSON, which keeps a saved profile readable and diffable.</summary>
	public string ToJson()
	{
		return JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
	}

	/// <summary>Reads a profile from JSON, falling back to a default profile when the text is empty.</summary>
	/// <param name="json">The profile document.</param>
	public static BotProfile FromJson(string json)
	{
		return JsonSerializer.Deserialize<BotProfile>(json) ?? new BotProfile();
	}

	/// <summary>Asks the genre provider for the default weights of a map, so a new profile starts from a playable bot.</summary>
	/// <param name="mapName">Map the profile is for.</param>
	/// <param name="genre">Genre provider that supplies the default weights.</param>
	public static BotProfile CreateDefault(string mapName = "GenericMap", string genre = "rts")
	{
		var provider = AiGenreRegistry.Get(genre);
		var profile = provider.CreateDefaultProfile(mapName);
		profile.Genre = genre;
		return profile;
	}
}