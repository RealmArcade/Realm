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
using FileAccess = Godot.FileAccess;

namespace Realm.Client.Services;

public class MapPropertiesLoader
{
	public void LoadMapProperties(Entity worldEntity, string path)
	{
		if (!FileAccess.FileExists(path))
		{
			return;
		}

		using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
		if (file == null)
		{
			return;
		}

		if (GameContext.World is not { } world) return;

		try
		{
			string jsonText = file.GetAsText();
			using var jsonDoc = JsonDocument.Parse(jsonText);

			if (jsonDoc.RootElement.TryGetProperty("MapProperties", out var mapProps))
			{
				ProcessMapProperties(world, worldEntity, mapProps);
				ApplySkybox(mapProps);
			}

			ApplyLobbyShroudOverride(worldEntity);

			if (jsonDoc.RootElement.TryGetProperty("CustomEnvironmentPresets", out var presetsProp) && presetsProp.ValueKind == JsonValueKind.Array)
			{
				ProcessCustomEnvironmentPresets(presetsProp);
			}

			if (jsonDoc.RootElement.TryGetProperty("DefaultEnvironmentPreset", out var defaultPresetProp) && defaultPresetProp.ValueKind == JsonValueKind.String)
			{
				ProcessDefaultEnvironmentPreset(defaultPresetProp);
			}
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[MapPropertiesLoader] Failed to load map properties: {ex.Message}");
		}
	}

	private static void ProcessMapProperties(EcsWorld world, Entity worldEntity, JsonElement mapProps)
	{
		TryUpdateCameraBounds(world, worldEntity, mapProps);
		TryUpdateShroud(world, worldEntity, mapProps);
		TryUpdateWeather(world, worldEntity, mapProps);
	}

	/// <summary>
	///     Draws the map under the sky it names. Without this a map's skybox only reached the screen when an author picked
	///     it in the settings dialog, because nothing else ever applied the path the map stores.
	/// </summary>
	/// <param name="mapProps">The map's own properties from its metadata.</param>
	private static void ApplySkybox(JsonElement mapProps)
	{
		if (!mapProps.TryGetProperty("SkyboxPath", out var skyboxProp)) return;

		string skyboxPath = skyboxProp.ValueKind == JsonValueKind.String ? skyboxProp.GetString() ?? string.Empty : string.Empty;
		GameContext.Host?.SetSkyboxTexture(skyboxPath);
	}

	private static void TryUpdateCameraBounds(EcsWorld world, Entity worldEntity, JsonElement mapProps)
	{
		if (mapProps.TryGetProperty("CameraBoundsLeft", out var leftProp) && leftProp.ValueKind == JsonValueKind.Number)
		{
			world.Mutate<CameraState>(worldEntity, (ref CameraState s) => s.LimitLeft = (float)leftProp.GetDouble());
		}

		if (mapProps.TryGetProperty("CameraBoundsRight", out var rightProp) && rightProp.ValueKind == JsonValueKind.Number)
		{
			world.Mutate<CameraState>(worldEntity, (ref CameraState s) => s.LimitRight = (float)rightProp.GetDouble());
		}

		if (mapProps.TryGetProperty("CameraBoundsTop", out var topProp) && topProp.ValueKind == JsonValueKind.Number)
		{
			world.Mutate<CameraState>(worldEntity, (ref CameraState s) => s.LimitTop = (float)topProp.GetDouble());
		}

		if (mapProps.TryGetProperty("CameraBoundsBottom", out var bottomProp) && bottomProp.ValueKind == JsonValueKind.Number)
		{
			world.Mutate<CameraState>(worldEntity, (ref CameraState s) => s.LimitBottom = (float)bottomProp.GetDouble());
		}
	}

	private static void TryUpdateShroud(EcsWorld world, Entity worldEntity, JsonElement mapProps)
	{
		if (!mapProps.TryGetProperty("ShroudType", out var shroudTypeProp)) return;
		if (shroudTypeProp.ValueKind != JsonValueKind.String)
		{
			GD.PushError("[MapPropertiesLoader] ShroudType must be the string None, Partial, or Full.");
			return;
		}

		string shroudType = shroudTypeProp.GetString() ?? string.Empty;
		if (!TryParseShroudVisibilityMode(shroudType, out ShroudVisibilityMode mode))
		{
			GD.PushError($"[MapPropertiesLoader] Unknown ShroudType '{shroudType}'. Expected None, Partial, or Full.");
			return;
		}

		world.Mutate<ShroudState>(worldEntity, (ref ShroudState s) => s.VisibilityMode = mode);
	}

	/// <summary>
	///     Applies the shroud mode the lobby's host configured, which a host sets to play a map it holds with vision
	///     limited, or with the whole board revealed, rather than with the mode the map itself states.
	/// </summary>
	/// <param name="worldEntity">The world whose visibility is being set.</param>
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

	/// <summary>
	///     Reads the shroud mode a map's properties state, so a lobby can show what a board plays before anyone has said
	///     anything about it: the mode is the one the map's own metadata names, and a map that names none answers
	///     <see cref="MatchShroudMode.FromMap" />.
	/// </summary>
	/// <param name="mapName">The map whose properties are read, or nothing when no map is known.</param>
	/// <returns>The mode the map states, or <see cref="MatchShroudMode.FromMap" />.</returns>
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

	private static void TryUpdateWeather(EcsWorld world, Entity worldEntity, JsonElement mapProps)
	{
		if (mapProps.TryGetProperty("WeatherType", out var weatherProp) && weatherProp.ValueKind == JsonValueKind.String)
		{
			string val = weatherProp.GetString() ?? "clear";
			world.Mutate<WeatherState>(worldEntity, (ref WeatherState s) => s.CurrentWeather = val);
		}
	}

	private void ProcessCustomEnvironmentPresets(JsonElement presetsProp)
	{
		var presets = JsonSerializer.Deserialize<List<EnvironmentPresetConfig>>(presetsProp.GetRawText());
		if (presets == null || presets.Count == 0)
		{
			return;
		}

		GameContext.EnvironmentService?.LoadPresets(presets);
	}

	private void ProcessDefaultEnvironmentPreset(JsonElement defaultPresetProp)
	{
		string defPreset = defaultPresetProp.GetString() ?? "day";
		if (GameContext.Host != null)
		{
			GameContext.EnvironmentService?.ApplyPresetById(defPreset);
		}
	}
}