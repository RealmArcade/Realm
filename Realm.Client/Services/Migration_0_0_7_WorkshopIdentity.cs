using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Realm.Shared;
using Realm.Shared.Metadata;

namespace Realm.Client.Services;

/// <summary>
///     Moves a map from the portal's idea of a dependency to Steam's idea of an identity. The unused
///     <c>Dependencies</c> list is removed, because reuse is vendored into the map when it is authored and nothing
///     resolves another map at load time, and the map states the engine generation its data belongs to so a lobby can
///     tell a newer game's map apart from one this build still upgrades. An ability's retired <c>AutoCast.RequiresEnemyTarget</c>
///     flag becomes the <c>AutoCast.TargetRule</c> that replaced it, read from what the ability itself states: one that
///     needs an enemy picks the nearest enemy, one that needs none but reaches allies picks the most wounded ally, and
///     one that reaches neither casts on its caster.
/// </summary>
public class Migration_0_0_7_WorkshopIdentity : IMapMigration
{
	public string FromVersion => "v0.0.6";
	public string ToVersion => "v0.0.7";
	public string Description => "Drop the dead dependency list, state the map's engine generation and the ability auto cast target rule";

	public MigrationResult Up(string mapDirectory, IProgress<MigrationProgressUpdate>? progress = null)
	{
		try
		{
			string metadataPath = Path.Combine(mapDirectory, "metadata.json");
			if (!File.Exists(metadataPath))
			{
				return new MigrationResult { Success = true, FromVersion = FromVersion, ToVersion = ToVersion };
			}

			progress?.Report(new MigrationProgressUpdate(Description, 1, 1, "Rewriting the map's identity..."));
			JsonObject metadataRoot = JsonNode.Parse(File.ReadAllText(metadataPath))?.AsObject() ?? new JsonObject();

			metadataRoot.Remove("Dependencies");
			metadataRoot["EngineGeneration"] = RealmVersion.EngineGeneration;
			metadataRoot["GameBuildNumber"] = ToVersion;
			int convertedAbilities = ConvertAbilityAutoCastTargets(metadataRoot);
			MapJsonFormatter.SaveFormattedJson(metadataPath, metadataRoot);

			GameLog.LogToConsole($"[Migration_0_0_7] The map no longer states dependencies and now declares engine generation {RealmVersion.EngineGeneration}. Converted {convertedAbilities} ability auto casts to a target rule.");
			return new MigrationResult { Success = true, FromVersion = FromVersion, ToVersion = ToVersion };
		}
		catch (Exception exception)
		{
			return new MigrationResult
			{
				Success = false,
				ErrorMessage = $"Migration 0.0.7 failed: {exception.Message}",
				FromVersion = FromVersion,
				ToVersion = ToVersion
			};
		}
	}

	private static int ConvertAbilityAutoCastTargets(JsonObject metadataRoot)
	{
		if (metadataRoot["Templates"] is not JsonObject templates) return 0;
		if (templates["Abilities"] is not JsonArray abilities) return 0;

		int converted = 0;

		for (int index = 0; index < abilities.Count; index++)
		{
			if (abilities[index] is not JsonObject ability) continue;
			if (ability["AutoCast"] is not JsonObject autoCast) continue;

			bool requiresEnemyTarget = ReadBool(autoCast, "RequiresEnemyTarget", true);
			if (!autoCast.Remove("RequiresEnemyTarget")) continue;

			if (autoCast["TargetRule"] == null)
			{
				autoCast["TargetRule"] = ResolveTargetRule(ability, requiresEnemyTarget);
			}

			converted++;
		}

		return converted;
	}

	private static string ResolveTargetRule(JsonObject ability, bool requiresEnemyTarget)
	{
		if (requiresEnemyTarget) return nameof(AutoCastTargetRule.NearestEnemy);

		bool reachesEnemy = false;
		bool reachesAlly = false;

		if (ability["Effects"] is JsonArray effects)
		{
			for (int index = 0; index < effects.Count; index++)
			{
				if (effects[index] is not JsonObject effect) continue;

				string targets = effect["Targets"]?.ToString() ?? string.Empty;
				reachesEnemy |= string.Equals(targets, "enemies", StringComparison.OrdinalIgnoreCase);
				reachesAlly |= string.Equals(targets, "allies", StringComparison.OrdinalIgnoreCase);
			}
		}

		if (reachesEnemy) return nameof(AutoCastTargetRule.NearestEnemy);
		if (reachesAlly) return nameof(AutoCastTargetRule.MostWoundedAlly);

		return nameof(AutoCastTargetRule.Self);
	}

	private static bool ReadBool(JsonObject obj, string key, bool fallback)
	{
		if (obj[key] is not JsonValue value) return fallback;
		if (value.TryGetValue(out bool parsed)) return parsed;

		return fallback;
	}

	public async Task<MigrationResult> UpAsync(string mapDirectory, IProgress<MigrationProgressUpdate>? progress = null)
	{
		return await Task.Run(() => Up(mapDirectory, progress));
	}
}
