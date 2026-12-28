using System;
using System.Globalization;

namespace Realm.MapGeneration;

public class TerrainTutorialToolConfig
{
	public string Tool { get; set; } = "Raise";

	public bool BlockMode { get; set; }

	public bool HeightFillRaises { get; set; } = true;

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
			HeightFillRaises = HeightFillRaises,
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
		return ComputeHashValue(
			Tool,
			BlockMode,
			HeightFillRaises,
			BlockLevelHeight,
			ExactHeight,
			BrushRadius,
			BrushStrength,
			Square,
			GroundSwatchIndex,
			CliffSwatchIndex,
			WaterProfileIndex,
			WaterHeight,
			PaintChannel,
			PropTemplate,
			PropRotation,
			PropScale).ToString("X16", CultureInfo.InvariantCulture);
	}

	public static ulong ComputeHashValue(
		string tool,
		bool blockMode,
		bool heightFillRaises,
		float blockLevelHeight,
		float exactHeight,
		float brushRadius,
		float brushStrength,
		bool square,
		int groundSwatchIndex,
		int cliffSwatchIndex,
		int waterProfileIndex,
		float waterHeight,
		string paintChannel,
		string propTemplate,
		float propRotation,
		float propScale)
	{
		ulong hash = 14695981039346656037UL;
		MixString(ref hash, tool);
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, blockMode ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, heightFillRaises ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixSlider(ref hash, blockLevelHeight, 2f);
		MixCharacter(ref hash, '|');
		MixSlider(ref hash, exactHeight, 0f);
		MixCharacter(ref hash, '|');
		MixSlider(ref hash, brushRadius, 2f);
		MixCharacter(ref hash, '|');
		MixSlider(ref hash, brushStrength, 0.5f);
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, square ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixInteger(ref hash, groundSwatchIndex);
		MixCharacter(ref hash, '|');
		MixInteger(ref hash, cliffSwatchIndex);
		MixCharacter(ref hash, '|');
		MixInteger(ref hash, waterProfileIndex);
		MixCharacter(ref hash, '|');
		MixSlider(ref hash, waterHeight, 0.9f);
		MixCharacter(ref hash, '|');
		MixString(ref hash, paintChannel);
		MixCharacter(ref hash, '|');
		MixString(ref hash, propTemplate);
		MixCharacter(ref hash, '|');
		MixSlider(ref hash, propRotation, 0f);
		MixCharacter(ref hash, '|');
		MixSlider(ref hash, propScale, 1f);
		return hash;
	}

	private static void MixString(ref ulong hash, string value)
	{
		foreach (char character in value)
		{
			MixCharacter(ref hash, character);
		}
	}

	private static void MixInteger(ref ulong hash, int value)
	{
		Span<char> characters = stackalloc char[16];
		if (value.TryFormat(characters, out int written, default, CultureInfo.InvariantCulture))
		{
			for (int index = 0; index < written; index++)
			{
				MixCharacter(ref hash, characters[index]);
			}
		}
		else
		{
			MixString(ref hash, value.ToString(CultureInfo.InvariantCulture));
		}
	}

	private static void MixSlider(ref ulong hash, float value, float defaultValue)
	{
		MixCharacter(ref hash, MathF.Abs(value - defaultValue) <= 0.0001f ? '0' : '1');
	}

	private static void MixCharacter(ref ulong hash, char character)
	{
		hash ^= character;
		hash *= 1099511628211UL;
	}
}
