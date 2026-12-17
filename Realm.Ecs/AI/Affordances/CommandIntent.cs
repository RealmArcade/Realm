namespace Realm.Ecs.AI.Affordances;

/// <summary>
///     What an affordance asks a unit to do, so a decision policy ranks actions of one kind against another without
///     knowing which genre produced them.
/// </summary>
public enum CommandIntent
{
	/// <summary>Use, pick up or otherwise touch the target without moving to it first.</summary>
	Interact,

	/// <summary>Travel to a place.</summary>
	MoveTo,

	/// <summary>Attack a target.</summary>
	Attack,

	/// <summary>Cast an ability.</summary>
	Cast,

	/// <summary>Buy, sell or otherwise trade for a good.</summary>
	Transact,

	/// <summary>Train a unit, which a building does at its own position.</summary>
	Train,

	/// <summary>Build a structure at a place.</summary>
	Build,

	/// <summary>Choose from a set of offers, which is how a draft genre hands a player their choice.</summary>
	Draft
}