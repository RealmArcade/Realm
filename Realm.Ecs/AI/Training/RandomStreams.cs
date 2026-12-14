namespace Realm.Ecs.AI.Training;

/// <summary>
///     Turns one training seed into independent random streams. A self-play run seeds each bot, each candidate and each
///     episode from the same base seed, so two runs that start with the same seed replay the same match instead of drifting
///     apart on the first draw.
/// </summary>
public static class RandomStreams
{
	public const int DefaultSeed = 1;

	private const ulong GOLDEN_GAMMA = 0x9E3779B97F4A7C15UL;
	private const ulong MULTIPLIER_ONE = 0xBF58476D1CE4E5B9UL;
	private const ulong MULTIPLIER_TWO = 0x94D049BB133111EBUL;

	/// <summary>Answers the seed a run uses, so a zero seed does not collapse every stream into the same sequence.</summary>
	/// <param name="seed">The seed the caller asked for.</param>
	/// <returns>The seed itself, or the default seed when it is zero.</returns>
	public static int CreateBaseSeed(int seed)
	{
		return seed != 0 ? seed : DefaultSeed;
	}

	/// <summary>
	///     Derives a stream from a base seed and a salt, so every bot, candidate and episode draws from its own sequence and
	///     the same pair always produces the same stream.
	/// </summary>
	/// <param name="baseSeed">The seed the run started with.</param>
	/// <param name="salt">What the stream is for, such as one bot's index.</param>
	/// <returns>A random stream that repeats for the same seed and salt.</returns>
	public static SeededRandom Derive(int baseSeed, int salt)
	{
		ulong value = (ulong)(uint)baseSeed + GOLDEN_GAMMA * (ulong)(uint)(salt + 1);
		value = (value ^ (value >> 30)) * MULTIPLIER_ONE;
		value = (value ^ (value >> 27)) * MULTIPLIER_TWO;
		value ^= value >> 31;
		return new SeededRandom(unchecked((int)value));
	}
}
