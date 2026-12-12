using System;
using System.Collections.Generic;
using System.Linq;
using Realm.Ecs;
using Godot;
using Realm.Client.Core;
using Realm.Client.UI;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Terrain;
using Realm.Ecs.Services;
using Environment = Godot.Environment;

namespace Realm.Client.Services;

public class EnvironmentService
{
	public void SetActiveWaterProfileIndex(byte index)
	{
		if (GameContext.Host != null)
		{
			GameContext.Host.ActiveWaterProfileIndex = index;
		}
	}

	public float TimeOfDayCycleDuration { get; set; } = 90f;
	public float TuneHeightBlendSoftness { get; set; } = 0.04f;
	public float TuneBlendNoiseStrength { get; set; } = 0.22f;
	public float TuneBlendNoiseScale { get; set; } = 0.22f;

	private readonly List<EnvironmentPresetConfig> _presets = new();
	private string _currentPresetId = "day";
	private string _targetPresetId = "day";
	private bool _isTransitioning = false;
	private float _transitionDuration = 0f;
	private float _transitionElapsed = 0f;

	private LiveEnvironmentState _currentState;
	private LiveEnvironmentState _fromState;
	private LiveEnvironmentState _toState;
	private bool _stateInitialized;

	private readonly WeatherParticleEffects _weatherEffects = new();

	public EnvironmentService()
	{
		LoadPresets(null);
		if (_presets.Count > 0)
		{
			_currentState = ConvertPresetToState(_presets[0]);
			_currentPresetId = _presets[0].Id;
		}
	}

	public void LoadPresets(IEnumerable<EnvironmentPresetConfig>? presets)
	{
		_presets.Clear();
		if (presets != null)
		{
			foreach (var p in presets)
			{
				_presets.Add(p.Clone());
			}
		}

		if (_presets.Count == 0)
		{
			_presets.AddRange(EnvironmentPresetConfig.CreateDefaultPresets());
		}
	}

	public IReadOnlyList<EnvironmentPresetConfig> GetPresets() => _presets;

	public EnvironmentPresetConfig? GetPreset(string id)
	{
		return _presets.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
	}

	public string GetCurrentPresetId() => _currentPresetId;

	public bool IsTransitioning => _isTransitioning;

	private LiveEnvironmentState ConvertPresetToState(EnvironmentPresetConfig preset)
	{
		return new LiveEnvironmentState
		{
			SunPitch = preset.SunPitch,
			SunYaw = preset.SunYaw,
			SunEnergy = preset.SunEnergy,
			SunColor = preset.GetSunColor(),
			ShadowBias = preset.ShadowBias,
			ShadowNormalBias = preset.ShadowNormalBias,
			AmbientEnergy = preset.AmbientEnergy,
			AmbientColor = preset.GetAmbientColor(),
			FogEnabled = preset.FogEnabled,
			FogDensity = preset.FogDensity,
			FogColor = preset.GetFogColor(),
			SkyHorizonColor = preset.GetSkyHorizonColor(),
			SkyZenithColor = preset.GetSkyZenithColor(),
			SkyGradientHeight = preset.SkyGradientHeight,
			SkyCloudCoverage = preset.SkyCloudCoverage,
			SkyCloudSoftness = preset.SkyCloudSoftness,
			SkyCloudOpacity = preset.SkyCloudOpacity,
			SkyCloudScale = preset.SkyCloudScale,
			SkyCloudSpeed = preset.SkyCloudSpeed,
			SkyCloudShadowColor = preset.GetSkyCloudShadowColor(),
			SkyCloudColor = preset.GetSkyCloudColor(),
			SkyCloudSunTint = preset.SkyCloudSunTint,
			SkySunGlow = preset.SkySunGlow,
			SkySunHalo = preset.SkySunHalo,
			SkyHorizonHazeColor = preset.GetSkyHorizonHazeColor(),
			SkyHazeStrength = preset.SkyHazeStrength,
			SsaoEnabled = preset.SsaoEnabled,
			SsaoRadius = preset.SsaoRadius,
			SsaoIntensity = preset.SsaoIntensity,
			SsaoDetail = preset.SsaoDetail,
			TonemapExposure = preset.TonemapExposure,
			AdjustmentContrast = preset.AdjustmentContrast,
			AdjustmentSaturation = preset.AdjustmentSaturation,
			GlowIntensity = preset.GlowIntensity,
			GlowBloom = preset.GlowBloom,
			GlowStrength = preset.GlowStrength,
			CharacterFillEnergy = preset.CharacterFillEnergy,
			WeatherType = preset.WeatherType ?? "clear"
		};
	}

	private static Node3D? GetEnvironmentHost() => WeatherParticleEffects.GetEnvironmentHost();

	public void ApplyPreset(EnvironmentPresetConfig preset)
	{
		_isTransitioning = false;
		_currentPresetId = preset.Id;
		_targetPresetId = preset.Id;
		_currentState = ConvertPresetToState(preset);
		_stateInitialized = true;
		ApplyStateToHost(GetEnvironmentHost(), _currentState);

		SetCurrentWeather(preset.WeatherType ?? "clear");
		SetBaseFogDensity(preset.BaseFogDensity);
		ApplyWeatherVisuals(preset.WeatherType ?? "clear", preset.RainParticleDensity);
	}

	public void ApplyPresetById(string presetId)
	{
		var preset = GetPreset(presetId) ?? _presets.FirstOrDefault();
		if (preset != null)
		{
			ApplyPreset(preset);
		}
	}

	public void TransitionToPreset(string presetId, float durationSeconds)
	{
		var targetPreset = GetPreset(presetId);
		if (targetPreset == null)
		{
			targetPreset = _presets.FirstOrDefault(p => string.Equals(p.Id, "day", StringComparison.OrdinalIgnoreCase)) ?? _presets.FirstOrDefault();
		}

		if (targetPreset == null) return;

		if (durationSeconds <= 0.001f)
		{
			ApplyPreset(targetPreset);
			return;
		}

		_fromState = _currentState;
		_toState = ConvertPresetToState(targetPreset);
		_targetPresetId = targetPreset.Id;
		_transitionDuration = durationSeconds;
		_transitionElapsed = 0f;
		_isTransitioning = true;
	}

	public void UpdateTransition(float delta)
	{
		if (!_isTransitioning) return;

		_transitionElapsed += delta;
		float t = Mathf.Clamp(_transitionElapsed / _transitionDuration, 0f, 1f);

		_currentState.SunPitch = Mathf.RadToDeg(Mathf.LerpAngle(Mathf.DegToRad(_fromState.SunPitch), Mathf.DegToRad(_toState.SunPitch), t));
		_currentState.SunYaw = Mathf.RadToDeg(Mathf.LerpAngle(Mathf.DegToRad(_fromState.SunYaw), Mathf.DegToRad(_toState.SunYaw), t));
		_currentState.SunEnergy = Mathf.Lerp(_fromState.SunEnergy, _toState.SunEnergy, t);
		_currentState.SunColor = _fromState.SunColor.Lerp(_toState.SunColor, t);
		_currentState.ShadowBias = Mathf.Lerp(_fromState.ShadowBias, _toState.ShadowBias, t);
		_currentState.ShadowNormalBias = Mathf.Lerp(_fromState.ShadowNormalBias, _toState.ShadowNormalBias, t);

		_currentState.AmbientEnergy = Mathf.Lerp(_fromState.AmbientEnergy, _toState.AmbientEnergy, t);
		_currentState.AmbientColor = _fromState.AmbientColor.Lerp(_toState.AmbientColor, t);

		_currentState.FogEnabled = _toState.FogEnabled || _fromState.FogEnabled;
		_currentState.FogDensity = Mathf.Lerp(_fromState.FogDensity, _toState.FogDensity, t);
		_currentState.FogColor = _fromState.FogColor.Lerp(_toState.FogColor, t);
		LerpSkyShading(ref _currentState, _fromState, _toState, t);
		_stateInitialized = true;

		_currentState.SsaoEnabled = _toState.SsaoEnabled;
		_currentState.SsaoRadius = Mathf.Lerp(_fromState.SsaoRadius, _toState.SsaoRadius, t);
		_currentState.SsaoIntensity = Mathf.Lerp(_fromState.SsaoIntensity, _toState.SsaoIntensity, t);
		_currentState.SsaoDetail = Mathf.Lerp(_fromState.SsaoDetail, _toState.SsaoDetail, t);

		_currentState.TonemapExposure = Mathf.Lerp(_fromState.TonemapExposure, _toState.TonemapExposure, t);
		_currentState.AdjustmentContrast = Mathf.Lerp(_fromState.AdjustmentContrast, _toState.AdjustmentContrast, t);
		_currentState.AdjustmentSaturation = Mathf.Lerp(_fromState.AdjustmentSaturation, _toState.AdjustmentSaturation, t);
		_currentState.GlowIntensity = Mathf.Lerp(_fromState.GlowIntensity, _toState.GlowIntensity, t);
		_currentState.GlowBloom = Mathf.Lerp(_fromState.GlowBloom, _toState.GlowBloom, t);
		_currentState.GlowStrength = Mathf.Lerp(_fromState.GlowStrength, _toState.GlowStrength, t);

		_currentState.CharacterFillEnergy = Mathf.Lerp(_fromState.CharacterFillEnergy, _toState.CharacterFillEnergy, t);

		Node3D? host = GetEnvironmentHost();
		ApplyStateToHost(host, _currentState);

		if (t >= 1.0f)
		{
			_isTransitioning = false;
			_currentPresetId = _targetPresetId;
			_currentState = _toState;
			SetCurrentWeather(_toState.WeatherType);
			var targetPreset = GetPreset(_targetPresetId);
			if (targetPreset != null)
			{
				SetBaseFogDensity(targetPreset.BaseFogDensity);
				ApplyWeatherVisuals(targetPreset.WeatherType ?? "clear", targetPreset.RainParticleDensity);
			}
		}
	}

	private Node3D? _cachedHost;
	private WorldEnvironment? _cachedWorldEnv;
	private DirectionalLight3D? _cachedSun;
	private DirectionalLight3D? _cachedFillLight;
	private GraphicsQuality? _lastAppliedEnvQuality;
	private GraphicsQuality? _lastAppliedSunQuality;

	private void EnsureHostNodesCached(Node3D host)
	{
		if (!ReferenceEquals(_cachedHost, host))
		{
			_cachedHost = host;
			_cachedWorldEnv = null;
			_cachedSun = null;
			_cachedFillLight = null;
			_lastAppliedEnvQuality = null;
			_lastAppliedSunQuality = null;
		}

		if (_cachedWorldEnv == null || !GodotObject.IsInstanceValid(_cachedWorldEnv))
		{
			_cachedWorldEnv = host.GetNodeOrNull<WorldEnvironment>("WorldEnvironment");
			_lastAppliedEnvQuality = null;
		}

		if (_cachedSun == null || !GodotObject.IsInstanceValid(_cachedSun))
		{
			_cachedSun = host.GetNodeOrNull<DirectionalLight3D>("DirectionalLight3D");
			_lastAppliedSunQuality = null;
		}

		if (_cachedFillLight == null || !GodotObject.IsInstanceValid(_cachedFillLight))
		{
			_cachedFillLight = host.GetNodeOrNull<Camera3D>("Camera3D")?.GetNodeOrNull<DirectionalLight3D>("CharacterFillLight");
		}
	}

	private void ApplyStateToHost(Node3D? host, LiveEnvironmentState state)
	{
		if (host == null || !GodotObject.IsInstanceValid(host)) return;

		EnsureHostNodesCached(host);
		ApplyWorldEnvironmentState(state);
		ApplySkyState(state);
		ApplySunState(state);
		ApplyFillLightState(state);
	}

	private void ApplySkyState(LiveEnvironmentState state)
	{
		var worldEnv = _cachedWorldEnv;
		if (worldEnv?.Environment == null) return;

		if (worldEnv.Environment.Sky?.SkyMaterial is not ShaderMaterial skyMaterial)
		{
			// A reloaded scene or a replaced environment can leave a sky that is not the map's, and then no skybox would
			// ever be drawn again. Rebuild the map's own sky before shading it.
			GameContext.Host?.SetupSkybox();
			if (worldEnv.Environment.Sky?.SkyMaterial is not ShaderMaterial rebuilt) return;
			skyMaterial = rebuilt;
		}

		ApplySkyParameters(skyMaterial, state);
	}

	/// <summary>
	///     Shading a sky means writing every value the sky shader reads, not only its two gradient colours, so a preset
	///     that styles its clouds or its sun is drawn the same way whether the sky was just built or is being updated.
	/// </summary>
	/// <param name="material">The sky material to write.</param>
	/// <param name="state">The lighting state to read the sky values from.</param>
	public void ApplySkyParameters(ShaderMaterial material, LiveEnvironmentState state)
	{
		if (material == null) return;

		material.SetShaderParameter("sky_horizon_color", state.SkyHorizonColor);
		material.SetShaderParameter("sky_zenith_color", state.SkyZenithColor);
		material.SetShaderParameter("sky_gradient_height", state.SkyGradientHeight);
		material.SetShaderParameter("sky_cloud_coverage", state.SkyCloudCoverage);
		material.SetShaderParameter("sky_cloud_softness", state.SkyCloudSoftness);
		material.SetShaderParameter("sky_cloud_opacity", state.SkyCloudOpacity);
		material.SetShaderParameter("sky_cloud_scale", state.SkyCloudScale);
		material.SetShaderParameter("sky_cloud_speed", state.SkyCloudSpeed);
		material.SetShaderParameter("sky_cloud_shadow_color", state.SkyCloudShadowColor);
		material.SetShaderParameter("sky_cloud_color", state.SkyCloudColor);
		material.SetShaderParameter("sky_cloud_sun_tint", state.SkyCloudSunTint);
		material.SetShaderParameter("sky_sun_glow", state.SkySunGlow);
		material.SetShaderParameter("sky_sun_halo", state.SkySunHalo);
		material.SetShaderParameter("sky_haze_color", state.SkyHorizonHazeColor);
		material.SetShaderParameter("sky_haze_strength", state.SkyHazeStrength);
	}

	/// <summary>
	///     Shades a sky that has just been built from the state in use, so a new skybox is drawn with the active preset's
	///     clouds, sun and haze rather than with the shader's own defaults.
	/// </summary>
	/// <param name="material">The freshly built sky material.</param>
	public void ApplyCurrentSkyParameters(ShaderMaterial material)
	{
		if (!_stateInitialized && _presets.Count > 0)
		{
			_currentState = ConvertPresetToState(_presets.FirstOrDefault(p => p.IsDefault) ?? _presets[0]);
			_stateInitialized = true;
		}

		ApplySkyParameters(material, _currentState);
	}

	private static void LerpSkyShading(ref LiveEnvironmentState state, in LiveEnvironmentState from, in LiveEnvironmentState to, float t)
	{
		state.SkyHorizonColor = from.SkyHorizonColor.Lerp(to.SkyHorizonColor, t);
		state.SkyZenithColor = from.SkyZenithColor.Lerp(to.SkyZenithColor, t);
		state.SkyGradientHeight = Mathf.Lerp(from.SkyGradientHeight, to.SkyGradientHeight, t);
		state.SkyCloudCoverage = Mathf.Lerp(from.SkyCloudCoverage, to.SkyCloudCoverage, t);
		state.SkyCloudSoftness = Mathf.Lerp(from.SkyCloudSoftness, to.SkyCloudSoftness, t);
		state.SkyCloudOpacity = Mathf.Lerp(from.SkyCloudOpacity, to.SkyCloudOpacity, t);
		state.SkyCloudScale = Mathf.Lerp(from.SkyCloudScale, to.SkyCloudScale, t);
		state.SkyCloudSpeed = Mathf.Lerp(from.SkyCloudSpeed, to.SkyCloudSpeed, t);
		state.SkyCloudShadowColor = from.SkyCloudShadowColor.Lerp(to.SkyCloudShadowColor, t);
		state.SkyCloudColor = from.SkyCloudColor.Lerp(to.SkyCloudColor, t);
		state.SkyCloudSunTint = Mathf.Lerp(from.SkyCloudSunTint, to.SkyCloudSunTint, t);
		state.SkySunGlow = Mathf.Lerp(from.SkySunGlow, to.SkySunGlow, t);
		state.SkySunHalo = Mathf.Lerp(from.SkySunHalo, to.SkySunHalo, t);
		state.SkyHorizonHazeColor = from.SkyHorizonHazeColor.Lerp(to.SkyHorizonHazeColor, t);
		state.SkyHazeStrength = Mathf.Lerp(from.SkyHazeStrength, to.SkyHazeStrength, t);
	}

	private void ApplyWorldEnvironmentState(LiveEnvironmentState state)
	{
		var worldEnv = _cachedWorldEnv;
		if (worldEnv == null || worldEnv.Environment == null) return;

		var env = worldEnv.Environment;
		env.AmbientLightSource = Environment.AmbientSource.Color;
		env.AmbientLightColor = state.AmbientColor;
		env.AmbientLightEnergy = state.AmbientEnergy;

		if (_lastAppliedEnvQuality != GameSettings.QualityIdx)
		{
			_lastAppliedEnvQuality = GameSettings.QualityIdx;
			GameSettings.ApplyEnvironmentQuality(env, GameSettings.QualityIdx);
		}

		if (GameSettings.QualityIdx > GraphicsQuality.Low)
		{
			env.SsaoEnabled = state.SsaoEnabled;
			env.SsaoRadius = state.SsaoRadius;
			env.SsaoIntensity = state.SsaoIntensity;
			env.SsaoDetail = state.SsaoDetail;

			env.GlowIntensity = state.GlowIntensity;
			env.GlowStrength = state.GlowStrength;
			env.GlowBloom = state.GlowBloom;
			env.GlowBlendMode = Environment.GlowBlendModeEnum.Additive;
		}

		env.TonemapExposure = state.TonemapExposure;
		env.AdjustmentContrast = state.AdjustmentContrast;
		env.AdjustmentSaturation = state.AdjustmentSaturation;

		string weather = state.WeatherType ?? "clear";
		bool isFogActive = WeatherEffectsEnabled && state.FogEnabled && (state.FogDensity > 0f || weather != "clear" || GetBaseFogDensity() > 0f);
		env.FogEnabled = isFogActive;
		env.FogLightColor = state.FogColor;
		env.FogDensity = isFogActive ? state.FogDensity : 0f;
	}

	private void ApplySunState(LiveEnvironmentState state)
	{
		var sun = _cachedSun;
		if (sun == null || !GodotObject.IsInstanceValid(sun)) return;

		sun.DirectionalShadowBlendSplits = true;
		sun.DirectionalShadowFadeStart = 0.8f;
		sun.ShadowBias = state.ShadowBias;
		sun.ShadowNormalBias = state.ShadowNormalBias;
		sun.LightColor = state.SunColor;
		sun.LightEnergy = state.SunEnergy;
		sun.LightSpecular = 0.5f;

		Vector3 currentRot = sun.RotationDegrees;
		if (Mathf.Abs(currentRot.X - state.SunPitch) > 0.05f || Mathf.Abs(currentRot.Y - state.SunYaw) > 0.05f || Mathf.Abs(currentRot.Z) > 0.05f)
		{
			sun.RotationDegrees = new Vector3(state.SunPitch, state.SunYaw, 0f);
		}

		if (_lastAppliedSunQuality != GameSettings.QualityIdx)
		{
			_lastAppliedSunQuality = GameSettings.QualityIdx;
			GameSettings.ApplyDirectionalLightQuality(sun, GameSettings.QualityIdx);
		}
	}

	private void ApplyFillLightState(LiveEnvironmentState state)
	{
		var fillLight = _cachedFillLight;
		if (fillLight == null || !GodotObject.IsInstanceValid(fillLight)) return;

		fillLight.LightColor = state.AmbientColor.Lerp(Colors.White, 0.45f);
		fillLight.LightEnergy = state.CharacterFillEnergy;
	}

	private Entity FindWorldEntity()
	{
		if (GameContext.Simulation.WorldEntity != Entity.Null && GameContext.World != null && GameContext.World.IsAlive(GameContext.Simulation.WorldEntity))
		{
			return GameContext.Simulation.WorldEntity;
		}

		return Entity.Null;
	}

	public string GetCurrentWeather()
	{
		var worldEntity = FindWorldEntity();
		if (GameContext.World is { } world && worldEntity != Entity.Null
		                              && world.IsAlive(worldEntity) && world.Has<WeatherState>(worldEntity))
		{
			return world.Get<WeatherState>(worldEntity).CurrentWeather;
		}

		return "clear";
	}

	public void SetCurrentWeather(string weather)
	{
		var worldEntity = FindWorldEntity();
		if (GameContext.World is { } world && worldEntity != Entity.Null
		                              && world.IsAlive(worldEntity) && world.Has<WeatherState>(worldEntity))
		{
			ref var state = ref world.Get<WeatherState>(worldEntity);
			state.CurrentWeather = weather;
		}
	}

	public float GetBaseFogDensity()
	{
		var worldEntity = FindWorldEntity();
		if (GameContext.World is { } world && worldEntity != Entity.Null
		                              && world.IsAlive(worldEntity) && world.Has<WeatherState>(worldEntity))
		{
			return world.Get<WeatherState>(worldEntity).BaseFogDensity;
		}

		return 0f;
	}

	public void SetBaseFogDensity(float density)
	{
		var worldEntity = FindWorldEntity();
		if (GameContext.World is { } world && worldEntity != Entity.Null
		                              && world.IsAlive(worldEntity) && world.Has<WeatherState>(worldEntity))
		{
			ref var state = ref world.Get<WeatherState>(worldEntity);
			state.BaseFogDensity = density;
		}
	}

	public void UpdateEnvironmentalFog(Camera3D camera3D, WorldEnvironment worldEnv)
	{
		if (worldEnv?.Environment == null) return;

		var env = worldEnv.Environment;
		bool enableFog = ShouldEnableFog();

		if (!enableFog)
		{
			if (env.FogEnabled)
			{
				env.FogEnabled = false;
			}
			return;
		}

		if (!env.FogEnabled)
		{
			env.FogEnabled = true;
		}

		if (env.FogLightColor != _currentState.FogColor)
		{
			env.FogLightColor = _currentState.FogColor;
		}

		float targetDensity = CalculateFogDensity(camera3D, GetBaseFogDensity());
		if (Mathf.Abs(env.FogDensity - targetDensity) > 0.00001f)
		{
			env.FogDensity = targetDensity;
		}
	}

	private bool ShouldEnableFog()
	{
		if (!WeatherEffectsEnabled) return false;
		if (!_currentState.FogEnabled) return false;
		if (GetCurrentWeather() != "clear") return true;
		if (GetBaseFogDensity() > 0f) return true;
		return _currentState.FogDensity > 0f;
	}

	private float CalculateFogDensity(Camera3D camera3D, float baseFogDensity)
	{
		if (camera3D is not { } camera || !GodotObject.IsInstanceValid(camera) || baseFogDensity <= 0f)
		{
			return _currentState.FogDensity;
		}

		float height = camera.GlobalPosition.Y;
		float scale = 18.0f / Mathf.Max(8.0f, height);
		float scaledDensity = baseFogDensity * scale;

		if (_currentState.FogDensity > 0f)
		{
			return Mathf.Max(_currentState.FogDensity * scale, scaledDensity);
		}

		return scaledDensity;
	}

	public void ApplyWeatherVisuals(string weatherType, int particleDensity = 0) => _weatherEffects.ApplyWeatherVisuals(weatherType, particleDensity);

	public void UpdateWeatherParticlePosition(Camera3D? camera) => _weatherEffects.UpdateWeatherParticlePosition(camera);

	public void SyncWeatherEffectsWithSettings()
	{
		Node3D? targetHost = GetEnvironmentHost();

		if (!WeatherEffectsEnabled)
		{
			Cleanup();
			DisableAtmosphericFog(targetHost);
			return;
		}

		string weather = GetCurrentWeather();
		var settings = GetWeatherSettings(weather);
		if (targetHost != null) ApplyWeatherToTarget(targetHost, weather, settings.ParticleDensity);
	}

	private static void DisableAtmosphericFog(Node3D? targetHost)
	{
		if (targetHost == null) return;

		var worldEnv = targetHost.GetNodeOrNull<WorldEnvironment>("WorldEnvironment");
		if (worldEnv?.Environment == null) return;

		worldEnv.Environment.FogEnabled = false;
		worldEnv.Environment.FogDensity = 0f;
	}

	public void Cleanup() => _weatherEffects.Cleanup();

	public string SetWeather(string weatherType)
	{
		string weather = NormalizeWeatherType(weatherType);
		SetCurrentWeather(weather);

		var settings = GetWeatherSettings(weather);
		SetBaseFogDensity(settings.Density);

		_currentState.WeatherType = weather;
		_currentState.FogEnabled = weather != "clear";

		if (weather == "clear")
		{
			_currentState.FogDensity = 0f;
		}

		ApplyWeatherToTarget(GetEnvironmentHost(), weather, settings.ParticleDensity);

		return weather;
	}

	private string NormalizeWeatherType(string? weatherType)
	{
		return weatherType?.ToLowerInvariant() switch
		{
			"rain" => "rain",
			"snow" => "snow",
			"fog" => "fog",
			_ => "clear"
		};
	}

	private (float Density, int ParticleDensity) GetWeatherSettings(string weather)
	{
		return weather switch
		{
			"rain" => (0.0075f, 800),
			"snow" => (0.005f, 600),
			"fog" => (0.045f, 0),
			_ => (0f, 0)
		};
	}

	private void ApplyWeatherToTarget(Node3D? targetHost, string weather, int particleDensity) => _weatherEffects.ApplyWeatherToTarget(targetHost, weather, particleDensity);

	public string CycleWeather()
	{
		string current = GetCurrentWeather();
		string next = current switch
		{
			"clear" => "rain",
			"rain" => "snow",
			"snow" => "fog",
			"fog" => "clear",
			_ => "clear"
		};
		return SetWeather(next);
	}

	public bool OverrideDayNightVisuals { get; set; } = false;

	private static readonly string[] CyclePresetIds = { "day", "dusk", "night", "dawn" };
	private static readonly EnvironmentPresetConfig[] FallbackCyclePresets = CreateFallbackCyclePresets();

	public static bool WeatherEffectsEnabled => !GameSettings.DisableWeatherEffects;

	private static EnvironmentPresetConfig[] CreateFallbackCyclePresets()
	{
		var defaults = EnvironmentPresetConfig.CreateDefaultPresets();
		var cycle = new EnvironmentPresetConfig[CyclePresetIds.Length];
		for (int i = 0; i < CyclePresetIds.Length; i++)
		{
			cycle[i] = defaults.First(preset => string.Equals(preset.Id, CyclePresetIds[i], StringComparison.OrdinalIgnoreCase));
		}

		return cycle;
	}

	private EnvironmentPresetConfig CyclePreset(int index)
	{
		int slot = index % CyclePresetIds.Length;
		return GetPreset(CyclePresetIds[slot]) ?? FallbackCyclePresets[slot];
	}

	public (bool UpdateVisuals, float Progress) UpdateClientWorldStateDomain(float fDelta, bool isMapEditorMode, bool advanceSimulationClock)
	{
				if (GameContext.World == null || !GameContext.World.IsAlive(GameContext.Simulation.WorldEntity) || !GameContext.World.Has<WorldState>(GameContext.Simulation.WorldEntity))
			return (false, 0f);

		var state = GameContext.World.Get<WorldState>(GameContext.Simulation.WorldEntity);
		if (!advanceSimulationClock)
		{
			float replicatedProgress = state.TimeOfDayTimer / TimeOfDayCycleDuration;
			return (state.DayNightCycleEnabled && !isMapEditorMode, replicatedProgress);
		}

		float elapsed = state.GameElapsedTime + fDelta;
		float timer = state.TimeOfDayTimer;
		int index = state.TimeOfDayIndex;
		bool updateVisuals = false;
		float progress = 0f;

		if (state.DayNightCycleEnabled)
		{
			timer += fDelta;
			if (timer >= TimeOfDayCycleDuration)
			{
				timer -= TimeOfDayCycleDuration;
			}

			progress = timer / TimeOfDayCycleDuration;
			index = (int)(progress * 4f) % 4;

			if (!isMapEditorMode)
			{
				updateVisuals = true;
			}
		}

		GameContext.World.Set(GameContext.Simulation.WorldEntity, new WorldState(elapsed, index, timer, state.DayNightCycleEnabled));
		return (updateVisuals, progress);
	}

	private float _lastAppliedDayNightProgress = -1f;
	private string _lastAppliedDayNightWeather = string.Empty;
	private GraphicsQuality? _lastDayNightQualityIdx;

	public void UpdateDayNightVisuals(float progress)
	{
		if (OverrideDayNightVisuals) return;

		Node3D? host = GetEnvironmentHost();
		if (host == null) return;
		if (GameSettings.DisableDayNightLighting)
		{
			progress = 0f;
		}

		float normalizedProgress = Mathf.PosMod(progress, 1.0f);
		string weather = GetCurrentWeather();
		if (ReferenceEquals(_cachedHost, host) &&
		    _lastDayNightQualityIdx == GameSettings.QualityIdx &&
		    _lastAppliedDayNightWeather == weather &&
		    _lastAppliedDayNightProgress >= 0f &&
		    Mathf.Abs(normalizedProgress - _lastAppliedDayNightProgress) < 0.0005f)
		{
			return;
		}

		_lastAppliedDayNightProgress = normalizedProgress;
		_lastAppliedDayNightWeather = weather;
		_lastDayNightQualityIdx = GameSettings.QualityIdx;

		float segment = normalizedProgress * CyclePresetIds.Length;
		int phaseIndex = (int)Mathf.Floor(segment);
		float t = segment - phaseIndex;
		var phase = CyclePreset(phaseIndex);
		var nextPhase = CyclePreset(phaseIndex + 1);

		_currentState.AmbientColor = phase.GetAmbientColor().Lerp(nextPhase.GetAmbientColor(), t);
		_currentState.AmbientEnergy = Mathf.Lerp(phase.AmbientEnergy, nextPhase.AmbientEnergy, t);

		_currentState.SsaoEnabled = phase.SsaoEnabled || nextPhase.SsaoEnabled;
		_currentState.SsaoRadius = Mathf.Lerp(phase.SsaoRadius, nextPhase.SsaoRadius, t);
		_currentState.SsaoIntensity = Mathf.Lerp(phase.SsaoIntensity, nextPhase.SsaoIntensity, t);
		_currentState.SsaoDetail = Mathf.Lerp(phase.SsaoDetail, nextPhase.SsaoDetail, t);

		_currentState.GlowIntensity = Mathf.Lerp(phase.GlowIntensity, nextPhase.GlowIntensity, t);
		_currentState.GlowStrength = Mathf.Lerp(phase.GlowStrength, nextPhase.GlowStrength, t);
		_currentState.GlowBloom = Mathf.Lerp(phase.GlowBloom, nextPhase.GlowBloom, t);

		_currentState.TonemapExposure = Mathf.Lerp(phase.TonemapExposure, nextPhase.TonemapExposure, t);
		_currentState.AdjustmentContrast = Mathf.Lerp(phase.AdjustmentContrast, nextPhase.AdjustmentContrast, t);
		_currentState.AdjustmentSaturation = Mathf.Lerp(phase.AdjustmentSaturation, nextPhase.AdjustmentSaturation, t);

		float baseFog = GetBaseFogDensity();
		bool hasFog = WeatherEffectsEnabled && (phase.FogEnabled || nextPhase.FogEnabled || baseFog > 0f || (weather != "clear" && weather != ""));
		_currentState.FogEnabled = hasFog;
		_currentState.FogColor = phase.GetFogColor().Lerp(nextPhase.GetFogColor(), t);
		_currentState.FogDensity = hasFog ? Mathf.Lerp(phase.FogDensity, nextPhase.FogDensity, t) : 0f;

		LerpSkyShading(ref _currentState, ConvertPresetToState(phase), ConvertPresetToState(nextPhase), t);
		_stateInitialized = true;

		_currentState.SunColor = phase.GetSunColor().Lerp(nextPhase.GetSunColor(), t);
		_currentState.SunEnergy = Mathf.Lerp(phase.SunEnergy, nextPhase.SunEnergy, t);

		float radSunPitch = Mathf.LerpAngle(Mathf.DegToRad(phase.SunPitch), Mathf.DegToRad(nextPhase.SunPitch), t);
		float radSunYaw = Mathf.LerpAngle(Mathf.DegToRad(phase.SunYaw), Mathf.DegToRad(nextPhase.SunYaw), t);

		_currentState.SunPitch = Mathf.RadToDeg(radSunPitch);
		_currentState.SunYaw = Mathf.RadToDeg(radSunYaw);
		_currentState.ShadowBias = Mathf.Lerp(phase.ShadowBias, nextPhase.ShadowBias, t);
		_currentState.ShadowNormalBias = Mathf.Lerp(phase.ShadowNormalBias, nextPhase.ShadowNormalBias, t);
		_currentState.CharacterFillEnergy = Mathf.Lerp(phase.CharacterFillEnergy, nextPhase.CharacterFillEnergy, t);

		ApplyStateToHost(host, _currentState);
	}

	public (int TimeOfDayIndex, float TimeOfDayTimer) SetTimeOfDay(Entity worldEntity, int timeOfDayIndex, float cycleDuration)
	{
		if (GameContext.World is not { } world || !world.IsAlive(worldEntity) || !world.Has<WorldState>(worldEntity))
		{
			return (0, 0f);
		}

		ref var state = ref GameContext.World.Get<WorldState>(worldEntity);
		int targetIndex = Mathf.Clamp(timeOfDayIndex, 0, 3);

		float progress = targetIndex * 0.25f;
		float nextTimer = progress * cycleDuration;

		UpdateDayNightVisuals(progress);

		GameContext.World.Set(worldEntity, new WorldState(state.GameElapsedTime, targetIndex, nextTimer, state.DayNightCycleEnabled));

		return (targetIndex, nextTimer);
	}

	public (int TimeOfDayIndex, float TimeOfDayTimer) CycleTimeOfDay(Entity worldEntity, float cycleDuration)
	{
		if (GameContext.World is not { } world || !world.IsAlive(worldEntity) || !world.Has<WorldState>(worldEntity))
		{
			return (0, 0f);
		}

		ref var state = ref GameContext.World.Get<WorldState>(worldEntity);
		int nextIndex = (state.TimeOfDayIndex + 1) % 4;
		return SetTimeOfDay(worldEntity, nextIndex, cycleDuration);
	}

	public (string timeName, string icon) SetEnvironmentLightingDomain(int index)
	{
		if (GameContext.Host == null)
			return ("Day", "☀️");

		var res = GameContext.Host.SetTimeOfDay(index);
		string timeName = GetTimeOfDayName(res.TimeOfDayIndex);
		string icon = res.TimeOfDayIndex switch
		{
			0 => "☀️",
			1 => "🌅",
			2 => "🌙",
			3 => "🌄",
			_ => "☀️"
		};
		return (timeName, icon);
	}

	public (string applied, string icon) SetEnvironmentWeatherDomain(int index)
	{
		string weatherType = index switch
		{
			1 => "rain",
			2 => "snow",
			3 => "fog",
			_ => "clear"
		};
		string applied = SetWeather(weatherType);
		string icon = applied switch
		{
			"rain" => "🌧️",
			"snow" => "❄️",
			"fog" => "🌫️",
			_ => "☀️"
		};
		return (applied, icon);
	}

	public string GetTimeOfDayName(int timeOfDayIndex)
	{
		return timeOfDayIndex switch
		{
			0 => "Day",
			1 => "Dusk",
			2 => "Night",
			3 => "Dawn",
			_ => "Unknown"
		};
	}

	public void ApplyLiveLightingTuning(EditableTerrain terrain)
	{
		if (terrain?.Material != null)
		{
			terrain.BlendSoftness = TuneHeightBlendSoftness;
			terrain.BlendNoiseStrength = TuneBlendNoiseStrength;
			terrain.BlendNoiseScale = TuneBlendNoiseScale;

			terrain.Material.SetShaderParameter("blend_softness", TuneHeightBlendSoftness);
			terrain.Material.SetShaderParameter("blend_noise_strength", TuneBlendNoiseStrength);
			terrain.Material.SetShaderParameter("blend_noise_scale", TuneBlendNoiseScale);
		}
	}

	public float ProcessTimeOfDay(float time)
	{
		float clampedTime = Mathf.Clamp(time, 0f, 24f);

		int index;
		if (clampedTime >= 5f && clampedTime < 6f) index = 3;
		else if (clampedTime >= 6f && clampedTime < 18f) index = 0;
		else if (clampedTime >= 18f && clampedTime < 20f) index = 1;
		else index = 2;

		float timer = (clampedTime / 24f) * TimeOfDayCycleDuration;

				if (GameContext.World != null && GameContext.World.IsAlive(GameContext.Simulation.WorldEntity) && GameContext.World.Has<WorldState>(GameContext.Simulation.WorldEntity))
		{
			GameContext.World.Mutate<WorldState>(GameContext.Simulation.WorldEntity, (ref WorldState state) =>
				GameContext.World.Set(GameContext.Simulation.WorldEntity, new WorldState(state.GameElapsedTime, index, timer, state.DayNightCycleEnabled)));
		}

		return clampedTime / 24f;
	}

	public string GetCurrentEnvironmentPresetDomain()
	{
		return GetCurrentPresetId() ?? "day";
	}

	public string GetWeatherDomain()
	{
		return GetCurrentWeather() ?? "clear";
	}
}