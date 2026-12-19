namespace Realm.Ecs.AI.Affordances;

/// <summary>
/// The canonical named schemas every weights file is written against. A genre's schema is the named reading of the
/// positional vector its provider already produced, so a legacy profile keeps working through the adapter while a
/// new profile records the hash of exactly these names.
/// </summary>
public static class FeatureSchemaCatalog
{
	public const string Version = "2.0.0";
	public const string EngineGenreName = "engine";

	private static readonly FeatureSchema s_engine = new(Version, new FeatureDescriptor[]
	{
		new("HealthRatio", FeatureKind.Ratio, 0f, 1f),
		new("TargetThreat", FeatureKind.Ratio, 0f, 1f),
		new("RangeFactor", FeatureKind.Distance, 0f, 1f),
		new("CostToBank", FeatureKind.Cost, 0f, 1f),
		new("CooldownReady", FeatureKind.Boolean, 0f, 1f),
		new("ResourceReserve", FeatureKind.Ratio, 0f, 1f),
		new("TargetDistance", FeatureKind.Distance, 0f, 1f),
		new("GroupingPriority", FeatureKind.Ratio, 0f, 1f)
	});

	private static readonly FeatureSchema s_rts = BuildGenreSchema("rts", new[]
	{
		"CostToBank",
		"TargetThreat",
		"RangeFactor",
		"HealthRatio",
		"TempoEfficiency",
		"CooldownReady",
		"RetreatUrgency",
		"SynergyTag"
	});

	private static readonly FeatureSchema s_heroArena = BuildGenreSchema("hero_arena", new[]
	{
		"KillThreat",
		"SurvivalRisk",
		"ManaEfficiency",
		"LastHitPriority",
		"CrowdControlOpportunity",
		"ShopItemUrgency",
		"PowerupProximity",
		"FountainDistance"
	});

	private static readonly FeatureSchema s_towerDefense = BuildGenreSchema("tower_defense", new[]
	{
		"CostToBank",
		"CreepWaveThreat",
		"PositionStrategicValue",
		"DamagePerGoldEfficiency",
		"DamageTypeAffinity",
		"SlowSynergy",
		"CriticalLeakUrgency",
		"EconomyInterestThreshold"
	});

	private static readonly FeatureSchema s_tugOfWar = BuildGenreSchema("tug_of_war", new[]
	{
		"CostToBank",
		"LanePressureRatio",
		"CounterAdvantage",
		"IncomeEfficiency",
		"SpawnerCapacityRatio",
		"TechTierUrgency",
		"SpecialWaveReadiness",
		"EmergencyDefense"
	});

	private static readonly FeatureSchema s_autoBattler = BuildGenreSchema("auto_battler", new[]
	{
		"CostToBank",
		"SynergyTraitScore",
		"UpgradeProximity",
		"BoardPositioningBalance",
		"EconomyInterestThreshold",
		"ShopRerollVsLevelUtility",
		"HpPreservationUrgency",
		"ItemEquipSynergy"
	});

	private static readonly FeatureSchema s_custom = BuildGenreSchema("custom", new[]
	{
		"Feature0",
		"Feature1",
		"Feature2",
		"Feature3",
		"Feature4",
		"Feature5",
		"Feature6",
		"Feature7"
	});

	private static readonly Dictionary<string, FeatureSchema> s_byGenre = new(StringComparer.OrdinalIgnoreCase)
	{
		[EngineGenreName] = s_engine,
		["rts"] = s_rts,
		["melee"] = s_rts,
		["hero_arena"] = s_heroArena,
		["heroarena"] = s_heroArena,
		["moba"] = s_heroArena,
		["dota"] = s_heroArena,
		["footman_frenzy"] = s_heroArena,
		["footmanfrenzy"] = s_heroArena,
		["aos"] = s_heroArena,
		["tower_defense"] = s_towerDefense,
		["td"] = s_towerDefense,
		["tug_of_war"] = s_tugOfWar,
		["tugofwar"] = s_tugOfWar,
		["castle_fight"] = s_tugOfWar,
		["castlefight"] = s_tugOfWar,
		["desert_strike"] = s_tugOfWar,
		["desertstrike"] = s_tugOfWar,
		["nexus_wars"] = s_tugOfWar,
		["auto_battler"] = s_autoBattler,
		["autobattler"] = s_autoBattler,
		["custom"] = s_custom
	};

	private static readonly float[] s_engineDefaultWeights = { 0.5f, 0.7f, 0.3f, -0.6f, 0.9f, 0.4f, -0.3f, 0.2f };

	public static FeatureSchema EngineDefaults => s_engine;

	public static float[] EngineDefaultWeights()
	{
		return (float[])s_engineDefaultWeights.Clone();
	}

	public static FeatureSchema Rts => s_rts;

	public static FeatureSchema Custom => s_custom;

	public static FeatureSchema ForGenre(string? genreName)
	{
		if (!string.IsNullOrWhiteSpace(genreName) && s_byGenre.TryGetValue(genreName, out FeatureSchema? schema)) return schema;
		return s_rts;
	}

	public static FeatureSchema ForGenre(string? genreName, IReadOnlyList<string>? featureNames)
	{
		if (featureNames != null && featureNames.Count > 0)
		{
			FeatureSchema canonical = ForGenre(genreName);
			int sharedNames = 0;
			for (int index = 0; index < featureNames.Count && index < canonical.Count; index++)
			{
				if (string.Equals(featureNames[index], canonical.Features[index].Name, StringComparison.OrdinalIgnoreCase)) sharedNames++;
			}

			if (sharedNames != featureNames.Count || featureNames.Count != canonical.Count) return BuildGenreSchema(genreName ?? "custom", featureNames);
		}

		return ForGenre(genreName);
	}

	private static FeatureSchema BuildGenreSchema(string genreName, IReadOnlyList<string> names)
	{
		var features = new FeatureDescriptor[names.Count];
		for (int index = 0; index < names.Count; index++) features[index] = DescribeName(names[index]);
		return new FeatureSchema($"{Version}-{genreName}", features);
	}

	private static FeatureDescriptor DescribeName(string name)
	{
		if (name.StartsWith("Cost", StringComparison.OrdinalIgnoreCase)) return new FeatureDescriptor(name, FeatureKind.Cost, 0f, 1f);
		if (name.Contains("Distance", StringComparison.OrdinalIgnoreCase) || name.Contains("Proximity", StringComparison.OrdinalIgnoreCase)) return new FeatureDescriptor(name, FeatureKind.Distance, 0f, 1f);
		if (name.Contains("Ready", StringComparison.OrdinalIgnoreCase)) return new FeatureDescriptor(name, FeatureKind.Boolean, 0f, 1f);
		if (name.Contains("Ratio", StringComparison.OrdinalIgnoreCase)) return new FeatureDescriptor(name, FeatureKind.Ratio, 0f, 1f);
		return new FeatureDescriptor(name, FeatureKind.Continuous, 0f, 1f);
	}
}
