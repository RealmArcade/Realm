using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Ecs.Components.Terrain;
using Realm.Shared.Terrain;

namespace Realm.Client.UI.MapEditor;

[GlobalClass]
public partial class MapRefactorDialog : FloatingDialogBase
{
	public MapRefactorDialog() { }

	private HSlider _sldHeightScale = null!;
	private Label _lblHeightScale = null!;
	private HSlider _sldSmooth = null!;
	private HSlider _sldDespeckle = null!;
	private HSlider _sldSharpen = null!;
	private HSlider _sldWarp = null!;
	private HSlider _sldTerrace = null!;
	private HSlider _sldErode = null!;
	private HSlider _sldSlopeGain = null!;
	private HSlider _sldTilt = null!;
	private HSlider _sldRadial = null!;
	private HSlider _sldEdgeFalloff = null!;
	private HSlider _sldFillBasins = null!;
	private HSlider _sldDrainShallow = null!;
	private HSlider _sldDespeckleCoast = null!;
	private HSlider _sldQuantize = null!;
	private HSlider _sldSoftenSplats = null!;
	private HSlider _sldBreakUpPlanes = null!;
	private CheckBox _chkResetTextures = null!;
	private CheckBox _chkRepaintBySlope = null!;
	private CheckBox _chkRebuildPathing = null!;
	private Label _lblLayers = null!;

	private readonly List<(HSlider Slider, float Neutral)> _filterSliders = new();

	private int _selectionMinimumX;
	private int _selectionMinimumZ;
	private int _selectionMaximumX;
	private int _selectionMaximumZ;
	private bool _hasSelection;

	private TerrainCell[,]? _snapshotCells;
	private TerrainSplatWeights[,]? _snapshotGround;
	private TerrainSplatWeights[,]? _snapshotCliff;
	private int[,]? _snapshotPathing;
	private bool _suppressLiveUpdate;

	public MapRefactorDialog(MapEditorHUD hud) : base(hud, TranslationServer.Translate("MAP FILTERS"), new Vector2(520, 660))
	{
		BuildUI();
	}

	private void BuildUI()
	{
		var contentVBox = CreateScrollBody(470);
		contentVBox.AddThemeConstantOverride("separation", 8);
		contentVBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;

		var lblInfo = new Label();
		lblInfo.Name = "LblInfo_Label";
		lblInfo.Text = TranslationServer.Translate("Every filter previews on the selected area as you change it, and the enabled filters stack in a fixed order. Cancel puts the selection back, Apply keeps the preview as one undo step.");
		lblInfo.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		lblInfo.CustomMinimumSize = new Vector2(440, 0);
		lblInfo.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		lblInfo.AddThemeFontSizeOverride("font_size", 11);
		lblInfo.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		contentVBox.AddChild(lblInfo);

		_lblLayers = new Label();
		_lblLayers.Name = "LblLayers_Label";
		_lblLayers.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblLayers.CustomMinimumSize = new Vector2(440, 0);
		_lblLayers.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_lblLayers.AddThemeFontSizeOverride("font_size", 11);
		_lblLayers.AddThemeColorOverride("font_color", new Color(0.55f, 0.8f, 1.0f));
		contentVBox.AddChild(_lblLayers);

		BuildHeightSection(contentVBox);
		BuildWaterSection(contentVBox);
		BuildTextureSection(contentVBox);
		BuildPathingSection(contentVBox);

		CancelButton.Text = TranslationServer.Translate("CANCEL");
		ApplyButton.Text = TranslationServer.Translate("APPLY");
	}

	private void BuildHeightSection(VBoxContainer contentVBox)
	{
		AddSectionHeader(contentVBox, "⛰ " + TranslationServer.Translate("HEIGHTMAP"), new Color(0.55f, 0.8f, 1.0f));

		(_sldHeightScale, _lblHeightScale) = AddSlider(contentVBox, TranslationServer.Translate("Scale height"), 0.25f, 4f, 0.05f, 1f, _ => ApplyLiveFilters(), "0.00'x'", 120f);
		_sldHeightScale.TooltipText = TranslationServer.Translate("Rescale the height difference between the lowest and the highest terrain point by this multiplier, leaving the lowest point where it is; 1.00x leaves the terrain unchanged");
		_filterSliders.Add((_sldHeightScale, 1f));

		_sldSmooth = AddFilterSlider(contentVBox, TranslationServer.Translate("Smooth"), 0f, 1f, 0.05f, "0.00",
			TranslationServer.Translate("Average each terrain corner with its neighbours; softens stair-steps and brush ridges"));

		_sldDespeckle = AddFilterSlider(contentVBox, TranslationServer.Translate("Despeckle"), 0f, 1f, 0.05f, "0.00",
			TranslationServer.Translate("Replace each terrain corner with the median of its neighbours; removes single-tile spikes and pits"));

		_sldSharpen = AddFilterSlider(contentVBox, TranslationServer.Translate("Sharpen"), 0f, 1f, 0.05f, "0.00",
			TranslationServer.Translate("Accentuate height differences at edges; brings back definition after smoothing"));

		_sldWarp = AddFilterSlider(contentVBox, TranslationServer.Translate("Warp"), 0f, 4f, 0.1f, "0.0",
			TranslationServer.Translate("Displace the whole heightmap by smooth noise, in tiles; breaks up straight ridges and grid-aligned shapes"));

		_sldTerrace = AddFilterSlider(contentVBox, TranslationServer.Translate("Terrace"), 0f, 40f, 1f, "0",
			TranslationServer.Translate("Snap heights to this many even steps across the height range; makes stepped plateaus, 0 leaves heights alone"));

		_sldErode = AddFilterSlider(contentVBox, TranslationServer.Translate("Erode"), 0f, 1f, 0.05f, "0.00",
			TranslationServer.Translate("Thermal erosion: moves material off slopes steeper than the talus angle, softening peaks into scree"));

		_sldSlopeGain = AddFilterSlider(contentVBox, TranslationServer.Translate("Slope gain"), -1f, 1f, 0.05f, "0.00",
			TranslationServer.Translate("Raise or lower gentle ground relative to steep ground; accentuates plateaus and valleys without touching cliffs"));

		_sldTilt = AddFilterSlider(contentVBox, TranslationServer.Translate("Tilt"), -1f, 1f, 0.05f, "0.00",
			TranslationServer.Translate("Add a straight slope across the map from west to east; negative values tilt the other way"));

		_sldRadial = AddFilterSlider(contentVBox, TranslationServer.Translate("Radial bend"), -1f, 1f, 0.05f, "0.00",
			TranslationServer.Translate("Bend the heightmap into a dome (positive) or a bowl (negative) around the map centre"));

		_sldEdgeFalloff = AddFilterSlider(contentVBox, TranslationServer.Translate("Edge falloff"), 0f, 1f, 0.05f, "0.00",
			TranslationServer.Translate("Sink the outer part of the map toward its lowest point, turning the result into an island; good before adding water"));
	}

	private void BuildWaterSection(VBoxContainer contentVBox)
	{
		AddSectionHeader(contentVBox, "🌊 " + TranslationServer.Translate("WATER"), new Color(0.4f, 0.7f, 1.0f));

		_sldFillBasins = AddFilterSlider(contentVBox, TranslationServer.Translate("Fill basins"), 0f, 1f, 0.05f, "0.00",
			TranslationServer.Translate("Fill enclosed depressions with water up to this fraction of the height range, leaving ground that drains to the map edge dry"));

		_sldDrainShallow = AddFilterSlider(contentVBox, TranslationServer.Translate("Drain shallow water"), 0f, 1f, 0.05f, "0.00",
			TranslationServer.Translate("Remove shallow water that sits closer to the ground than this fraction of a tier; clears puddles and wet specks"));

		_sldDespeckleCoast = AddFilterSlider(contentVBox, TranslationServer.Translate("Despeckle coast"), 0f, 4f, 1f, "0",
			TranslationServer.Translate("Majority-filter the water mask so single tiles of water or land along a shoreline merge with their neighbours"));
	}

	private void BuildTextureSection(VBoxContainer contentVBox)
	{
		AddSectionHeader(contentVBox, "🎨 " + TranslationServer.Translate("TEXTURES"), new Color(0.85f, 0.75f, 0.4f));

		_chkResetTextures = AddCheckBox(
			contentVBox,
			TranslationServer.Translate("Reset textures by height"),
			false,
			_ => ApplyLiveFilters(),
			TranslationServer.Translate("Paint every distinct height step with the next ground texture and the next cliff texture in turn"));
		_chkResetTextures.TooltipText = TranslationServer.Translate("Give each distinct height step its own pair of ground and cliff textures, wrapping around once the swatches run out");

		_sldQuantize = AddFilterSlider(contentVBox, TranslationServer.Translate("Quantize"), 0f, 16f, 1f, "0",
			TranslationServer.Translate("Repaint each terrain plane with its most common texture within this radius; 0 leaves textures alone"));

		_chkRepaintBySlope = AddCheckBox(
			contentVBox,
			TranslationServer.Translate("Repaint by slope"),
			false,
			_ => ApplyLiveFilters(),
			TranslationServer.Translate("Pick the ground texture for each terrain vertex from the swatch list by how steep the ground is there"));
		_chkRepaintBySlope.TooltipText = TranslationServer.Translate("Flat ground takes the first swatch and steeper ground later swatches, with the next swatch used on cliff faces");

		_sldSoftenSplats = AddFilterSlider(contentVBox, TranslationServer.Translate("Soften splat boundaries"), 0f, 1f, 0.05f, "0.00",
			TranslationServer.Translate("Mix each terrain vertex with the textures around it; removes hard texture seams and single-tile speckles"));

		_sldBreakUpPlanes = AddFilterSlider(contentVBox, TranslationServer.Translate("Break up flat planes"), 0f, 1f, 0.05f, "0.00",
			TranslationServer.Translate("Scatter neighbouring swatches across perfectly flat ground so large plateaus stop reading as one colour"));
	}

	private void BuildPathingSection(VBoxContainer contentVBox)
	{
		AddSectionHeader(contentVBox, "🧭 " + TranslationServer.Translate("PATHING"), new Color(0.4f, 0.85f, 0.5f));

		_chkRebuildPathing = AddCheckBox(
			contentVBox,
			TranslationServer.Translate("Rebuild pathing and clear buildable on slopes"),
			false,
			_ => ApplyLiveFilters(),
			TranslationServer.Translate("Rewrite every pathing tile from the terrain's water state, and drop buildable from tiles steeper than a fixed cliff threshold"));
		_chkRebuildPathing.TooltipText = TranslationServer.Translate("Water tiles become shallow or deep water, land tiles become ground and flying, and slopes too steep to stand on lose buildable");
	}

	private HSlider AddFilterSlider(VBoxContainer parent, string label, float min, float max, float step, string format, string tooltip)
	{
		HSlider slider = AddSlider(parent, label, min, max, step, 0f, _ => ApplyLiveFilters(), format, 130f).Slider;
		slider.TooltipText = tooltip;
		_filterSliders.Add((slider, 0f));
		return slider;
	}

	public override void OpenDialog()
	{
		var terrain = GameContext.Host?.GroundTerrain;
		if (terrain?.SplatMap == null || !CaptureSnapshot(terrain))
		{
			Hud?.ShowFeedback(TranslationServer.Translate("The editor has no terrain to filter."));
			return;
		}

		if (!TryCaptureSelection(terrain))
		{
			Hud?.ShowFeedback(TranslationServer.Translate("Select an area first; the map filters only change the selected area."));
			return;
		}

		_suppressLiveUpdate = true;

		foreach (var (slider, neutral) in _filterSliders)
		{
			slider.Value = neutral;
		}

		_lblHeightScale.Text = 1f.ToString("0.00'x'", CultureInfo.InvariantCulture);
		_chkResetTextures.ButtonPressed = false;
		_chkRepaintBySlope.ButtonPressed = false;
		_chkRebuildPathing.ButtonPressed = false;

		_suppressLiveUpdate = false;

		_lblLayers.Text = BuildLayerSummary();

		Hud?.SetEditorOverlaySuppression(true);
		base.OpenDialog();
	}

	public override void CloseDialog()
	{
		Hud?.SetEditorOverlaySuppression(false);
		base.CloseDialog();
	}

	private bool TryCaptureSelection(RuntimeTerrain terrain)
	{
		var interaction = GameContext.EditorService?.Interaction;
		if (interaction?.SelectionStart == null || interaction.SelectionEnd == null)
		{
			_hasSelection = false;
			return false;
		}

		var (minimumX, minimumZ, maximumX, maximumZ) = interaction.GetSelectionBounds();
		_selectionMinimumX = Math.Clamp(minimumX, 0, terrain.Width - 1);
		_selectionMinimumZ = Math.Clamp(minimumZ, 0, terrain.Depth - 1);
		_selectionMaximumX = Math.Clamp(maximumX, _selectionMinimumX, terrain.Width - 1);
		_selectionMaximumZ = Math.Clamp(maximumZ, _selectionMinimumZ, terrain.Depth - 1);
		_hasSelection = true;
		return true;
	}

	private static string BuildLayerSummary()
	{
		var tools = GameContext.EditorService.Tools;
		var layerNames = new List<string>();
		if (tools.PasteHeights) layerNames.Add(TranslationServer.Translate("HeightMap"));
		if (tools.PasteWater) layerNames.Add(TranslationServer.Translate("Water"));
		if (tools.PasteTextures) layerNames.Add(TranslationServer.Translate("Textures"));
		if (tools.PastePathing) layerNames.Add(TranslationServer.Translate("Pathing"));
		if (tools.PasteEntities) layerNames.Add(TranslationServer.Translate("Objects"));

		if (layerNames.Count == 0)
		{
			return TranslationServer.Translate("No layer is enabled in Paste Options, so the filters will not change anything.");
		}

		return string.Format(TranslationServer.Translate("Affected layers, from Paste Options: {0}"), string.Join(", ", layerNames));
	}

	protected override void OnCancel()
	{
		var host = GameContext.Host;
		var terrain = host?.GroundTerrain;
		if (host == null || terrain == null) return;

		RestoreSnapshot(terrain);
		RefreshTerrain(host, terrain);
	}

	protected override void OnApply()
	{
		var host = GameContext.Host;
		var terrain = host?.GroundTerrain;
		if (host == null || terrain?.SplatMap == null || _snapshotCells == null || _snapshotGround == null) return;

		var afterCells = (TerrainCell[,])terrain.Cells.Clone();
		var afterGround = (TerrainSplatWeights[,])terrain.SplatMap.Clone();
		var afterCliff = terrain.CliffSplatMap is { } cliff ? (TerrainSplatWeights[,])cliff.Clone() : null;
		var afterPathing = terrain.PathingCodes is { } pathing ? (int[,])pathing.Clone() : null;

		EditorHistoryManager.RecordAction(new TerrainModifyAction(
			_snapshotCells,
			afterCells,
			_snapshotGround,
			afterGround,
			beforePathing: _snapshotPathing,
			afterPathing: afterPathing,
			beforeCliffSplatMap: _snapshotCliff,
			afterCliffSplatMap: afterCliff));

		host.EditorHasUnsavedChanges = true;
		Hud?.ShowFeedback(TranslationServer.Translate("Map filters applied."));
	}

	private void ApplyLiveFilters()
	{
		if (_suppressLiveUpdate) return;

		var host = GameContext.Host;
		var terrain = host?.GroundTerrain;
		if (host == null || terrain?.SplatMap == null || _snapshotCells == null || _snapshotGround == null || !_hasSelection) return;

		RestoreSnapshot(terrain);

		TerrainMapRefactor.ApplyToSelection(
			terrain.Cells,
			terrain.SplatMap,
			terrain.CliffSplatMap,
			terrain.PathingCodes,
			_selectionMinimumX,
			_selectionMinimumZ,
			_selectionMaximumX,
			_selectionMaximumZ,
			BuildFilters(),
			ResolveSwatchOrder(),
			host.ActiveWaterProfileIndex);

		RefreshTerrain(host, terrain);
	}

	private TerrainMapFilters BuildFilters()
	{
		return new TerrainMapFilters
		{
			Layers = ResolveLayers(),
			HeightScale = (float)_sldHeightScale.Value,
			Smooth = (float)_sldSmooth.Value,
			Despeckle = (float)_sldDespeckle.Value,
			Sharpen = (float)_sldSharpen.Value,
			Warp = (float)_sldWarp.Value,
			TerraceSteps = (int)MathF.Round((float)_sldTerrace.Value),
			Erosion = (float)_sldErode.Value,
			SlopeGain = (float)_sldSlopeGain.Value,
			Tilt = (float)_sldTilt.Value,
			Radial = (float)_sldRadial.Value,
			EdgeFalloff = (float)_sldEdgeFalloff.Value,
			FillBasins = (float)_sldFillBasins.Value,
			DrainShallow = (float)_sldDrainShallow.Value,
			DespeckleCoast = (int)MathF.Round((float)_sldDespeckleCoast.Value),
			ResetTexturesByHeight = _chkResetTextures.ButtonPressed,
			QuantizeRadius = (int)MathF.Round((float)_sldQuantize.Value),
			RepaintBySlope = _chkRepaintBySlope.ButtonPressed,
			SoftenSplats = (float)_sldSoftenSplats.Value,
			BreakUpPlanes = (float)_sldBreakUpPlanes.Value,
			RebuildPathing = _chkRebuildPathing.ButtonPressed
		};
	}

	private bool CaptureSnapshot(RuntimeTerrain terrain)
	{
		if (terrain.SplatMap == null) return false;

		_snapshotCells = (TerrainCell[,])terrain.Cells.Clone();
		_snapshotGround = (TerrainSplatWeights[,])terrain.SplatMap.Clone();
		_snapshotCliff = terrain.CliffSplatMap is { } cliff ? (TerrainSplatWeights[,])cliff.Clone() : null;
		_snapshotPathing = terrain.PathingCodes is { } pathing ? (int[,])pathing.Clone() : null;

		return true;
	}

	private void RestoreSnapshot(RuntimeTerrain terrain)
	{
		if (_snapshotCells == null || _snapshotGround == null) return;

		CopyInto(_snapshotCells, terrain.Cells);
		CopyInto(_snapshotGround, terrain.SplatMap);

		if (_snapshotCliff != null && terrain.CliffSplatMap != null)
		{
			CopyInto(_snapshotCliff, terrain.CliffSplatMap);
		}

		if (_snapshotPathing != null && terrain.PathingCodes != null)
		{
			CopyInto(_snapshotPathing, terrain.PathingCodes);
		}
	}

	private static void CopyInto<T>(T[,] source, T[,] target)
	{
		int width = Math.Min(source.GetLength(0), target.GetLength(0));
		int depth = Math.Min(source.GetLength(1), target.GetLength(1));

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				target[x, z] = source[x, z];
			}
		}
	}

	private static TerrainMapLayers ResolveLayers()
	{
		var tools = GameContext.EditorService.Tools;
		TerrainMapLayers layers = TerrainMapLayers.None;
		if (tools.PasteHeights) layers |= TerrainMapLayers.Heights;
		if (tools.PasteWater) layers |= TerrainMapLayers.Water;
		if (tools.PasteTextures) layers |= TerrainMapLayers.Textures;
		if (tools.PastePathing) layers |= TerrainMapLayers.Pathing;
		return layers;
	}

	private void RefreshTerrain(GameHost host, RuntimeTerrain terrain)
	{
		var tools = GameContext.EditorService.Tools;
		bool heights = tools.PasteHeights;
		bool water = tools.PasteWater;

		if (tools.PasteEntities)
		{
			host.AlignAllEntitiesToTerrainExternal();
		}

		var affectedRegion = new Rect2I(
			_selectionMinimumX - 2,
			_selectionMinimumZ - 2,
			_selectionMaximumX - _selectionMinimumX + 5,
			_selectionMaximumZ - _selectionMinimumZ + 5);

		terrain.UpdateMeshAndPhysics(heights, false, (Rect2I?)affectedRegion, heights || water);

		host.RefreshHighlightMeshesForTerrainChange();

		if (_chkRebuildPathing != null && _chkRebuildPathing.ButtonPressed && tools.PastePathing)
		{
			host.UpdatePathingOverlay();
		}
	}

	private static IReadOnlyList<int> ResolveSwatchOrder()
	{
		var swatchOrder = new List<int>();
		List<string> displayNames = GameContext.EditorService.Swatches.DisplayNames;

		for (int index = 0; index < displayNames.Count; index++)
		{
			string name = displayNames[index] ?? string.Empty;
			if (name.EndsWith("(Empty)", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}

			swatchOrder.Add(index);
		}

		return swatchOrder;
	}
}
