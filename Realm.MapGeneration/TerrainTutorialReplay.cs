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

	public string ReplayKind { get; set; } = "terrain_tutorial";

	public string StartMapFolder { get; set; } = string.Empty;

	public long Timestamp { get; set; }

	public TerrainTutorialCameraState? Camera { get; set; }

	public TerrainTutorialEditorState? EditorState { get; set; }

	public double EstimatedVideoSeconds { get; set; }

	public double EstimatedScheduleSeconds { get; set; }

	public double EstimatedCursorGlideSeconds { get; set; }

	public double EstimatedUxPointerSeconds { get; set; }

	public double EstimatedCameraPanSeconds { get; set; }

	public double EstimatedCameraZoomSeconds { get; set; }

	public double EstimatedCameraRotationSeconds { get; set; }

	public int PlannedUxAdjustmentCount { get; set; }

	public int PlannedHotkeyAdjustmentCount { get; set; }

	public List<TerrainTutorialEvent> Events { get; set; } = new();
}

public class TerrainTutorialEvent
{
	public string Kind { get; set; } = "patch";

	public double Time { get; set; }

	public string Tool { get; set; } = string.Empty;

	public string PseudoTool { get; set; } = string.Empty;

	public string ToolConfigHash { get; set; } = string.Empty;

	public string AdjustmentRoute { get; set; } = string.Empty;

	public string AdjustmentField { get; set; } = string.Empty;

	public string HotkeyLabel { get; set; } = string.Empty;

	public string Module { get; set; } = string.Empty;

	public string UxControlName { get; set; } = string.Empty;

	public string UxAction { get; set; } = string.Empty;

	public int UxIndex { get; set; }

	public float UxValue { get; set; }

	public string DragPhase { get; set; } = string.Empty;

	public int SwatchIndex { get; set; }

	public int GroundSwatchIndex { get; set; } = -1;

	public int CliffSwatchIndex { get; set; }

	public int WaterProfileIndex { get; set; } = -1;

	public float WaterHeight { get; set; } = 0.9f;

	public string PaintChannel { get; set; } = "Both";

	public string PropTemplate { get; set; } = string.Empty;

	public float PropRotation { get; set; }

	public float PropScale { get; set; } = 1f;

	public float BrushRadius { get; set; } = 4f;

	public float BrushStrength { get; set; } = 1f;

	public int Ticks { get; set; } = 1;

	public bool Square { get; set; } = true;

	public bool BlockMode { get; set; }

	public bool HeightFillRaises { get; set; } = true;

	public float BlockLevelHeight { get; set; } = 3f;

	public float ExactHeight { get; set; }

	public float WorldX { get; set; }

	public float WorldY { get; set; }

	public float WorldZ { get; set; }

	public float CameraYaw { get; set; }

	public float CameraRotationDuration { get; set; }

	public float CameraPivotX { get; set; }

	public float CameraPivotY { get; set; }

	public float CameraPivotZ { get; set; }

	public int SelectionMinX { get; set; }

	public int SelectionMinZ { get; set; }

	public int SelectionMaxX { get; set; }

	public int SelectionMaxZ { get; set; }

	public int PasteStartX { get; set; }

	public int PasteStartZ { get; set; }

	public string PasteLayers { get; set; } = string.Empty;

	public float PasteRotation { get; set; }

	public string PasteReflection { get; set; } = string.Empty;

	public int PathingMask { get; set; }

	public bool PathingAdd { get; set; }

	public TerrainTutorialCameraState? Camera { get; set; }

	public TerrainTutorialToolConfig? Config { get; set; }

	public ulong PlacementRandomState { get; set; }

	public float CachedPlacementRandomRotation { get; set; }

	public float CachedPlacementRandomScale { get; set; } = 1f;

	public bool HasCachedPlacementRandom { get; set; }

	public TerrainTutorialPatch? Patch { get; set; }

	public TerrainTutorialPropPlacement? Prop { get; set; }

	public TerrainTutorialInputEvent? Input { get; set; }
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

	public TerrainTutorialPropPlacement[]? Props { get; set; }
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

public class TerrainTutorialInputEvent
{
	public string Kind { get; set; } = string.Empty;

	public float PositionX { get; set; }

	public float PositionY { get; set; }

	public float GlobalPositionX { get; set; }

	public float GlobalPositionY { get; set; }

	public float RelativeX { get; set; }

	public float RelativeY { get; set; }

	public int ButtonIndex { get; set; }

	public int ButtonMask { get; set; }

	public bool Pressed { get; set; }

	public bool Canceled { get; set; }

	public bool DoubleClick { get; set; }

	public float Factor { get; set; } = 1f;

	public float Pressure { get; set; }

	public long Keycode { get; set; }

	public long PhysicalKeycode { get; set; }

	public long KeyLabel { get; set; }

	public long Unicode { get; set; }

	public bool Echo { get; set; }

	public bool ShiftPressed { get; set; }

	public bool CtrlPressed { get; set; }

	public bool AltPressed { get; set; }

	public bool MetaPressed { get; set; }
}

public class TerrainTutorialCameraState
{
	public float PositionX { get; set; }

	public float PositionY { get; set; }

	public float PositionZ { get; set; }

	public bool IsFreeCamera { get; set; }

	public float TargetHeight { get; set; }

	public float CurrentHeight { get; set; }

	public float TargetYaw { get; set; }

	public float CurrentYaw { get; set; }

	public float TargetPitch { get; set; }

	public float CurrentPitch { get; set; }

	public bool IsTopDown { get; set; }

	public float YawSwing { get; set; }

	public float PitchSwing { get; set; }
}

public class TerrainTutorialEditorState
{
	public string ActiveTool { get; set; } = string.Empty;

	public string ActivePlaceId { get; set; } = string.Empty;

	public float BrushRadius { get; set; } = 2f;

	public float BrushStrength { get; set; } = 0.5f;

	public bool BrushIsSquare { get; set; } = true;

	public bool BlockMode { get; set; }

	public float BlockLevelHeight { get; set; } = 3f;

	public float ExactHeight { get; set; }

	public int WaterProfileIndex { get; set; }

	public float WaterHeight { get; set; } = 0.9f;

	public int GroundSwatchIndex { get; set; }

	public int CliffSwatchIndex { get; set; }

	public string PaintChannel { get; set; } = "Both";

	public float PropRotation { get; set; }

	public float PropScale { get; set; } = 1f;

	public int MouseMode { get; set; }

	public string ToolConfigHash { get; set; } = string.Empty;

	public TerrainTutorialToolConfig Config { get; set; } = new();
}
