namespace Realm.Ecs.Components.Movement;

/// <summary>
/// Specifies the locomotion medium traversed by a moving entity.
/// </summary>
[MapApiComponent]
public enum MovementType : byte
{
	/// <summary>Walks on ground the pathing map marks for ground movement, and cannot cross deep water.</summary>
	Ground = 0,

	/// <summary>Flies, so it crosses every cell the pathing map marks for flying movement and ignores the rest.</summary>
	Air = 1,

	/// <summary>Swims, so it travels on water the pathing map marks for shallow or deep water.</summary>
	Water = 2,

	/// <summary>
	///     Floats just above the surface it travels over, so it crosses water and ground alike but is still stopped by
	///     terrain a ground unit cannot climb.
	/// </summary>
	Hover = 3
}
