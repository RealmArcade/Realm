using System;
using System.Globalization;
using System.Text;

namespace Realm.MapGeneration;

public class TerrainTutorialToolConfig
{
	public string Tool { get; set; } = "Raise";

	public bool BlockMode { get; set; }

	public float BlockLevelHeight { get; set; } = 2f;

	public float ExactHeight { get; set; }

	public float BrushRadius { get; set; } = 2f;

	public float BrushStrength { get; set; } = 0.5f;

	public bool Square { get; set; } = true;

	public int GroundSwatchIndex { get; set; }

	public int CliffSwatchIndex { get; set; }

	public int WaterProfileIndex { get; set; }

	public float WaterHeight { get; set; } = 0.9f;

	public string PaintChannel { get; set; } = "Both";

	public string PropTemplate { get; set; } = string.Empty;

	public float PropRotation { get; set; }

	public float PropScale { get; set; } = 1f;

	public TerrainTutorialToolConfig Clone()
	{
		return new TerrainTutorialToolConfig
		{
			Tool = Tool,
			BlockMode = BlockMode,
			BlockLevelHeight = BlockLevelHeight,
			ExactHeight = ExactHeight,
			BrushRadius = BrushRadius,
			BrushStrength = BrushStrength,
			Square = Square,
			GroundSwatchIndex = GroundSwatchIndex,
			CliffSwatchIndex = CliffSwatchIndex,
			WaterProfileIndex = WaterProfileIndex,
			WaterHeight = WaterHeight,
			PaintChannel = PaintChannel,
			PropTemplate = PropTemplate,
			PropRotation = PropRotation,
			PropScale = PropScale
		};
	}

	public string ComputeHash()
	{
		var builder = new StringBuilder(160);
		builder.Append(Tool).Append('|');
		builder.Append(BlockMode ? '1' : '0').Append('|');
		builder.Append(FormatFloat(BlockLevelHeight)).Append('|');
		builder.Append(FormatFloat(ExactHeight)).Append('|');
		builder.Append(FormatFloat(BrushRadius)).Append('|');
		builder.Append(FormatFloat(BrushStrength)).Append('|');
		builder.Append(Square ? '1' : '0').Append('|');
		builder.Append(GroundSwatchIndex.ToString(CultureInfo.InvariantCulture)).Append('|');
		builder.Append(CliffSwatchIndex.ToString(CultureInfo.InvariantCulture)).Append('|');
		builder.Append(WaterProfileIndex.ToString(CultureInfo.InvariantCulture)).Append('|');
		builder.Append(FormatFloat(WaterHeight)).Append('|');
		builder.Append(PaintChannel).Append('|');
		builder.Append(PropTemplate).Append('|');
		builder.Append(FormatFloat(PropRotation)).Append('|');
		builder.Append(FormatFloat(PropScale));
		ulong hash = 14695981039346656037UL;
		foreach (char character in builder.ToString())
		{
			hash ^= character;
			hash *= 1099511628211UL;
		}

		return hash.ToString("X16", CultureInfo.InvariantCulture);
	}

	private static string FormatFloat(float value)
	{
		return BitConverter.SingleToInt32Bits(value).ToString("X8", CultureInfo.InvariantCulture);
	}
}
