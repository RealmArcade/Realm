namespace Realm.MapAPI;

/// <summary>States the area a cast will land on, so a player can see where it is about to land before it does.</summary>
public enum CastTelegraphShape
{
	/// <summary>A band that starts at the caster and runs to the aim point: a skillshot, a dash or a line of fire.</summary>
	Line,

	/// <summary>A circle centred on the aim point: a blast, a field or a rain of something.</summary>
	Circle
}
