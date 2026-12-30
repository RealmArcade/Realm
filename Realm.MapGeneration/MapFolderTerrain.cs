using System;
using System.Collections.Generic;

namespace Realm.MapGeneration;

public readonly record struct MapWaterProfile(byte ProfileIndex, string Name, string ShallowColorHex, string DeepColorHex);

public class MapFolderTerrain
{
	private const float LiquidDeepColourWeight = 0.4f;

	public int Width { get; set; }

	public int Depth { get; set; }

	public float[] VertexHeights { get; set; } = Array.Empty<float>();

	public float[] CellHeights { get; set; } = Array.Empty<float>();

	public float[] WaterSurfaceHeights { get; set; } = Array.Empty<float>();

	public byte[] WaterModes { get; set; } = Array.Empty<byte>();

	public byte[] WaterProfileIndices { get; set; } = Array.Empty<byte>();

	public int[] SplatIndices { get; set; } = Array.Empty<int>();

	public int[] CliffSplatIndices { get; set; } = Array.Empty<int>();

	public bool[] GroundVertexVisible { get; set; } = Array.Empty<bool>();

	public bool[] CliffVertexVisible { get; set; } = Array.Empty<bool>();

	public byte[] PathingCodes { get; set; } = Array.Empty<byte>();

	public List<MapPlacedProp> Props { get; } = new();

	public List<MapTextureSource> Textures { get; } = new();

	public List<MapWaterProfile> WaterProfiles { get; } = new();

	public string FolderPath { get; set; } = string.Empty;

	public string? ThumbnailPath { get; set; }

	public MapFolderTerrain Clone()
	{
		var clone = new MapFolderTerrain
		{
			Width = Width,
			Depth = Depth,
			VertexHeights = (float[])VertexHeights.Clone(),
			CellHeights = (float[])CellHeights.Clone(),
			WaterSurfaceHeights = (float[])WaterSurfaceHeights.Clone(),
			WaterModes = (byte[])WaterModes.Clone(),
			WaterProfileIndices = (byte[])WaterProfileIndices.Clone(),
			SplatIndices = (int[])SplatIndices.Clone(),
			CliffSplatIndices = (int[])CliffSplatIndices.Clone(),
			GroundVertexVisible = (bool[])GroundVertexVisible.Clone(),
			CliffVertexVisible = (bool[])CliffVertexVisible.Clone(),
			PathingCodes = (byte[])PathingCodes.Clone(),
			FolderPath = FolderPath,
			ThumbnailPath = ThumbnailPath
		};
		clone.Props.AddRange(Props);
		clone.Textures.AddRange(Textures);
		clone.WaterProfiles.AddRange(WaterProfiles);
		return clone;
	}

	public MapGenerationPalette BuildPalette(MinimapTextureLibrary textureLibrary)
	{
		var palette = new MapGenerationPalette();
		for (int index = 0; index < Textures.Count; index++)
		{
			MapTextureSource texture = Textures[index];
			if (!textureLibrary.TryGet(texture, out MinimapTexture? sampled) || sampled == null)
			{
				continue;
			}

			palette.Add(
				texture.SwatchIndex,
				texture.Name,
				texture.DefaultPathingCode,
				Math.Clamp(sampled.AverageRed * texture.Brightness * texture.TintRed, 0f, 1f),
				Math.Clamp(sampled.AverageGreen * texture.Brightness * texture.TintGreen, 0f, 1f),
				Math.Clamp(sampled.AverageBlue * texture.Brightness * texture.TintBlue, 0f, 1f));
		}

		for (int index = 0; index < WaterProfiles.Count; index++)
		{
			MapWaterProfile profile = WaterProfiles[index];
			(float shallowRed, float shallowGreen, float shallowBlue) = MapTextureSource.ParseTint(profile.ShallowColorHex);
			(float deepRed, float deepGreen, float deepBlue) = MapTextureSource.ParseTint(profile.DeepColorHex);
			palette.AddLiquid(
				profile.ProfileIndex,
				profile.Name,
				shallowRed * (1f - LiquidDeepColourWeight) + deepRed * LiquidDeepColourWeight,
				shallowGreen * (1f - LiquidDeepColourWeight) + deepGreen * LiquidDeepColourWeight,
				shallowBlue * (1f - LiquidDeepColourWeight) + deepBlue * LiquidDeepColourWeight);
		}

		return palette;
	}

	public int VertexIndex(int x, int z)
	{
		return z * (Width + 1) + x;
	}

	public int CellIndex(int x, int z)
	{
		return z * Width + x;
	}

	public float HeightAtVertex(int x, int z)
	{
		return VertexHeights[VertexIndex(x, z)];
	}

	public bool HasWater(int x, int z)
	{
		if (WaterModes.Length != Width * Depth)
		{
			return false;
		}

		return WaterModes[CellIndex(x, z)] > 0;
	}

	public float WaterSurfaceAtCell(int x, int z)
	{
		if (WaterSurfaceHeights.Length != Width * Depth)
		{
			return 0f;
		}

		return WaterSurfaceHeights[CellIndex(x, z)];
	}
}
