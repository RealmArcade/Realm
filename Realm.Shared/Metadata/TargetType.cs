using System.Text.Json.Serialization;
using Realm.Shared.Serialization;

namespace Realm.Shared.Metadata;

/// <summary>
///     Which units an aimed ability accepts as its target. The screen colours the unit under the cursor by this while the
///     ability is armed, so a player reads whether the click will land before making it.
/// </summary>
[SchemaDescription("Which units an aimed ability accepts as its target, which decides whether the unit under the cursor is marked as a valid target while the ability is armed.")]
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TargetType
{
	[JsonStringEnumMemberName("none")]
	[SchemaDescription("The ability aims at open ground and accepts no unit, which is the default for a spell that lands where it is cast.")]
	None,

	[JsonStringEnumMemberName("ally")]
	[SchemaDescription("The ability accepts a unit or building on the caster's own side, such as the tower a swap moves.")]
	Ally,

	[JsonStringEnumMemberName("enemy")]
	[SchemaDescription("The ability accepts a unit or building on the opposing side.")]
	Enemy,

	[JsonStringEnumMemberName("any")]
	[SchemaDescription("The ability accepts any unit or building on the board, whichever side it is on.")]
	Any,
}
