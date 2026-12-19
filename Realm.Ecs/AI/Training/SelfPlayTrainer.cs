using Realm.Ecs.AI.Genres;
using Realm.Ecs.AI.Policy;
using Realm.Ecs.AI.Simulation;

namespace Realm.Ecs.AI.Training;

/// <summary>
///     Trains a bot's decision weights by playing generations of candidates against each other, mutating the fittest and keeping
///     a short pool of past champions as opponents. A run is reproducible from its seed, and the champion is validated on seeds
///     it never trained on, so the profile that comes out is not one that only wins its own matches.
/// </summary>
public class SelfPlayTrainer
{
	public const int ValidationSeedSalt = 900001;
	public const int MinimumValidationCandidates = 48;

	private readonly HashSet<int> _playedSeeds = new();

	/// <summary>The best fitness of every generation of the last run, in the order the generations were played.</summary>
	public List<float> GenerationBestFitness { get; } = new();

	/// <summary>Every match seed the last run played, so a reported result can be replayed exactly.</summary>
	public IReadOnlyCollection<int> PlayedSeeds => _playedSeeds;

	/// <summary>The fitness the champion reached on the validation seeds, which the returned profile records.</summary>
	public float ValidationFitness { get; private set; }

	/// <summary>Which generation's champion won validation, or -1 before a run validates one.</summary>
	public int ChampionGeneration { get; private set; } = -1;

	/// <summary>
	///     Trains by self-play: every generation is scored against a pool of earlier champions, and the fittest genome seeds the
	///     next one. The run is reproducible for the same seed, and the returned profile carries the champion's weights.
	/// </summary>
	/// <param name="mapName">The map the profile is trained for, which names it.</param>
	/// <param name="generations">How many generations to play.</param>
	/// <param name="populationSize">How many candidate genomes each generation holds.</param>
	/// <param name="matchesPerEvaluation">How many matches one candidate plays before it is scored.</param>
	/// <param name="winConditionEvaluator">The rule that decides a match, or null for the genre's own.</param>
	/// <param name="customInitializer">A genre's own setup for a headless match, or null for the standard one.</param>
	/// <param name="maxTicks">How many simulation ticks a match may run before it is scored as a draw.</param>
	/// <param name="genreProvider">The genre whose features are trained, or null for the standard RTS genre.</param>
	/// <param name="seed">The seed the run draws every match seed from, or zero for the default.</param>
	/// <param name="gameBuildNumber">The build that trained the profile, recorded as provenance.</param>
	/// <returns>The trained bot profile.</returns>
	public BotProfile TrainSelfPlay(
		string mapName,
		int generations = 5,
		int populationSize = 8,
		int matchesPerEvaluation = 4,
		WinConditionEvaluator? winConditionEvaluator = null,
		MapSimulationInitializer? customInitializer = null,
		int maxTicks = 400,
		IAiGenreProvider? genreProvider = null,
		int seed = 0,
		string gameBuildNumber = "")
	{
		var provider = genreProvider ?? new StandardRtsGenreProvider();
		GenerationBestFitness.Clear();
		int baseSeed = RandomStreams.CreateBaseSeed(seed);
		var population = InitializePopulation(populationSize, provider.FeatureCount, RandomStreams.Derive(baseSeed, 0));

		var historicalPool = new List<float[]> { population[0] };

		float[] bestGenome = population[0];
		float maxFitness = float.MinValue;

		for (int gen = 0; gen < generations; gen++)
		{
			var fitnessScores = EvaluatePopulation(
				population,
				historicalPool,
				matchesPerEvaluation,
				provider.GenreName,
				maxTicks,
				winConditionEvaluator,
				customInitializer,
				baseSeed,
				gen
			);

			UpdateBestGenome(population, fitnessScores, ref bestGenome, ref maxFitness);
			GenerationBestFitness.Add(maxFitness);
			UpdateHistoricalPool(historicalPool, bestGenome);
			population = CreateNextGeneration(populationSize, population, bestGenome, RandomStreams.Derive(baseSeed, gen + 100000));
		}

		return CreateBotProfile(mapName, provider.GenreName, bestGenome, maxFitness, generations, gameBuildNumber);
	}

	/// <summary>
	///     Trains against a caller's own evaluator instead of headless self-play, which a map uses to score candidates with its
	///     own simulation. Every generation champion is kept, and the one that wins on the validation seeds is returned.
	/// </summary>
	/// <param name="mapName">The map the profile is trained for, which names it.</param>
	/// <param name="generations">How many generations to play.</param>
	/// <param name="populationSize">How many candidate genomes each generation holds.</param>
	/// <param name="matchesPerEvaluation">How many matches one candidate plays before it is scored.</param>
	/// <param name="featureCount">How many of the genome's weights are decision features.</param>
	/// <param name="mapCandidateFeatureCount">How many further weights score the map's own candidate actions.</param>
	/// <param name="genreName">The genre the profile is recorded as.</param>
	/// <param name="evaluateCandidate">Scores one candidate genome on one seed.</param>
	/// <param name="seed">The seed the run draws every evaluation seed from, or zero for the default.</param>
	/// <param name="gameBuildNumber">The build that trained the profile, recorded as provenance.</param>
	/// <param name="initialWeights">Weights to start from, or null to start from a random population.</param>
	/// <param name="generationReported">Receives each generation's best fitness as the run advances, or null for no progress.</param>
	/// <param name="maxParallelEvaluations">How many candidates may be scored at once.</param>
	/// <returns>The champion profile, selected on validation seeds.</returns>
	public BotProfile TrainAgainstEvaluator(
		string mapName,
		int generations,
		int populationSize,
		int matchesPerEvaluation,
		int featureCount,
		int mapCandidateFeatureCount,
		string genreName,
		Func<float[], int, float> evaluateCandidate,
		int seed = 0,
		string gameBuildNumber = "",
		float[]? initialWeights = null,
		Action<int, float>? generationReported = null,
		int maxParallelEvaluations = 1,
		Action<int>? generationStarting = null)
	{
		int baseSeed = RandomStreams.CreateBaseSeed(seed);
		GenerationBestFitness.Clear();
		ValidationFitness = 0.0f;
		ChampionGeneration = -1;
		_playedSeeds.Clear();
		var population = InitializePopulation(populationSize, featureCount + mapCandidateFeatureCount, RandomStreams.Derive(baseSeed, 0), initialWeights);
		var generationChampions = new List<float[]>();

		float[] champion = (float[])population[0].Clone();

		for (int generation = 0; generation < generations; generation++)
		{
			generationStarting?.Invoke(generation);
			var fitnessScores = new float[population.Count];
			int[] evaluationSeeds = DeriveEvaluationSeeds(baseSeed, generation, matchesPerEvaluation);
			foreach (int evaluationSeed in evaluationSeeds) _playedSeeds.Add(evaluationSeed);
			Parallel.For(
				0,
				population.Count,
				new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, maxParallelEvaluations) },
				candidateIndex =>
				{
					float totalScore = 0.0f;
					for (int matchIndex = 0; matchIndex < evaluationSeeds.Length; matchIndex++)
					{
						totalScore += evaluateCandidate(population[candidateIndex], evaluationSeeds[matchIndex]);
					}

					fitnessScores[candidateIndex] = totalScore / evaluationSeeds.Length;
				});

			int bestIndex = IndexOfBestCandidate(fitnessScores);
			champion = (float[])population[bestIndex].Clone();
			generationChampions.Add(champion);
			GenerationBestFitness.Add(fitnessScores[bestIndex]);
			generationReported?.Invoke(generation, fitnessScores[bestIndex]);
			population = CreateNextGeneration(populationSize, population, champion, RandomStreams.Derive(baseSeed, generation + 100000));
		}

		int[] validationSeeds = DeriveValidationSeeds(baseSeed, Math.Max(matchesPerEvaluation, MinimumValidationCandidates));
		foreach (int validationSeed in validationSeeds) _playedSeeds.Add(validationSeed);
		champion = SelectHistoricalChampion(
			generationChampions,
			evaluateCandidate,
			validationSeeds,
			maxParallelEvaluations);
		return CreateBotProfile(mapName, genreName, champion, ValidationFitness, generations, gameBuildNumber, featureCount);
	}

	private float[] SelectHistoricalChampion(
		List<float[]> generationChampions,
		Func<float[], int, float> evaluateChampion,
		int[] validationSeeds,
		int maxParallelEvaluations)
	{
		var validationFitness = new float[generationChampions.Count];
		Parallel.For(
			0,
			generationChampions.Count,
			new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, maxParallelEvaluations) },
			championIndex => validationFitness[championIndex] = ValidateChampion(
				generationChampions[championIndex], evaluateChampion, validationSeeds));

		int bestIndex = IndexOfBestCandidate(validationFitness);
		ValidationFitness = validationFitness[bestIndex];
		ChampionGeneration = bestIndex;
		return (float[])generationChampions[bestIndex].Clone();
	}

	private static float ValidateChampion(float[] champion, Func<float[], int, float> evaluateChampion, int[] validationSeeds)
	{
		float totalScore = 0.0f;
		for (int candidateIndex = 0; candidateIndex < validationSeeds.Length; candidateIndex++)
		{
			totalScore += evaluateChampion(champion, validationSeeds[candidateIndex]);
		}

		return totalScore / validationSeeds.Length;
	}

	private static int[] DeriveValidationSeeds(int baseSeed, int candidateCount)
	{
		var seeds = new int[candidateCount];
		SeededRandom random = RandomStreams.Derive(baseSeed, ValidationSeedSalt);
		for (int candidateIndex = 0; candidateIndex < seeds.Length; candidateIndex++)
		{
			seeds[candidateIndex] = random.Next(1, int.MaxValue);
		}

		return seeds;
	}

	private static int IndexOfBestCandidate(float[] fitnessScores)
	{
		int bestIndex = 0;
		for (int candidateIndex = 1; candidateIndex < fitnessScores.Length; candidateIndex++)
		{
			if (fitnessScores[candidateIndex] > fitnessScores[bestIndex]) bestIndex = candidateIndex;
		}

		return bestIndex;
	}

	private static List<float[]> InitializePopulation(int populationSize, int featureCount, SeededRandom random, float[]? initialWeights = null)
	{
		bool startFromPrior = initialWeights != null && initialWeights.Length == featureCount;
		var population = new List<float[]>();
		for (int i = 0; i < populationSize; i++)
		{
			var weights = new float[featureCount];
			for (int f = 0; f < featureCount; f++)
			{
				if (!startFromPrior)
				{
					weights[f] = (float)(random.NextDouble() * 2.0 - 1.0);
					continue;
				}

				float jitter = i == 0 ? 0.0f : (float)(random.NextDouble() * 0.5 - 0.25);
				weights[f] = Math.Clamp(initialWeights![f] + jitter, -2.0f, 2.0f);
			}

			population.Add(weights);
		}

		return population;
	}

	private static float[] EvaluatePopulation(
		List<float[]> population,
		List<float[]> historicalPool,
		int matchesPerEvaluation,
		string genreName,
		int maxTicks,
		WinConditionEvaluator? winConditionEvaluator,
		MapSimulationInitializer? customInitializer,
		int baseSeed,
		int generation)
	{
		var fitnessScores = new float[population.Count];
		Parallel.For(0, population.Count, popIdx =>
		{
			SeededRandom random = RandomStreams.Derive(baseSeed, generation * 1000 + popIdx + 1);
			fitnessScores[popIdx] = EvaluateCandidate(
				population[popIdx],
				historicalPool,
				matchesPerEvaluation,
				genreName,
				maxTicks,
				winConditionEvaluator,
				customInitializer,
				random
			);
		});
		return fitnessScores;
	}

	private static float EvaluateCandidate(
		float[] candidate,
		List<float[]> historicalPool,
		int matchesPerEvaluation,
		string genreName,
		int maxTicks,
		WinConditionEvaluator? winConditionEvaluator,
		MapSimulationInitializer? customInitializer,
		SeededRandom random)
	{
		float totalScore = 0.0f;
		for (int m = 0; m < matchesPerEvaluation; m++)
		{
			float[] opponent = GetRandomOpponent(historicalPool, random);
			totalScore += RunMatchAndGetScore(
				candidate, opponent, genreName, maxTicks, winConditionEvaluator, customInitializer, random);
		}

		return totalScore / matchesPerEvaluation;
	}

	private static float[] GetRandomOpponent(List<float[]> historicalPool, SeededRandom random)
	{
		lock (historicalPool)
		{
			return historicalPool[random.Next(historicalPool.Count)];
		}
	}

	private static float RunMatchAndGetScore(
		float[] candidate,
		float[] opponent,
		string genreName,
		int maxTicks,
		WinConditionEvaluator? winConditionEvaluator,
		MapSimulationInitializer? customInitializer,
		SeededRandom random)
	{
		var matchProvider = AiGenreRegistry.Get(genreName);
		var runner = new HeadlessSimulationRunner(matchProvider, random);
		var result = runner.RunMatch(
			candidate,
			opponent,
			maxTicks: maxTicks,
			winConditionEvaluator: winConditionEvaluator,
			customInitializer: customInitializer,
			p0Temperature: 0.05f,
			p1Temperature: 0.05f,
			genreProvider: matchProvider
		);

		if (result.WinnerPlayerIndex == 0) return 1.0f;
		if (result.WinnerPlayerIndex == -1) return 0.5f;
		return 0.0f;
	}

	private static int[] DeriveEvaluationSeeds(int baseSeed, int generation, int matchesPerEvaluation)
	{
		var seeds = new int[matchesPerEvaluation];
		SeededRandom random = RandomStreams.Derive(baseSeed, generation * 100000 + 7);
		for (int matchIndex = 0; matchIndex < seeds.Length; matchIndex++)
		{
			seeds[matchIndex] = random.Next(1, int.MaxValue);
		}

		return seeds;
	}

	private static void UpdateBestGenome(List<float[]> population, float[] fitnessScores, ref float[] bestGenome, ref float maxFitness)
	{
		for (int i = 0; i < population.Count; i++)
		{
			if (fitnessScores[i] > maxFitness)
			{
				maxFitness = fitnessScores[i];
				bestGenome = (float[])population[i].Clone();
			}
		}
	}

	private static void UpdateHistoricalPool(List<float[]> historicalPool, float[] bestGenome)
	{
		lock (historicalPool)
		{
			historicalPool.Add((float[])bestGenome.Clone());
			if (historicalPool.Count > 10)
			{
				historicalPool.RemoveAt(0);
			}
		}
	}

	private static List<float[]> CreateNextGeneration(int populationSize, List<float[]> currentPopulation, float[] bestGenome, SeededRandom random)
	{
		var newPopulation = new List<float[]>
		{
			(float[])bestGenome.Clone()
		};

		while (newPopulation.Count < populationSize)
		{
			float[] parent = currentPopulation[random.Next(populationSize)];
			float[] child = MutateGenome(parent, random);
			newPopulation.Add(child);
		}

		return newPopulation;
	}

	private static BotProfile CreateBotProfile(string mapName, string genreName, float[] bestGenome, float maxFitness, int trainedEpochs, string gameBuildNumber, int featureCount = 0)
	{
		var profile = new BotProfile
		{
			SchemaVersion = "1.0.0",
			MapName = mapName,
			Genre = genreName,
			ProfileId = $"{mapName}_AutoTrained",
			Author = "SelfPlayTrainer",
			DecisionIntervalSeconds = 1.0f,
			AggressionMultiplier = 1.0f,
			ActionTemperature = 0.05f,
			Weights = featureCount > 0 && featureCount < bestGenome.Length ? bestGenome[..featureCount] : bestGenome,
			MapCandidateWeights = featureCount > 0 && featureCount < bestGenome.Length ? bestGenome[featureCount..] : Array.Empty<float>(),
			FitnessScore = maxFitness,
			TrainedEpochs = trainedEpochs
		};

		if (gameBuildNumber.Length > 0) profile.GameBuildNumber = gameBuildNumber;
		return profile;
	}

	private static float[] MutateGenome(float[] parent, SeededRandom random)
	{
		var child = new float[parent.Length];
		for (int i = 0; i < parent.Length; i++)
		{
			float mutation = (float)(random.NextDouble() * 0.4 - 0.2);
			child[i] = Math.Clamp(parent[i] + mutation, -2.0f, 2.0f);
		}

		return child;
	}
}
