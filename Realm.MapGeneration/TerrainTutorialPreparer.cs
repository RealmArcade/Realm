using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Realm.Shared.Maps;
using Realm.Shared.Services;
using Realm.Shared.Textures;

namespace Realm.MapGeneration;

public static class TerrainTutorialPreparer
{
	private static readonly string[] SkippedDirectories = { "bin", "obj", ".git", ".godot", ".sidecarcache", ".vs" };
	private const int BlankPathingCode = 44;

	public static void Prepare(string sourceMapFolder, string harnessFolder, int apm, double playbackSpeed = 1.0)
	{
		string sourceFullPath = Path.GetFullPath(sourceMapFolder);
		string harnessFullPath = Path.GetFullPath(harnessFolder);
		if (!Directory.Exists(sourceFullPath))
		{
			throw new DirectoryNotFoundException($"Map folder not found: {sourceFullPath}");
		}

		Directory.CreateDirectory(harnessFullPath);
		string startMap = Path.Combine(harnessFullPath, "start-map");
		string target = Path.Combine(harnessFullPath, "target");
		DeleteDirectoryIfExists(startMap);
		DeleteDirectoryIfExists(target);

		CopyDirectory(sourceFullPath, startMap);

		Directory.CreateDirectory(target);
		CopyFileIfExists(Path.Combine(sourceFullPath, "terrain.json"), Path.Combine(target, "terrain.json"));
		CopyFileIfExists(Path.Combine(sourceFullPath, "metadata.json"), Path.Combine(target, "metadata.json"));
		foreach (string fileName in MapTerrainFiles.TerrainDataFileNames)
		{
			CopyFileIfExists(Path.Combine(sourceFullPath, fileName), Path.Combine(target, fileName));
		}

		TerrainHiddenDataFileCleaner.CleanFolder(target);
		MapFolderTerrain targetTerrain = MapFolderTerrainReader.Read(target);
		WriteBlankTerrainFiles(startMap, targetTerrain);
		WriteBlankTerrainJson(startMap, sourceFullPath, targetTerrain.Width, targetTerrain.Depth);

		string mapName = Path.GetFileName(Path.TrimEndingDirectorySeparator(sourceFullPath));
		TerrainTutorialReplay replay = BuildReplay(targetTerrain, mapName, apm, playbackSpeed);
		TerrainTutorialReplayStore.Save(Path.Combine(harnessFullPath, "replay.json"), replay);
		WriteHarnessManifest(harnessFullPath, apm, playbackSpeed, targetTerrain.Width, targetTerrain.Depth, replay);
	}

	public static TerrainTutorialReplay BuildReplay(MapFolderTerrain target, string mapName, int apm, double playbackSpeed = 1.0)
	{
		return TerrainTutorialRegionPlanner.BuildReplay(target, mapName, apm, playbackSpeed);
	}

	private static void WriteBlankTerrainFiles(string startMapFolder, MapFolderTerrain target)
	{
		int width = target.Width;
		int depth = target.Depth;
		var heights = new float[width * depth * 4];
		ExrImageCodec.EncodeRgbaFloat(MapTerrainFiles.HeightsPath(startMapFolder), heights, width, depth);

		var water = new float[width * depth * 4];
		for (int index = 0; index < width * depth; index++)
		{
			water[index * 4 + 3] = 1f;
		}

		ExrImageCodec.EncodeRgbaFloat(MapTerrainFiles.WaterPath(startMapFolder), water, width, depth);

		int splatWidth = width + 1;
		int splatDepth = depth + 1;
		int splatNodes = splatWidth * splatDepth;
		(int defaultGround, int defaultCliff) = TerrainHiddenDataFileCleaner.ResolveDefaultSwatchIndices(target);
		WriteSplatFiles(startMapFolder, MapTerrainFiles.SplatPrefix, splatWidth, splatDepth, defaultGround, splatNodes);
		WriteSplatFiles(startMapFolder, MapTerrainFiles.CliffSplatPrefix, splatWidth, splatDepth, defaultCliff, splatNodes);

		var pathing = new byte[width * depth * 4];
		for (int index = 0; index < width * depth; index++)
		{
			pathing[index * 4] = BlankPathingCode;
			pathing[index * 4 + 3] = 255;
		}

		PngImageCodec.EncodeRgba8(MapTerrainFiles.PathingPath(startMapFolder), pathing, width, depth);
	}

	private static void WriteSplatFiles(string folder, string prefix, int width, int depth, int materialIndex, int nodeCount)
	{
		var indices = new float[nodeCount * 4];
		var weights = new float[nodeCount * 4];
		for (int index = 0; index < nodeCount; index++)
		{
			int targetIndex = index * 4;
			indices[targetIndex] = materialIndex;
			indices[targetIndex + 1] = materialIndex;
			indices[targetIndex + 2] = materialIndex;
			indices[targetIndex + 3] = materialIndex;
			weights[targetIndex] = 1f;
			weights[targetIndex + 1] = 0f;
			weights[targetIndex + 2] = 0f;
			weights[targetIndex + 3] = 0f;
		}

		ExrImageCodec.EncodeRgbaFloat(MapTerrainFiles.SplatIndicesPath(folder, prefix), indices, width, depth);
		ExrImageCodec.EncodeRgbaFloat(MapTerrainFiles.SplatWeightsPath(folder, prefix), weights, width, depth);
	}

	private static void WriteBlankTerrainJson(string startMapFolder, string sourceMapFolder, int width, int depth)
	{
		var saveData = MapFileService.LoadTerrain(sourceMapFolder);
		saveData.Width = width;
		saveData.Depth = depth;
		saveData.Units = new List<Realm.Shared.Terrain.UnitSaveData>();
		saveData.Props = new List<Realm.Shared.Terrain.PropSaveData>();
		saveData.Decals = new List<Realm.Shared.Terrain.DecalSaveData>();
		saveData.Items = new List<Realm.Shared.Terrain.ItemSaveData>();
		saveData.Vfx = new List<Realm.Shared.Terrain.VfxSaveData>();
		saveData.Coordinates = new List<Realm.Shared.Terrain.CoordinateSaveData>();
		saveData.SpawnAnchors = new List<Realm.Shared.Terrain.SpawnAnchorSaveData>();
		MapFileService.SaveTerrain(startMapFolder, saveData);
	}

	private static void WriteHarnessManifest(string harnessFolder, int apm, double playbackSpeed, int width, int depth, TerrainTutorialReplay replay)
	{
		var manifest = new
		{
			apm,
			playbackSpeed,
			width,
			depth,
			estimatedVideoSeconds = replay.EstimatedVideoSeconds,
			estimatedScheduleSeconds = replay.EstimatedScheduleSeconds,
			estimatedCursorGlideSeconds = replay.EstimatedCursorGlideSeconds,
			estimatedUxPointerSeconds = replay.EstimatedUxPointerSeconds,
			estimatedCameraPanSeconds = replay.EstimatedCameraPanSeconds,
			estimatedCameraZoomSeconds = replay.EstimatedCameraZoomSeconds,
			estimatedCameraRotationSeconds = replay.EstimatedCameraRotationSeconds,
			plannedUxAdjustmentCount = replay.PlannedUxAdjustmentCount,
			plannedHotkeyAdjustmentCount = replay.PlannedHotkeyAdjustmentCount,
			replay = Path.Combine(harnessFolder, "replay.json"),
			startMap = Path.Combine(harnessFolder, "start-map"),
			target = Path.Combine(harnessFolder, "target"),
			result = Path.Combine(harnessFolder, "result")
		};
		File.WriteAllText(Path.Combine(harnessFolder, "tutorial.json"), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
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

			File.Copy(file, Path.Combine(destinationFolder, fileName), true);
		}

		foreach (string directory in Directory.EnumerateDirectories(sourceFolder))
		{
			string name = Path.GetFileName(directory);
			if (Array.Exists(SkippedDirectories, skipped => string.Equals(skipped, name, StringComparison.OrdinalIgnoreCase)))
			{
				continue;
			}

			CopyDirectory(directory, Path.Combine(destinationFolder, name));
		}
	}

	private static void CopyFileIfExists(string source, string destination)
	{
		if (File.Exists(source))
		{
			File.Copy(source, destination, true);
		}
	}

	private static void DeleteDirectoryIfExists(string path)
	{
		if (!Directory.Exists(path))
		{
			return;
		}

		foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
		{
			FileAttributes attributes = File.GetAttributes(file);
			if ((attributes & FileAttributes.ReadOnly) != 0)
			{
				File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
			}
		}

		Directory.Delete(path, true);
	}
}
