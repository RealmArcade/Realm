namespace Realm.Ecs.Components.Terrain;

/// <summary>
///     The pathing code a terrain cell carries when a map authored nothing for it, derived from the cell's water
///     state. The client's editor and the authoritative process both derive codes here so a cell that was never
///     painted is traversable identically in both.
/// </summary>
public static class TerrainPathing
{
	/// <summary>The code a shallow water cell gets: shallow units and flying units cross it, nothing builds on it.</summary>
	public static readonly int DefaultPathingCode_ShallowWater = (int)TerrainPathingFlags.ShallowWater | (int)TerrainPathingFlags.Flying;

	/// <summary>The code a deep water cell gets: deep water units and flying units cross it, nothing builds on it.</summary>
	public static readonly int DefaultPathingCode_DeepWater = (int)TerrainPathingFlags.DeepWater | (int)TerrainPathingFlags.Flying;

	/// <summary>The code a dry cell gets: ground units cross it, flying units cross it, and a structure may be built on it.</summary>
	public static readonly int DefaultPathingCode_Ground = (int)TerrainPathingFlags.Ground | (int)TerrainPathingFlags.Buildable | (int)TerrainPathingFlags.Flying;

	/// <summary>The code an automatically classified land cell gets, which is open to ground, flying and building.</summary>
	public static readonly int AutomaticPathingCode_Land = (int)TerrainPathingFlags.Ground | (int)TerrainPathingFlags.Buildable | (int)TerrainPathingFlags.Flying;

	/// <summary>The code an automatically classified water cell gets, which both water movement types and flying cross.</summary>
	public static readonly int AutomaticPathingCode_Water = (int)TerrainPathingFlags.ShallowWater | (int)TerrainPathingFlags.DeepWater | (int)TerrainPathingFlags.Flying;

	/// <summary>Gives the code a cell gets when its water state decided it automatically.</summary>
	/// <param name="isWater">Whether the cell holds any water.</param>
	/// <returns>The land code for a dry cell and the water code for a wet one.</returns>
	public static int AutomaticPathingCode(bool isWater)
	{
		return isWater ? AutomaticPathingCode_Water : AutomaticPathingCode_Land;
	}

	/// <summary>Gives the code a cell gets when its water type decided it automatically.</summary>
	/// <param name="waterMode">The water type the cell holds.</param>
	/// <returns>The land code for a dry cell and the water code for a wet one.</returns>
	public static int AutomaticPathingCode(WaterType waterMode)
	{
		return AutomaticPathingCode(waterMode != WaterType.None);
	}

	/// <summary>
	///     Gives the code a cell gets for each water type, where shallow and deep water differ, so a map that authors no
	///     pathing still lets each water type through to the movement that can cross it.
	/// </summary>
	/// <param name="waterMode">The water type the cell holds.</param>
	/// <returns>The default pathing code for that water type.</returns>
	public static int DefaultPathingCodeByWaterType(WaterType waterMode)
	{
		return waterMode switch
		{
			WaterType.Shallow => DefaultPathingCode_ShallowWater,
			WaterType.Deep => DefaultPathingCode_DeepWater,
			_ => DefaultPathingCode_Ground
		};
	}
}
