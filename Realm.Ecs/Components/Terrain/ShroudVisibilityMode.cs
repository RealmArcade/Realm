namespace Realm.Ecs.Components.Terrain;

/// <summary>
/// Selects how unseen terrain is hidden: None disables the shroud entirely, Partial keeps every explored place remembered and hides only what nobody is watching, and Full keeps only the ground a player has explored.
/// </summary>
public enum ShroudVisibilityMode : byte
{
	/// <summary>Every player sees the whole map, so the shroud is never drawn.</summary>
	None = 0,

	/// <summary>A player keeps every place it has explored and only loses sight of what it no longer watches.</summary>
	Partial = 1,

	/// <summary>A player keeps only the ground its units watch now, so explored ground fades to hidden again.</summary>
	Full = 2
}
