using System;
using System.Globalization;

namespace Realm.MapGeneration;

public class TerrainTutorialToolConfig
{
	public string Tool { get; set; } = "Raise";

	public string MirrorMode { get; set; } = "None";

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

	public bool WaterRemove { get; set; }

	public string WaterMode { get; set; } = "None";

	public string PaintChannel { get; set; } = "Both";

	public string PropTemplate { get; set; } = string.Empty;

	public float PropRotation { get; set; }

	public float PropScale { get; set; } = 1f;

	public int PlaceUnitPlayerIndex { get; set; }

	public bool ClumpMode { get; set; }

	public float ClumpCount { get; set; } = 5f;

	public float ClumpScale { get; set; } = 0.3f;

	public bool RandomRotation { get; set; }

	public bool RandomScale { get; set; }

	public bool SnapToGrid { get; set; }

	public string EyedropperMode { get; set; } = "all";

	public int PathingMask { get; set; } = 1;

	public bool PathingAdd { get; set; } = true;

	public bool PasteHeights { get; set; } = true;

	public bool PasteWater { get; set; } = true;

	public bool PasteTextures { get; set; } = true;

	public bool PasteEntities { get; set; } = true;

	public bool PastePathing { get; set; } = true;

	public float PasteRotation { get; set; }

	public string PasteReflection { get; set; } = "None";

	public int PasteAnchorIndex { get; set; }

	public TerrainTutorialToolConfig Clone()
	{
		return new TerrainTutorialToolConfig
		{
			Tool = Tool,
			MirrorMode = MirrorMode,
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
			WaterRemove = WaterRemove,
			WaterMode = WaterMode,
			PaintChannel = PaintChannel,
			PropTemplate = PropTemplate,
			PropRotation = PropRotation,
			PropScale = PropScale,
			PlaceUnitPlayerIndex = PlaceUnitPlayerIndex,
			ClumpMode = ClumpMode,
			ClumpCount = ClumpCount,
			ClumpScale = ClumpScale,
			RandomRotation = RandomRotation,
			RandomScale = RandomScale,
			SnapToGrid = SnapToGrid,
			EyedropperMode = EyedropperMode,
			PathingMask = PathingMask,
			PathingAdd = PathingAdd,
			PasteHeights = PasteHeights,
			PasteWater = PasteWater,
			PasteTextures = PasteTextures,
			PasteEntities = PasteEntities,
			PastePathing = PastePathing,
			PasteRotation = PasteRotation,
			PasteReflection = PasteReflection,
			PasteAnchorIndex = PasteAnchorIndex
		};
	}

	public string ComputeHash()
	{
		ulong hash = 14695981039346656037UL;
		MixString(ref hash, Tool);
		MixCharacter(ref hash, '|');
		MixString(ref hash, MirrorMode);
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, BlockMode ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, HeightFillRaises ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixFloat(ref hash, BlockLevelHeight);
		MixCharacter(ref hash, '|');
		MixFloat(ref hash, ExactHeight);
		MixCharacter(ref hash, '|');
		MixFloat(ref hash, BrushRadius);
		MixCharacter(ref hash, '|');
		MixFloat(ref hash, BrushStrength);
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, Square ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixInteger(ref hash, GroundSwatchIndex);
		MixCharacter(ref hash, '|');
		MixInteger(ref hash, CliffSwatchIndex);
		MixCharacter(ref hash, '|');
		MixInteger(ref hash, WaterProfileIndex);
		MixCharacter(ref hash, '|');
		MixFloat(ref hash, WaterHeight);
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, WaterRemove ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixString(ref hash, WaterMode);
		MixCharacter(ref hash, '|');
		MixString(ref hash, PaintChannel);
		MixCharacter(ref hash, '|');
		MixString(ref hash, PropTemplate);
		MixCharacter(ref hash, '|');
		MixFloat(ref hash, PropRotation);
		MixCharacter(ref hash, '|');
		MixFloat(ref hash, PropScale);
		MixCharacter(ref hash, '|');
		MixInteger(ref hash, PlaceUnitPlayerIndex);
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, ClumpMode ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixFloat(ref hash, ClumpCount);
		MixCharacter(ref hash, '|');
		MixFloat(ref hash, ClumpScale);
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, RandomRotation ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, RandomScale ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, SnapToGrid ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixString(ref hash, EyedropperMode);
		MixCharacter(ref hash, '|');
		MixInteger(ref hash, PathingMask);
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, PathingAdd ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, PasteHeights ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, PasteWater ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, PasteTextures ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, PasteEntities ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, PastePathing ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixFloat(ref hash, PasteRotation);
		MixCharacter(ref hash, '|');
		MixString(ref hash, PasteReflection);
		MixCharacter(ref hash, '|');
		MixInteger(ref hash, PasteAnchorIndex);
		return hash.ToString("X16", CultureInfo.InvariantCulture);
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
		MixFloat(ref hash, blockLevelHeight);
		MixCharacter(ref hash, '|');
		MixFloat(ref hash, exactHeight);
		MixCharacter(ref hash, '|');
		MixFloat(ref hash, brushRadius);
		MixCharacter(ref hash, '|');
		MixFloat(ref hash, brushStrength);
		MixCharacter(ref hash, '|');
		MixCharacter(ref hash, square ? '1' : '0');
		MixCharacter(ref hash, '|');
		MixInteger(ref hash, groundSwatchIndex);
		MixCharacter(ref hash, '|');
		MixInteger(ref hash, cliffSwatchIndex);
		MixCharacter(ref hash, '|');
		MixInteger(ref hash, waterProfileIndex);
		MixCharacter(ref hash, '|');
		MixFloat(ref hash, waterHeight);
		MixCharacter(ref hash, '|');
		MixString(ref hash, paintChannel);
		MixCharacter(ref hash, '|');
		MixString(ref hash, propTemplate);
		MixCharacter(ref hash, '|');
		MixFloat(ref hash, propRotation);
		MixCharacter(ref hash, '|');
		MixFloat(ref hash, propScale);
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

	private static void MixFloat(ref ulong hash, float value)
	{
		MixInteger(ref hash, BitConverter.SingleToInt32Bits(value));
	}

	private static void MixCharacter(ref ulong hash, char character)
	{
		hash ^= character;
		hash *= 1099511628211UL;
	}
}
