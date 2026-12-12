using System.Text.Json.Serialization;
using Realm.Shared.Serialization;

namespace Realm.Shared.Metadata;

/// <summary>
///     How a player casts an ability: aimed at the world, fired without aiming, or never cast at all because it is part
///     of the unit's kit.
/// </summary>
[SchemaDescription("How a player casts an ability: aimed at the world, fired without aiming, or never cast at all because it is part of the unit's kit.")]
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AbilityType
{
	[JsonStringEnumMemberName("target_spell")]
	[SchemaDescription("The player picks a point or a target on the board and the ability lands there, which is what a cross-hair is for.")]
	TargetSpell,

	[JsonStringEnumMemberName("instant_spell")]
	[SchemaDescription("The ability fires from the caster the moment its card is pressed, so it never asks for a point or a target.")]
	InstantSpell,

	[JsonStringEnumMemberName("passive")]
	[SchemaDescription("The ability is part of the unit's kit without being castable: its card shows the icon and tooltip a player reads, and pressing it does nothing.")]
	Passive,
}
