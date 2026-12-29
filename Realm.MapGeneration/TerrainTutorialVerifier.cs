using System;
using System.Collections.Generic;
using System.Linq;
using Realm.Shared.Services;
using Realm.Shared.Terrain;

namespace Realm.MapGeneration;

public class TerrainTutorialVerificationResult
{
	public bool Passed { get; set; }

	public float MaxHeightError { get; set; }

	public float GroundMatchRatio { get; set; }

	public float WaterMatchRatio { get; set; }

	public int MissingProps { get; set; }

	public int SpawnAnchorCount { get; set; }

	public int SpawnCoordinateCount { get; set; }

	public List<string> Lines { get; } = new();
}

public static class TerrainTutorialVerifier
{
	public static TerrainTutorialVerificationResult Verify(string startMapFolder, string targetFolder)
	{
		var result = new TerrainTutorialVerificationResult();
		MapFolderTerrain start = MapFolderTerrainReader.Read(startMapFolder);
		MapFolderTerrain target = MapFolderTerrainReader.Read(targetFolder);
		MapSaveData startTerrain = MapFileService.LoadTerrain(startMapFolder);

		result.MaxHeightError = CalculateMaxHeightError(start, target);
		result.GroundMatchRatio = CalculateGroundMatchRatio(start, target);
		result.WaterMatchRatio = CalculateWaterMatchRatio(start, target);
		result.MissingProps = CountMissingProps(start, target);
		result.SpawnAnchorCount = startTerrain.SpawnAnchors?.Count ?? 0;
		result.SpawnCoordinateCount = startTerrain.Coordinates?.Count(coordinate =>
			!string.IsNullOrEmpty(coordinate.Name) && coordinate.Name.StartsWith("Spawn", StringComparison.OrdinalIgnoreCase)) ?? 0;

		bool heightsPass = result.MaxHeightError <= 0.35f;
		bool groundPass = result.GroundMatchRatio >= 0.97f;
		bool waterPass = result.WaterMatchRatio >= 0.95f;
		bool propsPass = result.MissingProps == 0;
		bool spawnsPass = result.SpawnAnchorCount == 0 && result.SpawnCoordinateCount == 0;
		result.Passed = heightsPass && groundPass && waterPass && propsPass && spawnsPass;

		result.Lines.Add($"heights maxDiff={result.MaxHeightError:F3} {(heightsPass ? "PASS" : "FAIL")}");
		result.Lines.Add($"ground match={result.GroundMatchRatio:P2} {(groundPass ? "PASS" : "FAIL")}");
		result.Lines.Add($"water match={result.WaterMatchRatio:P2} {(waterPass ? "PASS" : "FAIL")}");
		result.Lines.Add($"props missing={result.MissingProps} {(propsPass ? "PASS" : "FAIL")}");
		result.Lines.Add($"spawn locations {(spawnsPass ? "none" : "present")} anchors={result.SpawnAnchorCount} spawnCoordinates={result.SpawnCoordinateCount} {(spawnsPass ? "PASS" : "FAIL")}");
		result.Lines.Add(result.Passed ? "PASS" : "FAIL");
		return result;
	}

	private static float CalculateMaxHeightError(MapFolderTerrain start, MapFolderTerrain target)
	{
		if (start.Width != target.Width || start.Depth != target.Depth)
		{
			return float.PositiveInfinity;
		}

		float maxError = 0f;
		int index = 0;
		while (index < target.VertexHeights.Length && index < start.VertexHeights.Length)
		{
			maxError = Math.Max(maxError, MathF.Abs(target.VertexHeights[index] - start.VertexHeights[index]));
			index++;
		}

		return maxError;
	}

	private static float CalculateGroundMatchRatio(MapFolderTerrain start, MapFolderTerrain target)
	{
		if (start.Width != target.Width || start.Depth != target.Depth)
		{
			return 0f;
		}

		int count = target.SplatIndices.Length;
		if (count == 0)
		{
			return 1f;
		}

		int matched = 0;
		for (int index = 0; index < count && index < start.SplatIndices.Length; index++)
		{
			if (target.SplatIndices[index] == start.SplatIndices[index])
			{
				matched++;
			}
		}

		return matched / (float)count;
	}

	private static float CalculateWaterMatchRatio(MapFolderTerrain start, MapFolderTerrain target)
	{
		if (start.Width != target.Width || start.Depth != target.Depth)
		{
			return 0f;
		}

		int cellCount = target.Width * target.Depth;
		if (cellCount == 0)
		{
			return 1f;
		}

		int matched = 0;
		for (int index = 0; index < cellCount && index < start.WaterModes.Length; index++)
		{
			bool targetWater = target.WaterModes[index] > 0;
			bool startWater = start.WaterModes[index] > 0;
			if (targetWater != startWater)
			{
				continue;
			}

			if (!targetWater)
			{
				matched++;
				continue;
			}

			float targetField = target.WaterSurfaceHeights[index] > 0.001f ? target.WaterSurfaceHeights[index] : 0.9f;
			float startField = start.WaterSurfaceHeights[index] > 0.001f ? start.WaterSurfaceHeights[index] : 0.9f;
			if (MathF.Abs(targetField - startField) <= 0.06f)
			{
				matched++;
			}
		}

		return matched / (float)cellCount;
	}

	private static int CountMissingProps(MapFolderTerrain start, MapFolderTerrain target)
	{
		int missing = 0;
		var unmatched = new List<MapPlacedProp>(start.Props);
		foreach (MapPlacedProp targetProp in target.Props)
		{
			int bestIndex = -1;
			float bestDistance = float.MaxValue;
			for (int index = 0; index < unmatched.Count; index++)
			{
				MapPlacedProp candidate = unmatched[index];
				if (!string.Equals(candidate.TemplateId, targetProp.TemplateId, StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}

				float dx = candidate.X - targetProp.X;
				float dz = candidate.Z - targetProp.Z;
				float distance = MathF.Sqrt(dx * dx + dz * dz);
				if (distance > 1.25f || MathF.Abs(candidate.Y - targetProp.Y) > 1.25f || MathF.Abs(candidate.Scale - targetProp.Scale) > 0.06f)
				{
					continue;
				}

				if (distance < bestDistance)
				{
					bestDistance = distance;
					bestIndex = index;
				}
			}

			if (bestIndex >= 0)
			{
				unmatched.RemoveAt(bestIndex);
			}
			else
			{
				missing++;
			}
		}

		return missing;
	}
}
