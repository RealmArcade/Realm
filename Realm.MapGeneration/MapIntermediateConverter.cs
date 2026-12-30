using System;
using System.Collections.Generic;
using System.IO;
using Realm.Shared.Maps;
using Realm.Shared.Services;
using Realm.Shared.Terrain;
using Realm.Shared.Textures;

namespace Realm.MapGeneration;

public static class MapIntermediateConverter
{
	public const int BlankPathingCode = 44;
	private static readonly string[] SkippedDirectories = { "bin", "obj", ".git", ".godot", ".sidecarcache", ".vs" };

	public static MapFolderTerrain CreateIntermediateTerrain(MapFolderTerrain source)
	{
		if (source == null)
		{
			throw new ArgumentNullException(nameof(source));
		}

		MapFolderTerrain intermediate = MapQuantizer.QuantizeMap(source);
		TerrainHiddenDataFileCleaner.CanonicalizeHiddenSplatData(intermediate);
		int cellCount = intermediate.Width * intermediate.Depth;
		if (intermediate.PathingCodes.Length != cellCount)
		{
			intermediate.PathingCodes = new byte[cellCount];
		}

		Array.Fill(intermediate.PathingCodes, (byte)BlankPathingCode);
		intermediate.WaterModes = new byte[cellCount];
		intermediate.WaterProfileIndices = new byte[cellCount];
		intermediate.WaterSurfaceHeights = new float[cellCount];
		intermediate.Props.Clear();
		return intermediate;
	}

	public static void CreateIntermediateMap(string inputMapFolder, string outputMapFolder)
	{
		string sourceFullPath = Path.GetFullPath(inputMapFolder);
		string outputFullPath = Path.GetFullPath(outputMapFolder);
		if (!Directory.Exists(sourceFullPath))
		{
			throw new DirectoryNotFoundException($"Map folder not found: {sourceFullPath}");
		}

		if (string.Equals(sourceFullPath, outputFullPath, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidOperationException("The intermediate map folder must differ from the input map folder.");
		}

		if (Directory.Exists(outputFullPath))
		{
			Directory.Delete(outputFullPath, recursive: true);
		}

		CopyDirectory(sourceFullPath, outputFullPath);
		MapFolderTerrain sourceTerrain = MapFolderTerrainReader.Read(sourceFullPath);
		MapFolderTerrain intermediateTerrain = CreateIntermediateTerrain(sourceTerrain);
		WriteTerrainFiles(outputFullPath, intermediateTerrain);
		WriteClearedTerrainJson(outputFullPath, sourceFullPath, intermediateTerrain.Width, intermediateTerrain.Depth);
	}

	public static MapFolderTerrain CreateBlankTerrain(MapFolderTerrain target)
	{
		if (target == null)
		{
			throw new ArgumentNullException(nameof(target));
		}

		int width = target.Width;
		int depth = target.Depth;
		int vertexCount = (width + 1) * (depth + 1);
		int cellCount = width * depth;
		(int defaultGround, int defaultCliff) = TerrainHiddenDataFileCleaner.ResolveDefaultSwatchIndices(target);
		var blank = new MapFolderTerrain
		{
			Width = width,
			Depth = depth,
			VertexHeights = new float[vertexCount],
			CellHeights = new float[cellCount],
			WaterSurfaceHeights = new float[cellCount],
			WaterModes = new byte[cellCount],
			WaterProfileIndices = new byte[cellCount],
			SplatIndices = new int[vertexCount],
			CliffSplatIndices = new int[vertexCount],
			GroundVertexVisible = new bool[vertexCount],
			CliffVertexVisible = new bool[vertexCount],
			PathingCodes = new byte[cellCount]
		};
		Array.Fill(blank.SplatIndices, defaultGround);
		Array.Fill(blank.CliffSplatIndices, defaultCliff);
		Array.Fill(blank.GroundVertexVisible, true);
		Array.Fill(blank.CliffVertexVisible, true);
		Array.Fill(blank.PathingCodes, (byte)BlankPathingCode);
		blank.Textures.AddRange(target.Textures);
		blank.WaterProfiles.AddRange(target.WaterProfiles);
		blank.FolderPath = target.FolderPath;
		blank.ThumbnailPath = target.ThumbnailPath;
		return blank;
	}

	private static void WriteClearedTerrainJson(string outputMapFolder, string sourceMapFolder, int width, int depth)
	{
		MapSaveData saveData = MapFileService.LoadTerrain(sourceMapFolder);
		saveData.Width = width;
		saveData.Depth = depth;
		saveData.Units = new List<Realm.Shared.Terrain.UnitSaveData>();
		saveData.Props = new List<Realm.Shared.Terrain.PropSaveData>();
		saveData.Decals = new List<Realm.Shared.Terrain.DecalSaveData>();
		saveData.Items = new List<Realm.Shared.Terrain.ItemSaveData>();
		saveData.Vfx = new List<Realm.Shared.Terrain.VfxSaveData>();
		saveData.Coordinates = new List<Realm.Shared.Terrain.CoordinateSaveData>();
		saveData.SpawnAnchors = new List<Realm.Shared.Terrain.SpawnAnchorSaveData>();
		MapFileService.SaveTerrain(outputMapFolder, saveData);
	}

	private static void WriteTerrainFiles(string folder, MapFolderTerrain terrain)
	{
		int width = terrain.Width;
		int depth = terrain.Depth;
		int stride = width + 1;
		int cellCount = width * depth;
		var heights = new float[cellCount * 4];
		for (int cellZ = 0; cellZ < depth; cellZ++)
		{
			for (int cellX = 0; cellX < width; cellX++)
			{
				int targetIndex = (cellZ * width + cellX) * 4;
				int vertexIndex = cellZ * stride + cellX;
				heights[targetIndex] = terrain.VertexHeights[vertexIndex];
				heights[targetIndex + 1] = terrain.VertexHeights[vertexIndex + 1];
				heights[targetIndex + 2] = terrain.VertexHeights[vertexIndex + stride + 1];
				heights[targetIndex + 3] = terrain.VertexHeights[vertexIndex + stride];
			}
		}

		ExrImageCodec.EncodeRgbaFloat(MapTerrainFiles.HeightsPath(folder), heights, width, depth);
		var water = new float[cellCount * 4];
		for (int cellIndex = 0; cellIndex < cellCount; cellIndex++)
		{
			int targetIndex = cellIndex * 4;
			water[targetIndex] = terrain.WaterModes.Length > cellIndex ? terrain.WaterModes[cellIndex] : 0f;
			water[targetIndex + 1] = terrain.WaterProfileIndices.Length > cellIndex ? terrain.WaterProfileIndices[cellIndex] : 0f;
			water[targetIndex + 2] = terrain.WaterSurfaceHeights.Length > cellIndex ? terrain.WaterSurfaceHeights[cellIndex] : 0f;
			water[targetIndex + 3] = 1f;
		}

		ExrImageCodec.EncodeRgbaFloat(MapTerrainFiles.WaterPath(folder), water, width, depth);
		WriteSplatFiles(folder, MapTerrainFiles.SplatPrefix, width + 1, depth + 1, terrain.SplatIndices);
		WriteSplatFiles(folder, MapTerrainFiles.CliffSplatPrefix, width + 1, depth + 1, terrain.CliffSplatIndices);
		var pathing = new byte[cellCount * 4];
		for (int cellIndex = 0; cellIndex < cellCount; cellIndex++)
		{
			int targetIndex = cellIndex * 4;
			pathing[targetIndex] = terrain.PathingCodes.Length > cellIndex ? terrain.PathingCodes[cellIndex] : (byte)BlankPathingCode;
			pathing[targetIndex + 1] = 0;
			pathing[targetIndex + 2] = 0;
			pathing[targetIndex + 3] = 255;
		}

		PngImageCodec.EncodeRgba8(MapTerrainFiles.PathingPath(folder), pathing, width, depth);
	}

	private static void WriteSplatFiles(string folder, string prefix, int width, int depth, int[] swatchIndices)
	{
		int nodeCount = width * depth;
		var indices = new float[nodeCount * 4];
		var weights = new float[nodeCount * 4];
		for (int nodeIndex = 0; nodeIndex < nodeCount; nodeIndex++)
		{
			int targetIndex = nodeIndex * 4;
			int swatch = swatchIndices.Length > nodeIndex ? swatchIndices[nodeIndex] : 0;
			indices[targetIndex] = swatch;
			indices[targetIndex + 1] = swatch;
			indices[targetIndex + 2] = swatch;
			indices[targetIndex + 3] = swatch;
			weights[targetIndex] = 1f;
			weights[targetIndex + 1] = 0f;
			weights[targetIndex + 2] = 0f;
			weights[targetIndex + 3] = 0f;
		}

		ExrImageCodec.EncodeRgbaFloat(MapTerrainFiles.SplatIndicesPath(folder, prefix), indices, width, depth);
		ExrImageCodec.EncodeRgbaFloat(MapTerrainFiles.SplatWeightsPath(folder, prefix), weights, width, depth);
	}

	private static void CopyDirectory(string sourceFolder, string destinationFolder)
	{
		Directory.CreateDirectory(destinationFolder);
		foreach (string file in Directory.EnumerateFiles(sourceFolder))
		{
			string fileName = Path.GetFileName(file);
			if (string.Equals(fileName, ".realm_write_probe", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}

			File.Copy(file, Path.Combine(destinationFolder, fileName), overwrite: true);
		}

		foreach (string directory in Directory.EnumerateDirectories(sourceFolder))
		{
			string directoryName = Path.GetFileName(directory);
			if (string.Equals(directoryName, "start-map", StringComparison.OrdinalIgnoreCase)
			    || string.Equals(directoryName, "target", StringComparison.OrdinalIgnoreCase)
			    || Array.Exists(SkippedDirectories, skipped => string.Equals(skipped, directoryName, StringComparison.OrdinalIgnoreCase)))
			{
				continue;
			}

			CopyDirectory(directory, Path.Combine(destinationFolder, directoryName));
		}
	}
}
