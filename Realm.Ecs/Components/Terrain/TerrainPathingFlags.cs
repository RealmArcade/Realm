namespace Realm.Ecs.Components.Terrain;

/// <summary>
///     Bit flags describing how a terrain cell can be traversed or used.
///     Stored as raw <see cref="int"/> values in <see cref="TerrainState.PathingCodes"/>.
///     Keep the bit values in sync with the pathing overlay shader in <c>EditableTerrain</c>.
/// </summary>
[Flags]
public enum TerrainPathingFlags
{
	/// <summary>Nothing may enter the cell.</summary>
	None = 0,
	/// <summary>Shallow water may be crossed, which most ground units can do.</summary>
	ShallowWater = 1 << 0,
	/// <summary>Deep water may be crossed, which only swimming units can do.</summary>
	DeepWater = 1 << 1,
	/// <summary>Flying units may pass over the cell.</summary>
	Flying = 1 << 2,
	/// <summary>Ground units may walk over the cell.</summary>
	Ground = 1 << 3,
	/// <summary>A structure may be placed on the cell.</summary>
	Buildable = 1 << 5,
	/// <summary>Every movement and building rule is allowed, which is an open cell.</summary>
	All = 0xFF,
}