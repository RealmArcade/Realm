using System.Text.Json.Serialization;
using Realm.Shared.Serialization;

namespace Realm.Shared.Metadata;

[SchemaDescription("Which target an aimed ability accepts, which decides whether the unit under the cursor or the inventory slot under the cursor is marked as a valid target while the ability is armed.")]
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

	[JsonStringEnumMemberName("item")]
	[SchemaDescription("The ability accepts an occupied slot of the caster's inventory, which the player picks by clicking the slot after arming the ability.")]
	Item,
}
