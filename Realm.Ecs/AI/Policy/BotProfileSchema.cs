using Realm.Ecs.AI.Affordances;
using Realm.Ecs.AI.Genres;

namespace Realm.Ecs.AI.Policy;

/// <summary>
/// The named schemas a saved profile is checked against. A profile records the hash of the schema it trained on; a
/// mismatch is rejected with a reason instead of being played against different feature meanings, while a profile that
/// records no hash at all still loads through the positional adapter.
/// </summary>
public enum ProfileSchemaStatus
{
	Legacy,
	NamedWeights,
	Match,
	Mismatch
}

/// <summary>
/// The outcome of checking a profile against the runtime schema: the resolved weights (when usable), a precise reason,
/// and whether a fallback to the genre defaults is required.
/// </summary>
public readonly record struct ProfileSchemaValidation(ProfileSchemaStatus Status, float[]? Weights, string Reason, int UnknownNamedWeights)
{
	public bool Usable => Status != ProfileSchemaStatus.Mismatch && Weights != null;
}

public static class BotProfileSchema
{
	public static ProfileSchemaValidation Validate(BotProfile profile, FeatureSchema schema)
	{
		if (profile == null) throw new ArgumentNullException(nameof(profile));
		if (schema == null) throw new ArgumentNullException(nameof(schema));

		if (profile.NamedWeights != null && profile.NamedWeights.Count > 0)
		{
			var weights = new float[schema.Count];
			int resolved = 0;
			int unknown = 0;
			for (int index = 0; index < schema.Count; index++)
			{
				if (profile.NamedWeights.TryGetValue(schema.Features[index].Name, out float value))
				{
					weights[index] = value;
					resolved++;
				}
			}

			foreach (string name in profile.NamedWeights.Keys)
			{
				if (!schema.Contains(name)) unknown++;
			}

			if (resolved == 0)
			{
				return new ProfileSchemaValidation(ProfileSchemaStatus.Mismatch, null, $"the profile carries only named weights and none of them names a feature of schema {schema.Version} ({schema.Hash})", unknown);
			}

			string reason = unknown == 0
				? $"named weights resolved against schema {schema.Version} ({schema.Hash}), {resolved} of {schema.Count}"
				: $"named weights resolved {resolved} of {schema.Count} against schema {schema.Version} ({schema.Hash}); {unknown} name(s) are not in this schema and were ignored";
			return new ProfileSchemaValidation(ProfileSchemaStatus.NamedWeights, weights, reason, unknown);
		}

		float[]? positional = profile.Weights;
		if (positional == null || positional.Length == 0)
		{
			return new ProfileSchemaValidation(ProfileSchemaStatus.Mismatch, null, "the profile carries no weights at all", 0);
		}

		if (positional.Length != schema.Count)
		{
			return new ProfileSchemaValidation(ProfileSchemaStatus.Mismatch, null, $"the profile carries {positional.Length} weights but schema {schema.Version} ({schema.Hash}) names {schema.Count} features", 0);
		}

		string recordedHash = profile.FeatureSchemaHash ?? string.Empty;
		if (recordedHash.Length == 0)
		{
			return new ProfileSchemaValidation(ProfileSchemaStatus.Legacy, (float[])positional.Clone(), $"the profile records no schema hash, so its {positional.Length} weights were read positionally against {schema.Version} ({schema.Hash})", 0);
		}

		if (!string.Equals(recordedHash, schema.Hash, StringComparison.OrdinalIgnoreCase))
		{
			string version = string.IsNullOrWhiteSpace(profile.FeatureSchemaVersion) ? "an unrecorded version" : profile.FeatureSchemaVersion;
			return new ProfileSchemaValidation(ProfileSchemaStatus.Mismatch, null, $"the profile was trained on schema {version} ({recordedHash}) and this build scores {schema.Version} ({schema.Hash}); the weights cannot be aligned by name", 0);
		}

		return new ProfileSchemaValidation(ProfileSchemaStatus.Match, (float[])positional.Clone(), string.Empty, 0);
	}

	public static BotProfile Stamp(BotProfile profile, FeatureSchema schema)
	{
		if (profile == null || schema == null) return profile!;

		profile.FeatureSchemaHash = schema.Hash;
		profile.FeatureSchemaVersion = schema.Version;
		profile.NamedWeights = Describe(profile.Weights, schema);
		return profile;
	}

	public static Dictionary<string, float> Describe(float[]? weights, FeatureSchema schema)
	{
		var named = new Dictionary<string, float>(StringComparer.Ordinal);
		if (weights == null || schema == null) return named;

		int count = Math.Min(weights.Length, schema.Count);
		for (int index = 0; index < count; index++) named[schema.Features[index].Name] = weights[index];
		return named;
	}

	public static FeatureSchema Resolve(IAiGenreProvider provider)
	{
		if (provider == null) return FeatureSchemaCatalog.Rts;
		return FeatureSchemaCatalog.ForGenre(provider.GenreName, provider.FeatureNames);
	}
}
