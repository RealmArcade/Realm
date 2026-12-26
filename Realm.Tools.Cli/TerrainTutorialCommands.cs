using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Realm.MapGeneration;

namespace Realm.Tools.Cli;

/// <summary>
/// Per-map half of the terrain tutorial harness. The replay engine is coded once in Realm.Client
/// (Testing/MultiplayerSimulationHarness.TerrainTutorial.cs); these commands only add or compare a map's data files.
/// </summary>
public static class TerrainTutorialCommands
{
	private static readonly string[] TargetPatterns = { "terrain*", "metadata.json", "thumbnail.*" };

	private static readonly string[] SkippedDirectories = { "bin", "obj", ".git", ".godot", ".sidecarcache" };

	public static int Prepare(string mapFolder, string? output, string? mapName, float apm)
	{
		if (string.IsNullOrWhiteSpace(mapFolder) || !Directory.Exists(mapFolder))
		{
			Console.Error.WriteLine($"The map folder '{mapFolder}' does not exist.");
			return 1;
		}

		if (string.IsNullOrWhiteSpace(output))
		{
			Console.Error.WriteLine("tutorial-prepare needs -o <harness folder>.");
			return 1;
		}

		mapFolder = Path.GetFullPath(mapFolder);
		output = Path.GetFullPath(output);
		MapFolderTerrain target = MapFolderTerrainReader.Read(mapFolder);
		if (target.Width <= 0 || target.Depth <= 0)
		{
			Console.Error.WriteLine($"The map folder '{mapFolder}' has an invalid terrain size.");
			return 1;
		}

		string targetDir = Path.Combine(output, "target");
		string startDir = Path.Combine(output, "start-map");
		string resultDir = Path.Combine(output, "result");
		Directory.CreateDirectory(output);
		RecreateDirectory(targetDir);
		RecreateDirectory(startDir);
		Directory.CreateDirectory(resultDir);

		foreach (string pattern in TargetPatterns)
		{
			foreach (string file in Directory.EnumerateFiles(mapFolder, pattern, SearchOption.TopDirectoryOnly))
			{
				File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), true);
			}
		}

		CopyDirectory(mapFolder, startDir);
		BlankStartMap(startDir, target, mapName ?? ReadMapName(mapFolder));

		float effectiveApm = Math.Clamp(apm <= 0 ? 140f : apm, 30f, 400f);
		var manifest = new JsonObject
		{
			["schemaVersion"] = 1,
			["mapName"] = mapName ?? ReadMapName(mapFolder),
			["createdUtc"] = DateTime.UtcNow.ToString("O"),
			["sourceMapFolder"] = mapFolder,
			["width"] = target.Width,
			["depth"] = target.Depth,
			["quadSize"] = 2f,
			["apm"] = effectiveApm,
			["heightTolerance"] = 0.35f,
			["paintMatchThreshold"] = 0.97f,
			["waterSurfaceTolerance"] = 0.06f,
			["propPositionTolerance"] = 1.25f,
			["propRotationTolerance"] = 6f,
			["propScaleTolerance"] = 0.06f,
			["waterCellCount"] = target.WaterModes.Count(mode => mode > 0),
			["textureCount"] = target.Textures.Count,
			["propCount"] = target.Props.Count,
			["startMap"] = "start-map",
			["targetMap"] = "target",
			["resultMap"] = "result"
		};
		File.WriteAllText(Path.Combine(output, "tutorial.json"), manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

		Console.WriteLine($"Tutorial harness prepared at {output}");
		Console.WriteLine($"  map: {manifest["mapName"]} ({target.Width}x{target.Depth})");
		Console.WriteLine($"  target files: {targetDir}");
		Console.WriteLine($"  blank start map: {startDir}");
		Console.WriteLine($"  textures={target.Textures.Count} props={target.Props.Count} waterCells={manifest["waterCellCount"]} apm={effectiveApm:0}");
		return 0;
	}

	public static int Verify(string producedFolder, string targetFolder, float heightTolerance, float paintThreshold, float waterTolerance, float propPositionTolerance, float propRotationTolerance, float propScaleTolerance)
	{
		if (string.IsNullOrWhiteSpace(producedFolder) || !Directory.Exists(producedFolder))
		{
			Console.Error.WriteLine($"The produced map folder '{producedFolder}' does not exist.");
			return 1;
		}

		if (string.IsNullOrWhiteSpace(targetFolder) || !Directory.Exists(targetFolder))
		{
			Console.Error.WriteLine($"The target map folder '{targetFolder}' does not exist.");
			return 1;
		}

		MapFolderTerrain produced = MapFolderTerrainReader.Read(producedFolder);
		MapFolderTerrain target = MapFolderTerrainReader.Read(targetFolder);
		bool passed = true;

		if (produced.Width != target.Width || produced.Depth != target.Depth)
		{
			Console.WriteLine($"FAIL size produced={produced.Width}x{produced.Depth} target={target.Width}x{target.Depth}");
			return 1;
		}

		int width = target.Width;
		int depth = target.Depth;

		double heightSum = 0;
		float heightMax = 0;
		int heightWorstX = -1;
		int heightWorstZ = -1;
		int vertices = (width + 1) * (depth + 1);
		for (int z = 0; z <= depth; z++)
		{
			for (int x = 0; x <= width; x++)
			{
				float diff = MathF.Abs(produced.HeightAtVertex(x, z) - target.HeightAtVertex(x, z));
				heightSum += diff;
				if (diff > heightMax)
				{
					heightMax = diff;
					heightWorstX = x;
					heightWorstZ = z;
				}
			}
		}

		double heightMean = heightSum / Math.Max(1, vertices);
		bool heightPass = heightMax <= heightTolerance;
		passed &= heightPass;
		Console.WriteLine($"{(heightPass ? "PASS" : "FAIL")} heights maxDiff={heightMax:F3} meanDiff={heightMean:F4} worstNode=({heightWorstX},{heightWorstZ}) tolerance={heightTolerance:F2}");

		int splatCompared = 0;
		int splatMatched = 0;
		for (int z = 1; z < depth; z++)
		{
			for (int x = 1; x < width; x++)
			{
				int vertexIndex = z * (width + 1) + x;
				if (vertexIndex >= produced.SplatIndices.Length || vertexIndex >= target.SplatIndices.Length) continue;
				splatCompared++;
				if (produced.SplatIndices[vertexIndex] == target.SplatIndices[vertexIndex]) splatMatched++;
			}
		}

		double paintRatio = splatCompared == 0 ? 1.0 : (double)splatMatched / splatCompared;
		bool paintPass = paintRatio >= paintThreshold;
		passed &= paintPass;
		Console.WriteLine($"{(paintPass ? "PASS" : "FAIL")} textures dominantVertexMatch={paintRatio:P2} ({splatMatched}/{splatCompared}) threshold={paintThreshold:P1}");

		int waterCompared = 0;
		int waterMatched = 0;
		float waterHeightMax = 0;
		for (int index = 0; index < width * depth; index++)
		{
			byte producedMode = index < produced.WaterModes.Length ? produced.WaterModes[index] : (byte)0;
			byte targetMode = index < target.WaterModes.Length ? target.WaterModes[index] : (byte)0;
			if (producedMode == 0 && targetMode == 0) continue;
			waterCompared++;
			if (producedMode != targetMode) continue;
			float heightDiff = MathF.Abs(produced.WaterSurfaceAtCell(index % width, index / width) - target.WaterSurfaceAtCell(index % width, index / width));
			waterHeightMax = MathF.Max(waterHeightMax, heightDiff);
			if (heightDiff <= waterTolerance) waterMatched++;
		}

		double waterRatio = waterCompared == 0 ? 1.0 : (double)waterMatched / waterCompared;
		bool waterPass = waterRatio >= 0.95;
		passed &= waterPass;
		Console.WriteLine($"{(waterPass ? "PASS" : "FAIL")} water cells matched={waterMatched}/{waterCompared} maxSurfaceDiff={waterHeightMax:F3} tolerance={waterTolerance:F2}");

		(int matched, int missing, int extra, int rotationMismatch, int scaleMismatch) = CompareProps(produced.Props, target.Props, propPositionTolerance, propRotationTolerance, propScaleTolerance);
		bool propsPass = missing == 0 && extra == 0 && rotationMismatch == 0 && scaleMismatch == 0;
		passed &= propsPass;
		Console.WriteLine($"{(propsPass ? "PASS" : "FAIL")} props matched={matched}/{target.Props.Count} produced={produced.Props.Count} missing={missing} extra={extra} rotationMismatch={rotationMismatch} scaleMismatch={scaleMismatch} positionTolerance={propPositionTolerance:F2}");

		int pathCompared = 0;
		int pathMatched = 0;
		for (int index = 0; index < width * depth; index++)
		{
			if (index >= produced.PathingCodes.Length || index >= target.PathingCodes.Length) continue;
			pathCompared++;
			if (produced.PathingCodes[index] == target.PathingCodes[index]) pathMatched++;
		}

		double pathRatio = pathCompared == 0 ? 1.0 : (double)pathMatched / pathCompared;
		Console.WriteLine($"INFO pathing cells identical={pathRatio:P2} ({pathMatched}/{pathCompared})");

		(bool spawnPass, string spawnDetail) = CheckNoSpawnLocations(producedFolder);
		passed &= spawnPass;
		Console.WriteLine($"{(spawnPass ? "PASS" : "FAIL")} spawn locations none {spawnDetail}");
		Console.WriteLine(passed ? "RESULT PASS" : "RESULT FAIL");
		return passed ? 0 : 1;
	}

	private static (int Matched, int Missing, int Extra, int RotationMismatch, int ScaleMismatch) CompareProps(IReadOnlyList<MapPlacedProp> produced, IReadOnlyList<MapPlacedProp> target, float positionTolerance, float rotationTolerance, float scaleTolerance)
	{
		var used = new bool[produced.Count];
		int matched = 0;
		int missing = 0;
		int rotationMismatch = 0;
		int scaleMismatch = 0;
		float maxDistanceSq = positionTolerance * positionTolerance;
		foreach (MapPlacedProp wanted in target)
		{
			int bestIndex = -1;
			float bestDistanceSq = float.MaxValue;
			for (int index = 0; index < produced.Count; index++)
			{
				if (used[index]) continue;
				MapPlacedProp candidate = produced[index];
				if (!string.Equals(candidate.TemplateId, wanted.TemplateId, StringComparison.OrdinalIgnoreCase)) continue;
				float dx = candidate.X - wanted.X;
				float dz = candidate.Z - wanted.Z;
				float distanceSq = dx * dx + dz * dz;
				if (distanceSq < bestDistanceSq)
				{
					bestDistanceSq = distanceSq;
					bestIndex = index;
				}
			}

			if (bestIndex < 0 || bestDistanceSq > maxDistanceSq)
			{
				missing++;
				continue;
			}

			used[bestIndex] = true;
			matched++;
			MapPlacedProp placed = produced[bestIndex];
			float rotationDelta = MathF.Abs(NormalizeAngle(placed.RotationY - wanted.RotationY));
			if (rotationDelta > rotationTolerance) rotationMismatch++;
			if (MathF.Abs(placed.Scale - wanted.Scale) > scaleTolerance) scaleMismatch++;
		}

		int extra = used.Count(value => !value);
		return (matched, missing, extra, rotationMismatch, scaleMismatch);
	}

	private static (bool Pass, string Detail) CheckNoSpawnLocations(string folder)
	{
		try
		{
			string terrainPath = Path.Combine(folder, "terrain.json");
			if (!File.Exists(terrainPath)) return (false, "terrain.json missing");
			JsonNode? root = JsonNode.Parse(File.ReadAllText(terrainPath));
			if (root is not JsonObject obj) return (false, "terrain.json invalid");

			int anchors = obj["SpawnAnchors"] is JsonArray anchorArray ? anchorArray.Count : 0;
			int spawnCoordinates = 0;
			if (obj["Coordinates"] is JsonArray coordinates)
			{
				foreach (JsonNode? entry in coordinates)
				{
					string? name = entry?["Name"]?.GetValue<string>();
					if (!string.IsNullOrEmpty(name) && name.StartsWith("Spawn", StringComparison.OrdinalIgnoreCase)) spawnCoordinates++;
				}
			}

			bool pass = anchors == 0 && spawnCoordinates == 0;
			return (pass, $"anchors={anchors} spawnCoordinates={spawnCoordinates}");
		}
		catch (Exception exception)
		{
			return (false, $"error={exception.Message}");
		}
	}

	private static float NormalizeAngle(float angle)
	{
		angle %= 360f;
		if (angle > 180f) angle -= 360f;
		if (angle < -180f) angle += 360f;
		return angle;
	}

	private static void BlankStartMap(string startDir, MapFolderTerrain target, string mapName)
	{
		var blank = new ReconstructedTerrain
		{
			Width = target.Width,
			Depth = target.Depth,
			QuadSize = 2f,
			TierHeight = 1f,
			VertexHeights = new float[(target.Width + 1) * (target.Depth + 1)],
			CellHeights = new float[target.Width * target.Depth],
			WaterSurfaceHeights = new float[target.Width * target.Depth],
			WaterModes = new byte[target.Width * target.Depth],
			WaterProfileIndices = new byte[target.Width * target.Depth],
			SplatIndices = new int[(target.Width + 1) * (target.Depth + 1)],
			CliffSplatIndices = new int[(target.Width + 1) * (target.Depth + 1)],
			PathingCodes = Enumerable.Repeat((byte)44, target.Width * target.Depth).ToArray()
		};
		MapFolderTerrainWriter.WriteTerrainImages(startDir, blank);

		string terrainPath = Path.Combine(startDir, "terrain.json");
		JsonNode root = JsonNode.Parse(File.ReadAllText(terrainPath)) ?? throw new InvalidDataException($"terrain.json in '{startDir}' is empty.");
		if (root is JsonObject obj)
		{
			foreach (string key in new[] { "Props", "Units", "Decals", "Items", "Vfx" })
			{
				obj[key] = new JsonArray();
			}

			// The blank start map must not define any spawn locations.
			obj["SpawnAnchors"] = new JsonArray();
			if (obj["Coordinates"] is JsonArray coordinates)
			{
				var kept = new JsonArray();
				foreach (JsonNode? entry in coordinates)
				{
					string? name = entry?["Name"]?.GetValue<string>();
					if (!string.IsNullOrEmpty(name) && name.StartsWith("Spawn", StringComparison.OrdinalIgnoreCase)) continue;
					kept.Add(entry?.DeepClone());
				}

				obj["Coordinates"] = kept;
			}
		}

		File.WriteAllText(terrainPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
	}

	private static string ReadMapName(string mapFolder)
	{
		try
		{
			string metadataPath = Path.Combine(mapFolder, "metadata.json");
			if (File.Exists(metadataPath))
			{
				JsonNode? root = JsonNode.Parse(File.ReadAllText(metadataPath));
				string? name = root?["MapProperties"]?["MapName"]?.GetValue<string>() ?? root?["MapName"]?.GetValue<string>() ?? root?["Name"]?.GetValue<string>();
				if (!string.IsNullOrWhiteSpace(name)) return name;
			}
		}
		catch (JsonException)
		{
		}

		return Path.GetFileName(Path.TrimEndingDirectorySeparator(mapFolder));
	}

	private static void RecreateDirectory(string path)
	{
		if (Directory.Exists(path)) Directory.Delete(path, true);
		Directory.CreateDirectory(path);
	}

	private static void CopyDirectory(string sourceFolder, string destinationFolder)
	{
		Directory.CreateDirectory(destinationFolder);
		foreach (string file in Directory.EnumerateFiles(sourceFolder))
		{
			File.Copy(file, Path.Combine(destinationFolder, Path.GetFileName(file)), true);
		}

		foreach (string directory in Directory.EnumerateDirectories(sourceFolder))
		{
			string name = Path.GetFileName(directory);
			if (SkippedDirectories.Any(skipped => string.Equals(skipped, name, StringComparison.OrdinalIgnoreCase))) continue;
			CopyDirectory(directory, Path.Combine(destinationFolder, name));
		}
	}
}
