using System.Numerics;
using System.Text.Json;
using NUnit.Framework;
using Realm.Ecs;
using Realm.Ecs.AI;
using Realm.Ecs.AI.Affordances;
using Realm.Ecs.AI.Genres;
using Realm.Ecs.AI.Policy;
using Realm.Ecs.AI.Training;
using Realm.Ecs.Components.Combat;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Services;

namespace Realm.Ecs.Tests
{
	[TestFixture]
	public class AiDecisionSystemTests
	{
		private static FeatureSchema RtsSchema => FeatureSchemaCatalog.ForGenre("rts");

		[Test]
		public void FeatureSchema_HasStableHashAndRoundTripsNamedValues()
		{
			FeatureSchema first = FeatureSchemaCatalog.ForGenre("rts");
			FeatureSchema second = FeatureSchemaCatalog.ForGenre("rts");

			Assert.That(first.Hash, Is.EqualTo(second.Hash));
			Assert.That(first.Count, Is.EqualTo(8));
			Assert.That(FeatureSchemaCatalog.ForGenre("hero_arena").Hash, Is.Not.EqualTo(first.Hash));

			var named = new Dictionary<string, float>(StringComparer.Ordinal);
			for (int index = 0; index < first.Count; index++) named[first.Features[index].Name] = index * 0.1f;

			float[] vector = first.ToVector(named);
			Dictionary<string, float> described = first.Describe(vector);

			for (int index = 0; index < first.Count; index++)
			{
				Assert.That(vector[index], Is.EqualTo(index * 0.1f).Within(0.0001f));
				Assert.That(described[first.Features[index].Name], Is.EqualTo(index * 0.1f).Within(0.0001f));
			}
		}

		[Test]
		public void FeatureSchema_AdapterIsEquivalentToThePositionalVector()
		{
			FeatureSchema schema = RtsSchema;
			float[] positional = { 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.7f, 0.8f };

			var affordance = new GenericAffordance(Entity.Null, CommandIntent.Attack, Entity.Null, Vector3.Zero, "focus_low_hp", positional)
				.WithSchema(schema);

			for (int index = 0; index < schema.Count; index++)
			{
				string name = schema.Features[index].Name;
				Assert.That(affordance.Feature(name), Is.EqualTo(positional[index]).Within(0.00001f));
			}

			var valueModel = new LinearValueModel();
			var linearPolicy = new LinearUtilityPolicy();
			float[] weights = { 0.3f, -0.2f, 0.5f, 0.7f, 0.1f, -0.4f, 0.2f, 0.6f };

			Assert.That(valueModel.Score(affordance, weights, 1.0f), Is.EqualTo(linearPolicy.ComputeUtility(positional, weights)).Within(0.00001f));
			Assert.That(valueModel.Score(affordance, weights, 2.0f), Is.EqualTo(linearPolicy.ComputeUtility(positional, weights, 2.0f)).Within(0.00001f));
		}

		[Test]
		public void BotProfile_WithADifferentSchemaIsRejectedWithAPreciseReason()
		{
			FeatureSchema schema = RtsSchema;
			var profile = new BotProfile
			{
				Genre = "rts",
				FeatureSchemaHash = "deadbeef",
				FeatureSchemaVersion = "1.0.0-old",
				Weights = new float[8]
			};

			ProfileSchemaValidation validation = BotProfileSchema.Validate(profile, schema);

			Assert.That(validation.Status, Is.EqualTo(ProfileSchemaStatus.Mismatch));
			Assert.That(validation.Usable, Is.False);
			Assert.That(validation.Reason, Does.Contain("deadbeef"));
			Assert.That(validation.Reason, Does.Contain(schema.Hash));
		}

		[Test]
		public void BotProfile_LegacyProfileLoadsThroughTheAdapter()
		{
			var profile = new BotProfile { Genre = "rts", Weights = new float[8] };

			ProfileSchemaValidation validation = BotProfileSchema.Validate(profile, RtsSchema);

			Assert.That(validation.Status, Is.EqualTo(ProfileSchemaStatus.Legacy));
			Assert.That(validation.Usable, Is.True);
			Assert.That(validation.Weights!.Length, Is.EqualTo(8));
		}

		[Test]
		public void BotProfile_NamedWeightsResolveByNameRegardlessOfOrder()
		{
			FeatureSchema schema = RtsSchema;
			var profile = new BotProfile
			{
				Genre = "rts",
				NamedWeights = new Dictionary<string, float>(StringComparer.Ordinal)
				{
					["SynergyTag"] = 0.9f,
					["CostToBank"] = -0.8f,
					["NotAFeature"] = 5.0f
				}
			};

			ProfileSchemaValidation validation = BotProfileSchema.Validate(profile, schema);

			Assert.That(validation.Status, Is.EqualTo(ProfileSchemaStatus.NamedWeights));
			Assert.That(validation.Usable, Is.True);
			Assert.That(validation.UnknownNamedWeights, Is.EqualTo(1));
			Assert.That(validation.Weights![schema.IndexOf("SynergyTag")], Is.EqualTo(0.9f));
			Assert.That(validation.Weights[schema.IndexOf("CostToBank")], Is.EqualTo(-0.8f));
			Assert.That(validation.Weights[schema.IndexOf("TargetThreat")], Is.EqualTo(0.0f));
		}

		[Test]
		public void BotController_FallsBackToGenreDefaultsWhenTheProfileSchemaDoesNotMatch()
		{
			var provider = new StandardRtsGenreProvider();
			var controller = new BotController(1, null, provider);
			var profile = new BotProfile
			{
				Genre = "rts",
				FeatureSchemaHash = "00000000",
				FeatureSchemaVersion = "old",
				Weights = new float[8]
			};

			controller.LoadProfile(profile);

			Assert.That(controller.ProfileWeightsRejected, Is.True);
			Assert.That(controller.ProfileRejectionReason, Is.Not.Null.And.Not.Empty);
			Assert.That(controller.Weights, Is.EqualTo(provider.GetDefaultWeights()));
		}

		[Test]
		public void LinearPolicy_AndValueModel_ChooseTheSameCandidate()
		{
			var candidates = new List<GenericAffordance>();
			for (int index = 0; index < 12; index++)
			{
				float[] features = { 0.1f * index, 0.05f * index, 0.2f, 0.4f, 0.5f, 0.6f, 0.7f, 0.8f };
				candidates.Add(new GenericAffordance(Entity.Null, CommandIntent.Attack, Entity.Null, Vector3.Zero, $"candidate_{index}", features));
			}

			float[] weights = { 0.3f, -0.6f, 0.1f, 0.9f, 0.2f, 0.4f, -0.1f, 0.7f };
			var legacyPolicy = new LinearUtilityPolicy();
			var decisionPolicy = new LinearUtilityDecisionPolicy();
			var random = new SeededRandom(12345);

			GenericAffordance? legacyGreedy = legacyPolicy.SelectAction(candidates, weights, 0.0f, 0.0f, 1.0f, random);
			GenericAffordance? newGreedy = decisionPolicy.SelectAction(candidates, weights, 0.0f, 1.0f, new SeededRandom(12345));

			Assert.That(newGreedy!.Value.ActionId, Is.EqualTo(legacyGreedy!.Value.ActionId));

			GenericAffordance? legacySoftmax = legacyPolicy.SelectAction(candidates, weights, 0.0f, 0.5f, 1.0f, new SeededRandom(777));
			GenericAffordance? newSoftmax = decisionPolicy.SelectAction(candidates, weights, 0.5f, 1.0f, new SeededRandom(777));

			Assert.That(newSoftmax!.Value.ActionId, Is.EqualTo(legacySoftmax!.Value.ActionId));
		}

		[Test]
		public void EngineProvider_EnumeratesAndMasksCommandsFromEcsState()
		{
			using var world = new EcsWorld();
			CreatePlayer(world, 1, 5000);
			CreatePlayer(world, 2, 5000);

			Entity caster = world.Create(new Position(new Vector3(0f, 0f, 0f)), new UnitOwnerPlayer(1), new Health(100f, 100f));
			world.SetOrAdd(caster, new AbilityState(new[] { "ability/earth_element_draft", "ability/on_cooldown", "sun_priest_radiant_chorus" }));
			var cooldowns = new SpellCooldowns();
			cooldowns.Set("ability/on_cooldown", 4f, 5f);
			world.SetOrAdd(caster, cooldowns);

			Entity producer = world.Create(new Position(new Vector3(1f, 0f, 0f)), new UnitOwnerPlayer(1), new Health(500f, 500f));
			world.SetOrAdd(producer, new DefinitionId("building/barracks"));
			world.SetOrAdd(producer, new ProductionQueue());
			world.SetOrAdd(producer, new Building());

			Entity fighter = world.Create(new Position(new Vector3(2f, 0f, 0f)), new UnitOwnerPlayer(1), new Health(80f, 100f));
			world.SetOrAdd(fighter, new Attack(12f, 3f, 1f));
			world.SetOrAdd(fighter, new Movable());

			Entity enemy = world.Create(new Position(new Vector3(30f, 0f, 0f)), new UnitOwnerPlayer(2), new Health(70f, 100f));
			world.SetOrAdd(enemy, new Attack(9f, 2f, 1f));

			var rules = new MapRulesCatalog
			{
				BuildOptionsProvider = templateId => templateId == "building/barracks" ? new[] { "unit/grunt", "building/tower" } : null
			};

			var provider = new EngineCommandDecisionProvider(new AiCommandCatalogue(rules));
			var candidates = new List<GenericAffordance>();
			provider.Scan(world, 1, candidates);

			Assert.That(candidates, Is.Not.Empty);
			Assert.That(provider.LastCandidateCount, Is.LessThanOrEqualTo(EngineCommandDecisionProvider.MaximumCandidates));

			var casting = candidates.FindAll(candidate => candidate.Intent == CommandIntent.Cast);
			Assert.That(casting.Exists(candidate => candidate.GroupingKey == "ability/earth_element_draft"), Is.True);
			Assert.That(casting.Exists(candidate => candidate.GroupingKey == "ability/on_cooldown"), Is.False, "an ability on cooldown is masked out");

			// A bare ability id from AbilityState is keyed with the ability family prefix, so disabling 'ability/'
			// removes the engine's cast candidate as well as the genre's, while the action id stays the bare id the map
			// script expects to receive.
			GenericAffordance bare = casting.Find(candidate => candidate.ActionId == "sun_priest_radiant_chorus");
			Assert.That(bare.GroupingKey, Is.EqualTo("ability/sun_priest_radiant_chorus"));

			Assert.That(candidates.Exists(candidate => candidate.Intent == CommandIntent.Train && candidate.TemplateId == "unit/grunt"), Is.True);
			Assert.That(candidates.Exists(candidate => candidate.Intent == CommandIntent.Build && candidate.TemplateId == "building/tower"), Is.True);
			Assert.That(candidates.Exists(candidate => candidate.Intent == CommandIntent.Attack && candidate.TargetEntity == enemy), Is.True);
			Assert.That(candidates.Exists(candidate => candidate.GroupingKey == "engine/move"), Is.True);

			foreach (GenericAffordance candidate in candidates)
			{
				Assert.That(candidate.FeatureVector.Length, Is.EqualTo(FeatureSchemaCatalog.EngineDefaults.Count));
				Assert.That(candidate.GroupingKey, Is.Not.Null.And.Not.Empty);
			}

			foreach (GenericAffordance candidate in casting)
			{
				Assert.That(candidate.HasFeature("CooldownReady"), Is.True);
			}
		}

		[Test]
		public void EngineProvider_IsBoundedAndDropsTheTailInDeclaredOrder()
		{
			using var world = new EcsWorld();
			CreatePlayer(world, 1, 100);
			CreatePlayer(world, 2, 100);
			Entity enemy = world.Create(new Position(new Vector3(60f, 0f, 0f)), new UnitOwnerPlayer(2), new Health(100f, 100f));
			world.SetOrAdd(enemy, new Attack(5f, 1f, 1f));

			for (int index = 0; index < 12; index++)
			{
				Entity unit = world.Create(new Position(new Vector3(index, 0f, 0f)), new UnitOwnerPlayer(1), new Health(100f, 100f));
				world.SetOrAdd(unit, new Attack(5f, 1f, 1f));
				world.SetOrAdd(unit, new Movable());
				world.SetOrAdd(unit, new AbilityState(new[] { "ability/one", "ability/two", "ability/three" }));
			}

			var provider = new EngineCommandDecisionProvider(new AiCommandCatalogue(new MapRulesCatalog()));
			var candidates = new List<GenericAffordance>();
			provider.Scan(world, 1, candidates);

			Assert.That(candidates.Count, Is.EqualTo(EngineCommandDecisionProvider.MaximumCandidates));
			Assert.That(provider.LastPrunedCount, Is.GreaterThan(0));
			Assert.That(provider.ScanCount, Is.EqualTo(1));
			Assert.That(provider.TotalPruned, Is.EqualTo(provider.LastPrunedCount));
			Assert.That(provider.MeanCandidateCount, Is.EqualTo(provider.LastCandidateCount));
			Assert.That(provider.LastCandidateCount, Is.EqualTo(candidates.Count + provider.LastPrunedCount));
			Assert.That(provider.MaxScanMilliseconds, Is.GreaterThanOrEqualTo(provider.MeanScanMilliseconds));
		}

		[Test]
		public void EngineProvider_CoversEveryVerbTheCommandCardCanExpress()
		{
			Assert.That(AiCommandCatalogue.DescribeCardCommand(CommandIntent.Attack, "engine/attack", "attack", string.Empty, 3f, 0f).TargetKind, Is.EqualTo(AiTargetKind.Entity));
			Assert.That(AiCommandCatalogue.DescribeCardCommand(CommandIntent.MoveTo, "engine/move", "move", string.Empty, 0f, 0f).TargetKind, Is.EqualTo(AiTargetKind.Position));
			Assert.That(AiCommandCatalogue.DescribeCardCommand(CommandIntent.Cast, "ability/x", "cast", "ability/x", 8f, 10f).TargetKind, Is.EqualTo(AiTargetKind.Position));
			Assert.That(AiCommandCatalogue.DescribeCardCommand(CommandIntent.Train, "unit/x", "train", "unit/x", 0f, 50f).TargetKind, Is.EqualTo(AiTargetKind.None));
			Assert.That(AiCommandCatalogue.DescribeCardCommand(CommandIntent.Build, "building/x", "build", "building/x", 0f, 50f).TargetKind, Is.EqualTo(AiTargetKind.Position));

			Assert.That(AiCommandCatalogue.IsBuildingOption("building/tower"), Is.True);
			Assert.That(AiCommandCatalogue.IsBuildingOption("unit/grunt"), Is.False);
		}

		[Test]
		public void ArtifactReferenceScorer_LoadsWhatTheTrainerWrote()
		{
			FeatureSchema schema = RtsSchema;
			var profile = new BotProfile
			{
				Genre = "rts",
				MapName = "Chaos Arena",
				Weights = new[] { 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.7f, 0.8f }
			};
			BotProfileSchema.Stamp(profile, schema);

			string json = profile.ToJson();
			BotProfile reloaded = BotProfile.FromJson(json);
			ProfileSchemaValidation validation = BotProfileSchema.Validate(reloaded, schema);

			Assert.That(validation.Status, Is.EqualTo(ProfileSchemaStatus.NamedWeights));
			Assert.That(validation.Usable, Is.True);

			float[] fixture = { 1f, 0f, 1f, 0f, 1f, 0f, 1f, 0f };
			var affordance = new GenericAffordance(Entity.Null, CommandIntent.Cast, Entity.Null, Vector3.Zero, "fixture", fixture).WithSchema(schema);
			float expected = 0.1f + 0.3f + 0.5f + 0.7f;

			Assert.That(new LinearValueModel().Score(affordance, validation.Weights!, 1f), Is.EqualTo(expected).Within(0.00001f));
		}

		[Test]
		public void Artifact_CarriesNoTeacherHintOrTreeState()
		{
			var profile = new BotProfile { Genre = "rts", Weights = new float[8] };
			BotProfileSchema.Stamp(profile, RtsSchema);
			profile.CustomParameters["RewardShaping"] = "wins only";

			string json = profile.ToJson();
			using JsonDocument document = JsonDocument.Parse(json);
			JsonElement root = document.RootElement;

			Assert.That(root.TryGetProperty("Teacher", out _), Is.False);
			Assert.That(root.TryGetProperty("TeacherPayload", out _), Is.False);
			Assert.That(root.TryGetProperty("Hint", out _), Is.False);
			Assert.That(json, Does.Not.Contain("teacher").IgnoreCase);
			Assert.That(json, Does.Not.Contain("hint").IgnoreCase);
			Assert.That(json, Does.Not.Contain("decisiontree").IgnoreCase);

			var teacher = new TeacherDecisionPolicy("unit/", new LinearUtilityDecisionPolicy());
			Assert.That(teacher, Is.Not.Null);
		}

		[Test]
		public void TrainingReward_WinOnlyMatchesThePreviousScoreAndShapingIsSeparate()
		{
			var winOnly = new TrainingRewardShaping();
			var shaped = new TrainingRewardShaping { Enabled = true };

			var winner = new TrainingMatchMetrics(1, 1, 90000f, 40000f, 14, 9, 1500f, 1800f);
			var loser = new TrainingMatchMetrics(1, 2, 90000f, 40000f, 14, 9, 1500f, 1800f);

			Assert.That(winOnly.Score(winner), Is.EqualTo(1.0f));
			Assert.That(winOnly.Score(loser), Is.EqualTo(0.0f));
			Assert.That(shaped.Score(winner), Is.GreaterThan(0.5f));
			Assert.That(shaped.Score(winner), Is.Not.EqualTo(winOnly.Score(winner)));
			Assert.That(new TrainingRewardShaping().Score(new TrainingMatchMetrics(0, 1, 0f, 0f, 0, 0, 0f, 1800f)), Is.EqualTo(0.5f));
		}

		[Test]
		public void Curriculum_StartsShortAndEndsAtTheFullLength()
		{
			var curriculum = new TrainingCurriculum(4, 1800f);

			Assert.That(curriculum.SecondsForGeneration(0), Is.EqualTo(450f).Within(0.01f));
			Assert.That(curriculum.SecondsForGeneration(3), Is.EqualTo(1800f).Within(0.01f));
			for (int generation = 1; generation < curriculum.Generations; generation++)
			{
				Assert.That(curriculum.SecondsForGeneration(generation), Is.GreaterThan(curriculum.SecondsForGeneration(generation - 1)));
			}

			Assert.That(new TrainingCurriculum(1, 900f).SecondsForGeneration(0), Is.EqualTo(900f));
		}

		[Test]
		public void DecisionTelemetry_GroupsByStableKey()
		{
			var telemetry = new DecisionTelemetry();
			var cast = new GenericAffordance(Entity.Null, CommandIntent.Cast, Entity.Null, Vector3.Zero, "ability/x", new float[8])
				.WithGroupingKey("ability/x");
			var train = new GenericAffordance(Entity.Null, CommandIntent.Train, Entity.Null, Vector3.Zero, "train:x", new float[8])
				.WithGroupingKey("unit/x");

			telemetry.RecordScan(new List<GenericAffordance> { cast, train, cast }, 42);
			telemetry.RecordChosen(cast);

			IReadOnlyList<DecisionCount> snapshot = telemetry.Snapshot();
			Assert.That(snapshot.Count, Is.EqualTo(2));
			Assert.That(snapshot[0].GroupingKey, Is.EqualTo("ability/x"));
			Assert.That(snapshot[0].Opportunities, Is.EqualTo(2));
			Assert.That(snapshot[0].Chosen, Is.EqualTo(1));
			Assert.That(snapshot[1].Chosen, Is.EqualTo(0));
			Assert.That(telemetry.LastDecisionMicroseconds, Is.EqualTo(42));

			telemetry.Reset();
			Assert.That(telemetry.Snapshot(), Is.Empty);
		}

		private static Entity CreatePlayer(EcsWorld world, int playerIndex, int gold)
		{
			return world.Create(new Player(), new UnitOwnerPlayer(playerIndex), new PlayerResources(gold));
		}
	}
}
