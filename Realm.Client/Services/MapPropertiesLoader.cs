using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Realm.Ecs;
using Godot;
using Realm.Client.Core;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Terrain;
using Realm.Shared.Metadata;
using Realm.Shared.Services;

namespace Realm.Client.Services;

public class MapPropertiesLoader
{
	public void LoadMapProperties(Entity worldEntity, string path)
	{
		if (string.IsNullOrEmpty(path)) return;

		string metadataPath = path.StartsWith("res://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("user://", StringComparison.OrdinalIgnoreCase)
			? ProjectSettings.GlobalizePath(path)
			: path;

		if (!File.Exists(metadataPath))
		{
			return;
		}

		if (GameContext.World is not { } world) return;

		try
		{
			MapMetadata metadata = MapFileService.LoadMetadata(metadataPath);
			MapInfoMetadata mapProperties = metadata.MapProperties ?? new MapInfoMetadata();

			ProcessMapProperties(world, worldEntity, mapProperties);
			ApplySkybox(mapProperties);
			ApplyScreenShaders(metadataPath, mapProperties);

			ApplyLobbyShroudOverride(worldEntity);

			ProcessCustomEnvironmentPresets(metadata.CustomEnvironmentPresets);
			ProcessDefaultEnvironmentPreset(metadata.DefaultEnvironmentPreset);
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[MapPropertiesLoader] Failed to load map properties: {ex.Message}");
		}
	}

	private static void ProcessMapProperties(EcsWorld world, Entity worldEntity, MapInfoMetadata mapProperties)
	{
		TryUpdateCameraBounds(world, worldEntity, mapProperties);
		TryUpdateShroud(world, worldEntity, mapProperties);
		TryUpdateWeather(world, worldEntity, mapProperties);
	}

	private static void ApplySkybox(MapInfoMetadata mapProperties)
	{
		if (mapProperties.SkyboxPath is not { } skyboxPath) return;

		GameContext.Host?.SetSkyboxTexture(skyboxPath);
	}

	private static void ApplyScreenShaders(string metadataPath, MapInfoMetadata mapProperties)
	{
		if (GameContext.SessionState.IsMapEditorMode)
		{
			GameContext.ScreenShaderService.Clear();
			return;
		}

		string mapDirectory = Path.GetDirectoryName(metadataPath) ?? string.Empty;
		GameContext.ScreenShaderService.ApplyForMap(GameContext.Host, mapDirectory, mapProperties);
	}

	private static void TryUpdateCameraBounds(EcsWorld world, Entity worldEntity, MapInfoMetadata mapProperties)
	{
		if (mapProperties.CameraBoundsLeft is float left)
		{
			world.Mutate<CameraState>(worldEntity, (ref CameraState s) => s.LimitLeft = left);
		}

		if (mapProperties.CameraBoundsRight is float right)
		{
			world.Mutate<CameraState>(worldEntity, (ref CameraState s) => s.LimitRight = right);
		}

		if (mapProperties.CameraBoundsTop is float top)
		{
			world.Mutate<CameraState>(worldEntity, (ref CameraState s) => s.LimitTop = top);
		}

		if (mapProperties.CameraBoundsBottom is float bottom)
		{
			world.Mutate<CameraState>(worldEntity, (ref CameraState s) => s.LimitBottom = bottom);
		}
	}

	private static void TryUpdateShroud(EcsWorld world, Entity worldEntity, MapInfoMetadata mapProperties)
	{
		if (mapProperties.ShroudType is not { } shroudTypeProp) return;

		string shroudType = shroudTypeProp;
		if (!TryParseShroudVisibilityMode(shroudType, out ShroudVisibilityMode mode))
		{
			GD.PushError($"[MapPropertiesLoader] Unknown ShroudType '{shroudType}'. Expected None, Partial, or Full.");
			return;
		}

		world.Mutate<ShroudState>(worldEntity, (ref ShroudState s) => s.VisibilityMode = mode);
	}

	private static void ApplyLobbyShroudOverride(Entity worldEntity)
	{
		if (worldEntity == Entity.Null) return;

		MatchShroudMode mode = GameContext.Lobby?.ShroudMode ?? MatchShroudMode.FromMap;
		if (mode == MatchShroudMode.FromMap) return;

		ShroudVisibilityMode visibilityMode = mode switch
		{
			MatchShroudMode.None => ShroudVisibilityMode.None,
			MatchShroudMode.Partial => ShroudVisibilityMode.Partial,
			_ => ShroudVisibilityMode.Full
		};

		GameContext.World.Mutate<ShroudState>(worldEntity, (ref ShroudState s) => s.VisibilityMode = visibilityMode);
	}

	public static MatchShroudMode ReadMapShroudMode(string? mapName)
	{
		if (string.IsNullOrWhiteSpace(mapName)) return MatchShroudMode.FromMap;

		try
		{
			string? mapDirectory = GameHost.ResolveMapDirectory(mapName);
			if (string.IsNullOrEmpty(mapDirectory)) return MatchShroudMode.FromMap;

			MapMetadata metadata = MapFileService.LoadMetadata(mapDirectory);
			string? shroudType = metadata.MapProperties?.ShroudType;
			if (string.IsNullOrWhiteSpace(shroudType)) return MatchShroudMode.FromMap;

			if (!TryParseShroudVisibilityMode(shroudType, out ShroudVisibilityMode mode)) return MatchShroudMode.FromMap;

			return mode switch
			{
				ShroudVisibilityMode.None => MatchShroudMode.None,
				ShroudVisibilityMode.Partial => MatchShroudMode.Partial,
				_ => MatchShroudMode.Full
			};
		}
		catch (Exception exception) when (exception is System.IO.IOException or JsonException or InvalidDataException)
		{
			return MatchShroudMode.FromMap;
		}
	}

	private static bool TryParseShroudVisibilityMode(string shroudType, out ShroudVisibilityMode mode)
	{
		if (shroudType == "Full")
		{
			mode = ShroudVisibilityMode.Full;
			return true;
		}

		if (shroudType == "Partial")
		{
			mode = ShroudVisibilityMode.Partial;
			return true;
		}

		if (shroudType == "None")
		{
			mode = ShroudVisibilityMode.None;
			return true;
		}

		mode = ShroudVisibilityMode.Full;
		return false;
	}

	private static void TryUpdateWeather(EcsWorld world, Entity worldEntity, MapInfoMetadata mapProperties)
	{
		if (mapProperties.WeatherType is not { } weatherType) return;

		world.Mutate<WeatherState>(worldEntity, (ref WeatherState s) => s.CurrentWeather = weatherType);
	}

	private void ProcessCustomEnvironmentPresets(List<EnvironmentPresetConfig>? presets)
	{
		if (presets == null || presets.Count == 0)
		{
			return;
		}

		GameContext.EnvironmentService?.LoadPresets(presets);
	}

	private void ProcessDefaultEnvironmentPreset(string? defaultPreset)
	{
		if (defaultPreset == null)
		{
			return;
		}

		if (GameContext.Host != null)
		{
			GameContext.EnvironmentService?.ApplyPresetById(defaultPreset);
		}
	}
}
