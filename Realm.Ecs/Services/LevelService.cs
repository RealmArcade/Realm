using System;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Stats;

namespace Realm.Ecs.Services;

/// <summary>
/// Attribute gain per level, independent of where the authored curve came from.
/// </summary>
public readonly record struct LevelGrowth(
	float Strength,
	float Agility,
	float Vitality,
	float Intelligence,
	float Wisdom,
	float Fortune,
	float BountyMultiplier)
{
	/// <summary>The growth that raises nothing, for a template whose levels change no attribute.</summary>
	public static readonly LevelGrowth None = new(0f, 0f, 0f, 0f, 0f, 0f, 0f);

	/// <summary>Whether this growth raises no attribute at all, so nothing needs to be applied.</summary>
	public bool IsZero => Strength == 0f && Agility == 0f && Vitality == 0f
		&& Intelligence == 0f && Wisdom == 0f && Fortune == 0f && BountyMultiplier == 0f;
}

/// <summary>
/// Turns a unit's level into attribute growth through the shared modifier pipeline, so level
/// scaling composes with items, upgrades and buffs instead of bypassing them. A level may also
/// raise the bounty the unit pays, which is how a monster's worth follows its level.
/// </summary>
public static class LevelService
{
	public const string ModifierSourcePrefix = "level:";

	/// <summary>
	/// The experience a unit needs to reach the level after <paramref name="level"/>, given the template's
	/// first-level requirement and the percentage each level raises it by. The first level-up costs the authored
	/// requirement, and every later one costs the previous level's requirement raised by the percentage.
	/// </summary>
	/// <param name="firstLevel">The experience the first level-up costs; zero means the unit never levels.</param>
	/// <param name="increasePercentPerLevel">The percentage each level's requirement grows by over the level before it.</param>
	/// <param name="level">The level whose next level-up requirement to return.</param>
	/// <returns>The experience needed to leave <paramref name="level"/>, or zero when the unit never levels.</returns>
	public static int XPRequiredForLevel(int firstLevel, float increasePercentPerLevel, int level)
	{
		if (firstLevel <= 0) return 0;
		if (level <= 1 || increasePercentPerLevel <= 0f) return firstLevel;

		double required = firstLevel * Math.Pow(1.0 + increasePercentPerLevel / 100.0, level - 1);
		if (double.IsNaN(required) || required >= int.MaxValue) return int.MaxValue;

		return Math.Max(1, (int)Math.Round(required, MidpointRounding.AwayFromZero));
	}

	/// <summary>
	/// Brings the unit's level modifiers up to the level it now holds. The modifiers the previous level added are removed
	/// first, so a unit that is levelled twice carries one set of growth rather than two.
	/// </summary>
	/// <param name="world">The world the unit lives in.</param>
	/// <param name="entity">The unit whose growth is applied.</param>
	/// <param name="level">The level the unit has reached.</param>
	/// <param name="growth">The growth one level adds to each attribute.</param>
	public static void Apply(EcsWorld world, Entity entity, int level, in LevelGrowth growth)
	{
		if (!world.IsAlive(entity)) return;

		bool hasState = world.Has<ModifierState>(entity);
		if (!hasState && (growth.IsZero || level <= 1)) return;

		if (!hasState)
		{
			world.Add(entity, new ModifierState(null));
		}

		ref var state = ref world.Get<ModifierState>(entity);
		RemoveLevelModifiers(ref state);

		int steps = Math.Max(0, level - 1);
		if (steps > 0)
		{
			Add(ref state, StatKeys.Strength, growth.Strength, steps);
			Add(ref state, StatKeys.Agility, growth.Agility, steps);
			Add(ref state, StatKeys.Vitality, growth.Vitality, steps);
			Add(ref state, StatKeys.Intelligence, growth.Intelligence, steps);
			Add(ref state, StatKeys.Wisdom, growth.Wisdom, steps);
			Add(ref state, StatKeys.Fortune, growth.Fortune, steps);
			Add(ref state, StatKeys.BountyMultiplier, growth.BountyMultiplier, steps);
		}

		AttributeStatCalculator.RecalculateEntityStats(world, entity);
	}

	private static void Add(ref ModifierState state, string statKey, float perLevel, int steps)
	{
		if (perLevel == 0f) return;

		state.Add(new StatModifier(
			new StatId(statKey),
			ModifierType.Flat,
			perLevel * steps,
			-1f,
			string.Empty,
			steps + 1,
			ModifierSourcePrefix + statKey));
	}

	private static void RemoveLevelModifiers(ref ModifierState state)
	{
		for (int i = state.Count - 1; i >= 0; i--)
		{
			if (state.Get(i).SourceUpgradeId.StartsWith(ModifierSourcePrefix, StringComparison.Ordinal))
			{
				state.RemoveAt(i);
			}
		}
	}
}
