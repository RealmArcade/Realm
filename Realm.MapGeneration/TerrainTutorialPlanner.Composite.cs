using System;
using System.Collections.Generic;

namespace Realm.MapGeneration;

public static partial class TerrainTutorialPlanner
{
	public static TerrainTutorialReplay BuildCompositeReplay(
		MapFolderTerrain finalMap,
		string mapName,
		int apm,
		double playbackSpeed = 1.0)
	{
		if (finalMap == null)
		{
			throw new ArgumentNullException(nameof(finalMap));
		}

		MapFolderTerrain intermediateMap = MapIntermediateConverter.CreateIntermediateTerrain(finalMap);
		MapFolderTerrain blankMap = MapIntermediateConverter.CreateBlankTerrain(finalMap);
		return BuildCompositeReplayCore(blankMap, intermediateMap, finalMap, mapName, apm, playbackSpeed);
	}

	public static TerrainTutorialReplay BuildCompositeReplay(
		string inputMapFolder,
		string intermediateMapFolder,
		string mapName,
		int apm,
		double playbackSpeed = 1.0)
	{
		MapIntermediateConverter.CreateIntermediateMap(inputMapFolder, intermediateMapFolder);
		MapFolderTerrain finalMap = MapFolderTerrainReader.Read(inputMapFolder);
		MapFolderTerrain intermediateMap = MapFolderTerrainReader.Read(intermediateMapFolder);
		MapFolderTerrain blankMap = MapIntermediateConverter.CreateBlankTerrain(finalMap);
		return BuildCompositeReplayCore(blankMap, intermediateMap, finalMap, mapName, apm, playbackSpeed);
	}

	private static TerrainTutorialReplay BuildCompositeReplayCore(
		MapFolderTerrain blankMap,
		MapFolderTerrain intermediateMap,
		MapFolderTerrain finalMap,
		string mapName,
		int apm,
		double playbackSpeed)
	{
		int clampedApm = Math.Clamp(apm, 30, 400);
		double actionDuration = Math.Max(0.05, 60.0 / clampedApm);
		double clampedPlaybackSpeed = Math.Clamp(playbackSpeed, 0.15, 20.0);
		intermediateMap.GroundVertexVisible = finalMap.GroundVertexVisible;
		intermediateMap.CliffVertexVisible = finalMap.CliffVertexVisible;
		ToolAccess intermediateAccess = ToolAccess.FromAllowedTools(MapReplayToolNames.QuantizedIntermediateTools);
		BuildResult first = BuildReplayCore(
			blankMap,
			intermediateMap,
			mapName,
			clampedApm,
			actionDuration,
			clampedPlaybackSpeed,
			intermediateAccess,
			null);
		BuildResult second = BuildReplayCore(
			intermediateMap,
			finalMap,
			mapName,
			clampedApm,
			actionDuration,
			clampedPlaybackSpeed,
			ToolAccess.All,
			first);
		TerrainTutorialReplay replay = first.Replay;
		TerrainTutorialReplay secondReplay = second.Replay;
		replay.Events.AddRange(secondReplay.Events);
		replay.EstimatedScheduleSeconds += secondReplay.EstimatedScheduleSeconds;
		replay.EstimatedCursorGlideSeconds += secondReplay.EstimatedCursorGlideSeconds;
		replay.EstimatedUxPointerSeconds += secondReplay.EstimatedUxPointerSeconds;
		replay.EstimatedCameraPanSeconds += secondReplay.EstimatedCameraPanSeconds;
		replay.EstimatedCameraZoomSeconds += secondReplay.EstimatedCameraZoomSeconds;
		replay.EstimatedCameraRotationSeconds += secondReplay.EstimatedCameraRotationSeconds;
		replay.EstimatedVideoSeconds += secondReplay.EstimatedVideoSeconds;
		replay.PlannedUxAdjustmentCount += secondReplay.PlannedUxAdjustmentCount;
		replay.PlannedHotkeyAdjustmentCount += secondReplay.PlannedHotkeyAdjustmentCount;
		return replay;
	}
}
