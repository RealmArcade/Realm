namespace Realm.MapGeneration;

public static class MapReplayToolNames
{
	public const string TexturePaint = "texture_paint";
	public const string TextureFloodFill = "texture_flood_fill";
	public const string TerrainHeight = "terrain_height";
	public const string TerrainHeightFloodFill = "terrain_height_flood_fill";
	public const string WaterFloodFill = "water_flood_fill";
	public const string TerrainRaise = "terrain_raise";
	public const string TerrainLower = "terrain_lower";
	public const string PlaceProp = "place_prop";
	public const string PathingPaint = "pathing_paint";

	public static readonly string[] QuantizedIntermediateTools =
	{
		TexturePaint,
		TextureFloodFill,
		TerrainHeight,
		TerrainHeightFloodFill,
		WaterFloodFill
	};

	public static readonly string[] All =
	{
		TexturePaint,
		TextureFloodFill,
		TerrainHeight,
		TerrainHeightFloodFill,
		WaterFloodFill,
		TerrainRaise,
		TerrainLower,
		PlaceProp,
		PathingPaint
	};
}
