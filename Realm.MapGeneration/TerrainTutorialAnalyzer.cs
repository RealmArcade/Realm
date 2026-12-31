using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Realm.Shared.Terrain;

namespace Realm.MapGeneration;

public class TerrainTutorialAnalysisReport
{
	public string MapName { get; set; } = string.Empty;

	public string SummaryLine { get; set; } = string.Empty;

	public SortedDictionary<string, int> EventCounts { get; } = new(StringComparer.Ordinal);

	public SortedDictionary<string, int> PatchCounts { get; } = new(StringComparer.Ordinal);

	public SortedDictionary<string, int> ToolUsage { get; } = new(StringComparer.Ordinal);

	public int EventCount { get; set; }

	public int PatchCount { get; set; }

	public int ToolAdjustmentCount { get; set; }

	public int ModuleSwitchCount { get; set; }

	public int PropCount { get; set; }

	public int CameraRotationCount { get; set; }

	public int LongestUnitStepRun { get; set; }

	public int UnitStepRunsAtLeastEight { get; set; }

	public int HiddenOnlyEvents { get; set; }

	public int WrongVisibleSideEffectWrites { get; set; }

	public int OverwriteCorrectSideEffectWrites { get; set; }

	public int HiddenWrites { get; set; }

	public double RewriteAmplification { get; set; }

	public int FarJumpCount { get; set; }

	public int SamePointRepeatCount { get; set; }

	public double MeanTravelWorld { get; set; }

	public double MedianTravelWorld { get; set; }

	public double P99TravelWorld { get; set; }

	public double MaximumTravelWorld { get; set; }

	public double ConfigChangesPerPatch { get; set; }

	public double PredictedVideoSeconds { get; set; }

	public double? RecordedVideoSeconds { get; set; }

	public float MaximumHeightError { get; set; }

	public float GroundMatchRatio { get; set; }

	public float VisibleGroundMatchRatio { get; set; }

	public float VisibleCliffMatchRatio { get; set; }

	public float WaterMatchRatio { get; set; }

	public int MissingProps { get; set; }

	public bool Passed { get; set; }

	public List<string> Lines { get; } = new();
}

public static class TerrainTutorialAnalyzer
{
	public static TerrainTutorialAnalysisReport Analyze(string folderPath, string? replayPath = null)
	{
		string folder = Path.GetFullPath(folderPath);
		string harnessFolder;
		string startFolder;
		string targetFolder;
		string replayFile;
		if (string.IsNullOrWhiteSpace(replayPath) && Directory.Exists(Path.Combine(folder, "start-map")) && Directory.Exists(Path.Combine(folder, "target")))
		{
			harnessFolder = folder;
			startFolder = Path.Combine(folder, "start-map");
			targetFolder = Path.Combine(folder, "target");
			replayFile = Path.Combine(folder, "replay.json");
		}
		else
		{
			targetFolder = folder;
			harnessFolder = Directory.GetParent(folder)?.FullName ?? folder;
			startFolder = Path.Combine(folder, "start-map");
			replayFile = string.IsNullOrWhiteSpace(replayPath) ? Path.Combine(folder, "replay.json") : Path.GetFullPath(replayPath);
		}

		if (!File.Exists(replayFile))
		{
			throw new FileNotFoundException($"Replay file not found: {replayFile}", replayFile);
		}

		MapFolderTerrain target = MapFolderTerrainReader.Read(targetFolder);
		TerrainEditState state = CreateStartState(startFolder, target);
		TerrainTutorialReplay replay = TerrainTutorialReplayStore.Load(replayFile);
		var report = new TerrainTutorialAnalysisReport
		{
			MapName = string.IsNullOrWhiteSpace(replay.MapName) ? Path.GetFileName(Path.TrimEndingDirectorySeparator(targetFolder)) : replay.MapName,
			EventCount = replay.Events.Count,
			PredictedVideoSeconds = replay.EstimatedVideoSeconds
		};
		report.RecordedVideoSeconds = TryFindRecordedVideoSeconds(folder, harnessFolder, report.MapName);

		int width = target.Width;
		int depth = target.Depth;
		int stride = width + 1;
		int vertexCount = stride * (depth + 1);
		int cellCount = width * depth;
		int defaultGround = target.Textures.Count > 0 ? target.Textures[0].SwatchIndex : 0;
		int defaultCliff = target.Textures.Count > 1 ? target.Textures[1].SwatchIndex : defaultGround;
		int[] targetGround = FitIntArray(target.SplatIndices, vertexCount, defaultGround);
		int[] targetCliff = FitIntArray(target.CliffSplatIndices, vertexCount, defaultCliff);
		float[] targetHeights = FitFloatArray(target.VertexHeights, vertexCount, 0f);
		byte[] targetWaterModes = FitByteArray(target.WaterModes, cellCount, 0);
		float[] targetWaterFields = FitFloatArray(target.WaterSurfaceHeights, cellCount, 0f);
		bool[] groundVisible = FitBoolArray(target.GroundVertexVisible, vertexCount, true);
		bool[] cliffVisible = FitBoolArray(target.CliffVertexVisible, vertexCount, true);
		var props = new List<MapPlacedProp>();
		var patchCenters = new List<(string Tool, double GridX, double GridZ)>();
		long rewrittenNodes = 0;
		double travelTotal = 0.0;
		var travelDistances = new List<double>();
		int configChanges = 0;
		int patchEvents = 0;
		double lastGridX = 0.0;
		double lastGridZ = 0.0;
		bool hasLastCenter = false;
		bool[] startWaterModes = new bool[cellCount];
		for (int index = 0; index < cellCount; index++)
		{
			startWaterModes[index] = false;
		}

		for (int eventIndex = 0; eventIndex < replay.Events.Count; eventIndex++)
		{
			TerrainTutorialEvent tutorialEvent = replay.Events[eventIndex];
			IncrementCount(report.EventCounts, tutorialEvent.Kind);
			if (tutorialEvent.Kind == "tool_adjust")
			{
				report.ToolAdjustmentCount++;
				configChanges++;
				string route = tutorialEvent.AdjustmentRoute;
				IncrementCount(report.EventCounts, "tool_adjust:" + route);
				continue;
			}

			if (tutorialEvent.Kind == "module")
			{
				report.ModuleSwitchCount++;
				continue;
			}

			if (tutorialEvent.Kind == "camera_rotate")
			{
				report.CameraRotationCount++;
				continue;
			}

			if (tutorialEvent.Kind == "prop")
			{
				report.PropCount++;
				if (tutorialEvent.Prop != null)
				{
					props.Add(new MapPlacedProp(tutorialEvent.Prop.TemplateId, tutorialEvent.Prop.X, tutorialEvent.Prop.Y, tutorialEvent.Prop.Z, tutorialEvent.Prop.RotationY, tutorialEvent.Prop.Scale));
				}

				continue;
			}

			if (tutorialEvent.Kind != "patch" || tutorialEvent.Patch == null)
			{
				continue;
			}

			patchEvents++;
			report.PatchCount++;
			IncrementCount(report.PatchCounts, tutorialEvent.Tool);
			IncrementCount(report.ToolUsage, tutorialEvent.Tool);
			TerrainTutorialPatch patch = tutorialEvent.Patch;
			int patchNodeWidth = patch.CellWidth + 1;
			int patchNodeDepth = patch.CellDepth + 1;
			if (patch.VertexHeights != null || patch.GroundMaterials != null || patch.CliffMaterials != null)
			{
				rewrittenNodes += (long)patchNodeWidth * patchNodeDepth;
			}
			else
			{
				rewrittenNodes += (long)patch.CellWidth * patch.CellDepth;
			}

			bool visibleMaterialChange = false;
			bool materialChange = false;
			bool nonMaterialChange = patch.VertexHeights != null || patch.WaterModes != null || patch.PathingCodes != null || patch.Props != null;
			if (patch.GroundMaterials != null)
			{
				for (int localZ = 0; localZ <= patch.CellDepth; localZ++)
				{
					int globalZ = patch.CellZ + localZ;
					for (int localX = 0; localX <= patch.CellWidth; localX++)
					{
						int globalX = patch.CellX + localX;
						if (globalX < 0 || globalZ < 0 || globalX > width || globalZ > depth)
						{
							continue;
						}

						int index = globalZ * stride + globalX;
						int after = patch.GroundMaterials[localZ * patchNodeWidth + localX];
						int before = state.GroundMaterials[index];
						if (after == before)
						{
							continue;
						}

						materialChange = true;
						if (groundVisible[index])
						{
							visibleMaterialChange = true;
							if (after != targetGround[index])
							{
								report.WrongVisibleSideEffectWrites++;
								if (before == targetGround[index])
								{
									report.OverwriteCorrectSideEffectWrites++;
								}
							}
						}
						else
						{
							report.HiddenWrites++;
						}
					}
				}
			}

			if (patch.CliffMaterials != null)
			{
				for (int localZ = 0; localZ <= patch.CellDepth; localZ++)
				{
					int globalZ = patch.CellZ + localZ;
					for (int localX = 0; localX <= patch.CellWidth; localX++)
					{
						int globalX = patch.CellX + localX;
						if (globalX < 0 || globalZ < 0 || globalX > width || globalZ > depth)
						{
							continue;
						}

						int index = globalZ * stride + globalX;
						int after = patch.CliffMaterials[localZ * patchNodeWidth + localX];
						int before = state.CliffMaterials[index];
						if (after == before)
						{
							continue;
						}

						materialChange = true;
						if (cliffVisible[index])
						{
							visibleMaterialChange = true;
							if (after != targetCliff[index])
							{
								report.WrongVisibleSideEffectWrites++;
								if (before == targetCliff[index])
								{
									report.OverwriteCorrectSideEffectWrites++;
								}
							}
						}
						else
						{
							report.HiddenWrites++;
						}
					}
				}
			}

			if (materialChange && !visibleMaterialChange && !nonMaterialChange)
			{
				report.HiddenOnlyEvents++;
			}

			ApplyReplayPatch(state, patch, width, depth, props);
			double gridX = tutorialEvent.WorldX / TerrainToolMath.QuadSize + width * 0.5;
			double gridZ = tutorialEvent.WorldZ / TerrainToolMath.QuadSize + depth * 0.5;
			if (hasLastCenter)
			{
				double deltaX = gridX - lastGridX;
				double deltaZ = gridZ - lastGridZ;
				double worldDistance = Math.Sqrt(deltaX * deltaX + deltaZ * deltaZ) * TerrainToolMath.QuadSize;
				travelTotal += worldDistance;
				travelDistances.Add(worldDistance);
				if (worldDistance > 16.0)
				{
					report.FarJumpCount++;
				}

				if (worldDistance < 0.01)
				{
					report.SamePointRepeatCount++;
				}
			}

			lastGridX = gridX;
			lastGridZ = gridZ;
			hasLastCenter = true;
			patchCenters.Add((tutorialEvent.Tool, gridX, gridZ));
		}

		report.RewriteAmplification = vertexCount > 0 ? rewrittenNodes / (double)vertexCount : 0.0;
		report.ConfigChangesPerPatch = patchEvents > 0 ? configChanges / (double)patchEvents : 0.0;
		if (travelDistances.Count > 0)
		{
			var sortedTravel = new List<double>(travelDistances);
			sortedTravel.Sort();
			report.MeanTravelWorld = travelTotal / travelDistances.Count;
			report.MedianTravelWorld = sortedTravel[sortedTravel.Count / 2];
			report.P99TravelWorld = sortedTravel[Math.Min(sortedTravel.Count - 1, (int)(sortedTravel.Count * 0.99))];
			report.MaximumTravelWorld = sortedTravel[sortedTravel.Count - 1];
		}

		ComputeUnitStepRuns(patchCenters, report);
		MapFolderTerrain finalTerrain = new MapFolderTerrain
		{
			Width = width,
			Depth = depth
		};
		report.MaximumHeightError = CalculateMaximumHeightError(state.Heights, targetHeights);
		report.GroundMatchRatio = CalculateMatchRatio(state.GroundMaterials, targetGround, null);
		report.VisibleGroundMatchRatio = CalculateMatchRatio(state.GroundMaterials, targetGround, groundVisible);
		report.VisibleCliffMatchRatio = CalculateMatchRatio(state.CliffMaterials, targetCliff, cliffVisible);
		report.WaterMatchRatio = CalculateWaterMatchRatio(state.WaterModes, state.WaterFields, targetWaterModes, targetWaterFields);
		report.MissingProps = CountMissingProps(props, target.Props);
		bool heightsPass = report.MaximumHeightError <= 0.35f;
		bool groundPass = report.GroundMatchRatio >= 0.97f;
		bool waterPass = report.WaterMatchRatio >= 0.95f;
		bool propsPass = report.MissingProps == 0;
		report.Passed = heightsPass && groundPass && waterPass && propsPass;
		report.SummaryLine = $"{report.MapName} {width}x{depth} events={report.EventCount} patches={report.PatchCount} tool_adjust={report.ToolAdjustmentCount} props={report.PropCount} predicted={report.PredictedVideoSeconds.ToString("0.00", CultureInfo.InvariantCulture)}s recorded={(report.RecordedVideoSeconds.HasValue ? report.RecordedVideoSeconds.Value.ToString("0.00", CultureInfo.InvariantCulture) + "s" : "n/a")} verify={(report.Passed ? "PASS" : "FAIL")}";
		BuildLines(report);
		return report;
	}

	private static TerrainEditState CreateStartState(string startFolder, MapFolderTerrain target)
	{
		int width = target.Width;
		int depth = target.Depth;
		int stride = width + 1;
		int vertexCount = stride * (depth + 1);
		int cellCount = width * depth;
		int defaultGround = target.Textures.Count > 0 ? target.Textures[0].SwatchIndex : 0;
		int defaultCliff = target.Textures.Count > 1 ? target.Textures[1].SwatchIndex : defaultGround;
		var state = new TerrainEditState
		{
			Width = width,
			Depth = depth,
			Heights = new float[vertexCount],
			GroundMaterials = FitIntArray(Array.Empty<int>(), vertexCount, defaultGround),
			CliffMaterials = FitIntArray(Array.Empty<int>(), vertexCount, defaultCliff),
			WaterModes = new byte[cellCount],
			WaterProfiles = new byte[cellCount],
			WaterFields = new float[cellCount],
			PathingCodes = new byte[cellCount]
		};
		Array.Fill(state.PathingCodes, (byte)44);
		if (!Directory.Exists(startFolder))
		{
			return state;
		}

		MapFolderTerrain start = MapFolderTerrainReader.Read(startFolder);
		if (start.Width != width || start.Depth != depth)
		{
			return state;
		}

		Array.Copy(FitFloatArray(start.VertexHeights, vertexCount, 0f), state.Heights, vertexCount);
		Array.Copy(FitIntArray(start.SplatIndices, vertexCount, defaultGround), state.GroundMaterials, vertexCount);
		Array.Copy(FitIntArray(start.CliffSplatIndices, vertexCount, defaultCliff), state.CliffMaterials, vertexCount);
		Array.Copy(FitByteArray(start.WaterModes, cellCount, 0), state.WaterModes, cellCount);
		Array.Copy(FitByteArray(start.WaterProfileIndices, cellCount, 0), state.WaterProfiles, cellCount);
		Array.Copy(FitFloatArray(start.WaterSurfaceHeights, cellCount, 0f), state.WaterFields, cellCount);
		if (start.PathingCodes.Length == cellCount)
		{
			Array.Copy(start.PathingCodes, state.PathingCodes, cellCount);
		}

		return state;
	}

	private static void ApplyReplayPatch(TerrainEditState state, TerrainTutorialPatch patch, int width, int depth, List<MapPlacedProp> props)
	{
		int stride = width + 1;
		int patchNodeWidth = patch.CellWidth + 1;
		if (patch.VertexHeights != null)
		{
			for (int localZ = 0; localZ <= patch.CellDepth; localZ++)
			{
				int globalZ = patch.CellZ + localZ;
				if (globalZ < 0 || globalZ > depth)
				{
					continue;
				}

				for (int localX = 0; localX <= patch.CellWidth; localX++)
				{
					int globalX = patch.CellX + localX;
					if (globalX < 0 || globalX > width)
					{
						continue;
					}

					state.Heights[globalZ * stride + globalX] = patch.VertexHeights[localZ * patchNodeWidth + localX];
				}
			}
		}

		CopyNodeMaterials(patch.GroundMaterials, patch, state.GroundMaterials, width, depth);
		CopyNodeMaterials(patch.CliffMaterials, patch, state.CliffMaterials, width, depth);
		if (patch.WaterModes != null)
		{
			CopyCells(patch.WaterModes, patch, state.WaterModes, width, depth);
		}

		if (patch.WaterProfiles != null)
		{
			CopyCells(patch.WaterProfiles, patch, state.WaterProfiles, width, depth);
		}

		if (patch.WaterSurfaceHeights != null)
		{
			CopyCells(patch.WaterSurfaceHeights, patch, state.WaterFields, width, depth);
		}

		if (patch.PathingCodes != null)
		{
			CopyPathing(patch.PathingCodes, patch, state.PathingCodes, width, depth);
		}

		if (patch.Props != null)
		{
			for (int index = 0; index < patch.Props.Length; index++)
			{
				TerrainTutorialPropPlacement prop = patch.Props[index];
				props.Add(new MapPlacedProp(prop.TemplateId, prop.X, prop.Y, prop.Z, prop.RotationY, prop.Scale));
			}
		}
	}

	private static void CopyNodeMaterials(int[]? source, TerrainTutorialPatch patch, int[] destination, int width, int depth)
	{
		if (source == null)
		{
			return;
		}

		int stride = width + 1;
		int patchNodeWidth = patch.CellWidth + 1;
		for (int localZ = 0; localZ <= patch.CellDepth; localZ++)
		{
			int globalZ = patch.CellZ + localZ;
			if (globalZ < 0 || globalZ > depth)
			{
				continue;
			}

			for (int localX = 0; localX <= patch.CellWidth; localX++)
			{
				int globalX = patch.CellX + localX;
				if (globalX < 0 || globalX > width)
				{
					continue;
				}

				destination[globalZ * stride + globalX] = source[localZ * patchNodeWidth + localX];
			}
		}
	}

	private static void CopyCells<T>(T[] source, TerrainTutorialPatch patch, T[] destination, int width, int depth)
	{
		for (int localZ = 0; localZ < patch.CellDepth; localZ++)
		{
			int globalZ = patch.CellZ + localZ;
			if (globalZ < 0 || globalZ >= depth)
			{
				continue;
			}

			for (int localX = 0; localX < patch.CellWidth; localX++)
			{
				int globalX = patch.CellX + localX;
				if (globalX < 0 || globalX >= width)
				{
					continue;
				}

				destination[globalZ * width + globalX] = source[localZ * patch.CellWidth + localX];
			}
		}
	}

	private static void CopyPathing(int[] source, TerrainTutorialPatch patch, byte[] destination, int width, int depth)
	{
		for (int localZ = 0; localZ < patch.CellDepth; localZ++)
		{
			int globalZ = patch.CellZ + localZ;
			if (globalZ < 0 || globalZ >= depth)
			{
				continue;
			}

			for (int localX = 0; localX < patch.CellWidth; localX++)
			{
				int globalX = patch.CellX + localX;
				if (globalX < 0 || globalX >= width)
				{
					continue;
				}

				destination[globalZ * width + globalX] = (byte)Math.Clamp(source[localZ * patch.CellWidth + localX], 0, 255);
			}
		}
	}

	private static void ComputeUnitStepRuns(List<(string Tool, double GridX, double GridZ)> centers, TerrainTutorialAnalysisReport report)
	{
		int longest = 0;
		int runsAtLeastEight = 0;
		int currentRun = 0;
		int directionX = 0;
		int directionZ = 0;
		for (int index = 1; index < centers.Count; index++)
		{
			var previous = centers[index - 1];
			var current = centers[index];
			double deltaX = current.GridX - previous.GridX;
			double deltaZ = current.GridZ - previous.GridZ;
			int stepX = Math.Abs(Math.Abs(deltaX) - 1.0) < 0.01 && Math.Abs(deltaZ) < 0.01 ? Math.Sign(deltaX) : 0;
			int stepZ = Math.Abs(Math.Abs(deltaZ) - 1.0) < 0.01 && Math.Abs(deltaX) < 0.01 ? Math.Sign(deltaZ) : 0;
			bool sameAxis = (stepX != 0 || stepZ != 0) && (stepX == directionX && stepZ == directionZ);
			if (sameAxis && previous.Tool == current.Tool)
			{
				currentRun++;
			}
			else
			{
				if (currentRun >= 8)
				{
					runsAtLeastEight++;
				}

				currentRun = (stepX != 0 || stepZ != 0) ? 1 : 0;
				directionX = stepX;
				directionZ = stepZ;
			}

			if (currentRun > longest)
			{
				longest = currentRun;
			}
		}

		if (currentRun >= 8)
		{
			runsAtLeastEight++;
		}

		report.LongestUnitStepRun = longest;
		report.UnitStepRunsAtLeastEight = runsAtLeastEight;
	}

	private static float CalculateMaximumHeightError(float[] heights, float[] targetHeights)
	{
		float maximum = 0f;
		int count = Math.Min(heights.Length, targetHeights.Length);
		for (int index = 0; index < count; index++)
		{
			maximum = Math.Max(maximum, MathF.Abs(heights[index] - targetHeights[index]));
		}

		return maximum;
	}

	private static float CalculateMatchRatio(int[] current, int[] target, bool[]? visibility)
	{
		int matched = 0;
		int total = 0;
		int count = Math.Min(current.Length, target.Length);
		for (int index = 0; index < count; index++)
		{
			if (visibility != null && (index >= visibility.Length || !visibility[index]))
			{
				continue;
			}

			total++;
			if (current[index] == target[index])
			{
				matched++;
			}
		}

		return total > 0 ? matched / (float)total : 1f;
	}

	private static float CalculateWaterMatchRatio(byte[] currentModes, float[] currentFields, byte[] targetModes, float[] targetFields)
	{
		int matched = 0;
		int count = Math.Min(currentModes.Length, targetModes.Length);
		for (int index = 0; index < count; index++)
		{
			bool targetWater = targetModes[index] > 0;
			bool currentWater = currentModes[index] > 0;
			if (targetWater != currentWater)
			{
				continue;
			}

			if (!targetWater)
			{
				matched++;
				continue;
			}

			float targetField = index < targetFields.Length && targetFields[index] > 0.001f ? targetFields[index] : 0.9f;
			float currentField = index < currentFields.Length && currentFields[index] > 0.001f ? currentFields[index] : 0.9f;
			if (MathF.Abs(targetField - currentField) <= 0.06f)
			{
				matched++;
			}
		}

		return count > 0 ? matched / (float)count : 1f;
	}

	private static int CountMissingProps(List<MapPlacedProp> placedProps, List<MapPlacedProp> targetProps)
	{
		int missing = 0;
		var unmatched = new List<MapPlacedProp>(placedProps);
		for (int targetIndex = 0; targetIndex < targetProps.Count; targetIndex++)
		{
			MapPlacedProp targetProp = targetProps[targetIndex];
			int bestIndex = -1;
			float bestDistance = float.MaxValue;
			for (int index = 0; index < unmatched.Count; index++)
			{
				MapPlacedProp candidate = unmatched[index];
				if (!string.Equals(candidate.TemplateId, targetProp.TemplateId, StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}

				float deltaX = candidate.X - targetProp.X;
				float deltaZ = candidate.Z - targetProp.Z;
				float distance = MathF.Sqrt(deltaX * deltaX + deltaZ * deltaZ);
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

	private static void BuildLines(TerrainTutorialAnalysisReport report)
	{
		report.Lines.Add(report.SummaryLine);
		report.Lines.Add($"  events: total={report.EventCount} patches={report.PatchCount} tool_adjust={report.ToolAdjustmentCount} module={report.ModuleSwitchCount} props={report.PropCount} camera_rotate={report.CameraRotationCount}");
		report.Lines.Add($"  config_changes_per_patch={report.ConfigChangesPerPatch:F2}");
		report.Lines.Add($"  time: predicted={report.PredictedVideoSeconds:F2}s recorded={(report.RecordedVideoSeconds.HasValue ? report.RecordedVideoSeconds.Value.ToString("F2", CultureInfo.InvariantCulture) + "s" : "n/a")}");
		report.Lines.Add($"  tools: {string.Join(", ", report.PatchCounts.Select(pair => $"{pair.Key}={pair.Value}"))}");
		report.Lines.Add($"  movement: mean={report.MeanTravelWorld:F2} median={report.MedianTravelWorld:F2} p99={report.P99TravelWorld:F2} max={report.MaximumTravelWorld:F2} far={report.FarJumpCount} same_point={report.SamePointRepeatCount}");
		report.Lines.Add($"  scan: longest_unit_step_run={report.LongestUnitStepRun} runs_ge_8={report.UnitStepRunsAtLeastEight}");
		report.Lines.Add($"  writes: rewrite_amplification={report.RewriteAmplification:F2}x hidden={report.HiddenWrites} wrong_visible={report.WrongVisibleSideEffectWrites} overwrite_correct={report.OverwriteCorrectSideEffectWrites} hidden_only_events={report.HiddenOnlyEvents}");
		report.Lines.Add($"  visible_error: height_max={report.MaximumHeightError:F3} ground={report.GroundMatchRatio:P2} visible_ground={report.VisibleGroundMatchRatio:P2} visible_cliff={report.VisibleCliffMatchRatio:P2} water={report.WaterMatchRatio:P2} props_missing={report.MissingProps}");
		report.Lines.Add(report.Passed ? "  result=PASS" : "  result=FAIL");
	}

	private static double? TryFindRecordedVideoSeconds(string folder, string harnessFolder, string mapName)
	{
		string? directory = Directory.Exists(folder) ? folder : null;
		for (int depth = 0; depth < 2 && !string.IsNullOrEmpty(directory); depth++)
		{
			if (!Directory.Exists(directory))
			{
				break;
			}

			string candidate = Path.Combine(directory, mapName + "_terrain_tutorial.mp4");
			if (File.Exists(candidate))
			{
				return TryReadMp4DurationSeconds(candidate);
			}

			string[] files = Directory.GetFiles(directory, "*.mp4");
			if (files.Length > 0)
			{
				return TryReadMp4DurationSeconds(files[0]);
			}

			directory = Directory.GetParent(directory)?.FullName;
		}

		return null;
	}

	private static double? TryReadMp4DurationSeconds(string path)
	{
		try
		{
			using FileStream stream = File.OpenRead(path);
			long length = stream.Length;
			long position = 0;
			var header = new byte[16];
			while (position + 8 <= length)
			{
				stream.Position = position;
				int headerBytes = stream.Read(header, 0, header.Length);
				if (headerBytes < 8)
				{
					break;
				}

				ulong size = ReadUInt32BigEndian(header, 0);
				string type = System.Text.Encoding.ASCII.GetString(header, 4, 4);
				int contentOffset = 8;
				if (size == 1)
				{
					if (headerBytes < 16)
					{
						break;
					}

					size = ReadUInt64BigEndian(header, 8);
					contentOffset = 16;
				}
				else if (size == 0)
				{
					size = (ulong)(length - position);
				}

				if (size < (ulong)contentOffset || position + (long)size > length)
				{
					break;
				}

				if (type == "moov")
				{
					long contentLength = (long)size - contentOffset;
					if (contentLength > 64L * 1024 * 1024)
					{
						return null;
					}

					var moov = new byte[contentLength];
					stream.Position = position + contentOffset;
					int readTotal = 0;
					while (readTotal < moov.Length)
					{
						int read = stream.Read(moov, readTotal, moov.Length - readTotal);
						if (read <= 0)
						{
							break;
						}

						readTotal += read;
					}

					return readTotal == moov.Length ? FindMvhdDuration(moov, 0, moov.Length) : null;
				}

				position += (long)size;
			}
		}
		catch (IOException)
		{
			return null;
		}
		catch (UnauthorizedAccessException)
		{
			return null;
		}

		return null;
	}

	private static double? FindMvhdDuration(byte[] bytes, int start, int end)
	{
		int index = start;
		while (index + 8 <= end)
		{
			int size = (bytes[index] << 24) | (bytes[index + 1] << 16) | (bytes[index + 2] << 8) | bytes[index + 3];
			string type = System.Text.Encoding.ASCII.GetString(bytes, index + 4, 4);
			if (size < 8)
			{
				break;
			}

			if (type == "mvhd" && index + size <= bytes.Length && index + 32 <= bytes.Length)
			{
				int version = bytes[index + 8];
				if (version == 1 && index + 36 <= bytes.Length)
				{
					uint timescale = ReadUInt32BigEndian(bytes, index + 28);
					ulong duration = ReadUInt64BigEndian(bytes, index + 32);
					return timescale > 0 ? duration / (double)timescale : null;
				}

				uint shortTimescale = ReadUInt32BigEndian(bytes, index + 20);
				uint shortDuration = ReadUInt32BigEndian(bytes, index + 24);
				return shortTimescale > 0 ? shortDuration / (double)shortTimescale : null;
			}

			if (type == "trak" || type == "mdia" || type == "minf" || type == "stbl" || type == "udta")
			{
				double? nested = FindMvhdDuration(bytes, index + 8, Math.Min(end, index + size));
				if (nested.HasValue)
				{
					return nested;
				}
			}

			index += size;
		}

		return null;
	}

	private static uint ReadUInt32BigEndian(byte[] bytes, int index)
	{
		return ((uint)bytes[index] << 24) | ((uint)bytes[index + 1] << 16) | ((uint)bytes[index + 2] << 8) | bytes[index + 3];
	}

	private static ulong ReadUInt64BigEndian(byte[] bytes, int index)
	{
		return ((ulong)ReadUInt32BigEndian(bytes, index) << 32) | ReadUInt32BigEndian(bytes, index + 4);
	}

	private static void IncrementCount(SortedDictionary<string, int> counts, string key)
	{
		if (counts.TryGetValue(key, out int count))
		{
			counts[key] = count + 1;
		}
		else
		{
			counts[key] = 1;
		}
	}

	private static float[] FitFloatArray(float[] source, int length, float defaultValue)
	{
		var result = new float[length];
		if (defaultValue != 0f)
		{
			Array.Fill(result, defaultValue);
		}

		Array.Copy(source, result, Math.Min(source.Length, length));
		return result;
	}

	private static int[] FitIntArray(int[] source, int length, int defaultValue)
	{
		var result = new int[length];
		if (defaultValue != 0)
		{
			Array.Fill(result, defaultValue);
		}

		Array.Copy(source, result, Math.Min(source.Length, length));
		return result;
	}

	private static byte[] FitByteArray(byte[] source, int length, byte defaultValue)
	{
		var result = new byte[length];
		if (defaultValue != 0)
		{
			Array.Fill(result, defaultValue);
		}

		Array.Copy(source, result, Math.Min(source.Length, length));
		return result;
	}

	private static bool[] FitBoolArray(bool[] source, int length, bool defaultValue)
	{
		var result = new bool[length];
		if (defaultValue)
		{
			Array.Fill(result, defaultValue);
		}

		Array.Copy(source, result, Math.Min(source.Length, length));
		return result;
	}
}
