using System.Collections.Generic;

namespace Realm.MapGeneration;

public class TerrainTutorialReplay
{
	public int Version { get; set; } = 1;

	public string MapName { get; set; } = string.Empty;

	public int Width { get; set; }

	public int Depth { get; set; }

	public float QuadSize { get; set; } = 2f;

	public int Apm { get; set; } = 240;

	public List<TerrainTutorialEvent> Events { get; set; } = new();
}

public class TerrainTutorialEvent
{
	public string Kind { get; set; } = "patch";

	public double Time { get; set; }

	public string Tool { get; set; } = string.Empty;

	public int SwatchIndex { get; set; }

	public int CliffSwatchIndex { get; set; }

	public float BrushRadius { get; set; } = 4f;

	public float BrushStrength { get; set; } = 1f;

	public bool Square { get; set; } = true;

	public bool BlockMode { get; set; }

	public float BlockLevelHeight { get; set; } = 3f;

	public float ExactHeight { get; set; }

	public float WorldX { get; set; }

	public float WorldY { get; set; }

	public float WorldZ { get; set; }

	public TerrainTutorialPatch? Patch { get; set; }

	public TerrainTutorialPropPlacement? Prop { get; set; }
}

public class TerrainTutorialPatch
{
	public int CellX { get; set; }

	public int CellZ { get; set; }

	public int CellWidth { get; set; }

	public int CellDepth { get; set; }

	public float[]? VertexHeights { get; set; }

	public int[]? GroundMaterials { get; set; }

	public int[]? CliffMaterials { get; set; }

	public byte[]? WaterModes { get; set; }

	public byte[]? WaterProfiles { get; set; }

	public float[]? WaterSurfaceHeights { get; set; }

	public int[]? PathingCodes { get; set; }
}

public class TerrainTutorialPropPlacement
{
	public string TemplateId { get; set; } = string.Empty;

	public float X { get; set; }

	public float Y { get; set; }

	public float Z { get; set; }

	public float RotationY { get; set; }

	public float Scale { get; set; } = 1f;
}
