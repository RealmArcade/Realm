using System;
using System.Collections.Generic;

namespace Realm.MapGeneration;

public enum MapPseudoTool
{
	StampedHeightAdjustment,
	TextureBorderFloodStamp,
	ClipboardRegionStamp,
	ClipboardPropClusterStamp,
	HeightRampStroke,
	SmoothBlendPass,
	PlateauFlattenPass,
	PathingFloodStamp
}

public readonly record struct MapPseudoToolDefinition(
	MapPseudoTool Tool,
	string Name,
	string DisplayName,
	string Description,
	IReadOnlyList<string> RequiredMacroTools);

public static class MapPseudoToolCatalog
{
	public const string StampedHeightAdjustment = "stamped_height_adjustment";
	public const string TextureBorderFloodStamp = "texture_border_flood_stamp";
	public const string ClipboardRegionStamp = "clipboard_region_stamp";
	public const string ClipboardPropClusterStamp = "clipboard_prop_cluster_stamp";
	public const string HeightRampStroke = "height_ramp_stroke";
	public const string SmoothBlendPass = "smooth_blend_pass";
	public const string PlateauFlattenPass = "plateau_flatten_pass";
	public const string PathingFloodStamp = "pathing_flood_stamp";

	public static readonly IReadOnlyList<MapPseudoToolDefinition> Definitions = new[]
	{
		new MapPseudoToolDefinition(
			MapPseudoTool.StampedHeightAdjustment,
			StampedHeightAdjustment,
			"Stamped height adjustment",
			"Paints an isolating texture border, flood-fills the interior, then uses repeated height-fill clicks to raise or lower an arbitrary region.",
			new[]
			{
				MapReplayToolNames.TexturePaint,
				MapReplayToolNames.TextureFloodFill,
				MapReplayToolNames.TerrainHeightFloodFill
			}),
		new MapPseudoToolDefinition(
			MapPseudoTool.TextureBorderFloodStamp,
			TextureBorderFloodStamp,
			"Texture border flood stamp",
			"Paints the border of an irregular region with a target swatch, then flood-fills the interior to apply the same swatch in a few strokes.",
			new[]
			{
				MapReplayToolNames.TexturePaint,
				MapReplayToolNames.TextureFloodFill
			}),
		new MapPseudoToolDefinition(
			MapPseudoTool.ClipboardRegionStamp,
			ClipboardRegionStamp,
			"Clipboard region stamp",
			"Selects a finished source region, copies it, then pastes it with optional rotation, reflection and layer filtering to repeat terrain structures.",
			new[]
			{
				MapReplayToolNames.SelectArea,
				MapReplayToolNames.PasteArea
			}),
		new MapPseudoToolDefinition(
			MapPseudoTool.ClipboardPropClusterStamp,
			ClipboardPropClusterStamp,
			"Clipboard prop cluster stamp",
			"Copies a known prop arrangement with the selection clipboard and pastes copies to matching target clusters.",
			new[]
			{
				MapReplayToolNames.PlaceProp,
				MapReplayToolNames.SelectArea,
				MapReplayToolNames.PasteArea
			}),
		new MapPseudoToolDefinition(
			MapPseudoTool.HeightRampStroke,
			HeightRampStroke,
			"Height ramp stroke",
			"Uses the ramp tool between two anchor points to sculpt a linear slope corridor in one drag instead of many raise or height operations.",
			new[]
			{
				MapReplayToolNames.Ramp
			}),
		new MapPseudoToolDefinition(
			MapPseudoTool.SmoothBlendPass,
			SmoothBlendPass,
			"Smooth blend pass",
			"Applies the smooth brush along a target region to relax quantized or jagged terraces toward the desired slope before exact fixes.",
			new[]
			{
				MapReplayToolNames.Smooth
			}),
		new MapPseudoToolDefinition(
			MapPseudoTool.PlateauFlattenPass,
			PlateauFlattenPass,
			"Plateau flatten pass",
			"Seeds a target height with the height tool, then drags the plateau brush across a region to flatten varied terrain toward that seeded height.",
			new[]
			{
				MapReplayToolNames.TerrainHeight,
				MapReplayToolNames.Plateau
			}),
		new MapPseudoToolDefinition(
			MapPseudoTool.PathingFloodStamp,
			PathingFloodStamp,
			"Pathing flood stamp",
			"Uses a pathing flood fill over a contiguous terrain region when every cell in that region needs the same pathing bitmask change.",
			new[]
			{
				MapReplayToolNames.PathingFloodFill
			})
	};

	public static bool TryParse(string toolName, out MapPseudoToolDefinition definition)
	{
		string normalized = Normalize(toolName);
		for (int index = 0; index < Definitions.Count; index++)
		{
			MapPseudoToolDefinition candidate = Definitions[index];
			if (string.Equals(Normalize(candidate.Name), normalized, StringComparison.Ordinal)
			    || string.Equals(Normalize(candidate.DisplayName), normalized, StringComparison.Ordinal)
			    || string.Equals(Normalize(candidate.Tool.ToString()), normalized, StringComparison.Ordinal))
			{
				definition = candidate;
				return true;
			}
		}

		definition = default;
		return false;
	}

	public static string Normalize(string value)
	{
		return value.Trim().ToLowerInvariant().Replace('-', '_').Replace(' ', '_');
	}
}
