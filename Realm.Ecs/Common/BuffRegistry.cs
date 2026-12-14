using Realm.Ecs.Components.Stats;

namespace Realm.Ecs.Common;

/// <summary>
///     The stat modifiers each buff applies, by buff identifier, so a buff an ability or an item names is one lookup away
///     from the modifiers the stat pipeline adds while it lasts.
/// </summary>
public static class BuffRegistry
{
	/// <summary>The modifiers of the buffs the engine ships with, keyed by buff identifier.</summary>
	public static readonly Dictionary<string, List<StatModifier>> BuffModifiers = new()
	{
		{
			"morale_boost", new List<StatModifier>
			{
				new StatModifier(new StatId("Armor"), ModifierType.Flat, 2f),
				new StatModifier(new StatId("Attack"), ModifierType.Flat, 5f),
				new StatModifier(new StatId("MovementSpeed"), ModifierType.Percentage, 0.2f)
			}
		},
		{
			"melee_charge", new List<StatModifier>
			{
				new StatModifier(new StatId("MovementSpeed"), ModifierType.Percentage, 0.5f),
				new StatModifier(new StatId("Attack"), ModifierType.Flat, 10f)
			}
		}
	};

	/// <summary>Registers the modifiers of a buff, replacing any modifiers already registered under that identifier.</summary>
	/// <param name="buffId">The buff identifier the modifiers are registered under.</param>
	/// <param name="modifiers">The modifiers the buff applies while it lasts.</param>
	public static void RegisterBuff(string buffId, IEnumerable<StatModifier> modifiers)
	{
		BuffModifiers[buffId] = new List<StatModifier>(modifiers);
	}
}