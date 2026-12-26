using System.Collections.Generic;

namespace Realm.Client.UI;

public class SettingsData
{
	public int ResolutionIdx { get; set; } = 0;
	public int WindowedResolutionWidth { get; set; } = 0;
	public int WindowedResolutionHeight { get; set; } = 0;
	public GraphicsQuality QualityIdx { get; set; } = GraphicsQuality.High;
	public WindowMode WindowModeIdx { get; set; } = WindowMode.Fullscreen;
	public bool Vsync { get; set; } = true;
	public float MasterVolume { get; set; } = 80f;
	public float MusicVolume { get; set; } = 70f;
	public float SfxVolume { get; set; } = 90f;
	public float VoiceVolume { get; set; } = 60f;
	public bool PositionalDoppler { get; set; } = false;
	public bool PositionalAttenuationFilter { get; set; } = true;
	public float ScrollSpeed { get; set; } = 50f;
	public float MouseSens { get; set; } = 40f;
	public float HudScale { get; set; } = 100f;
	public HealthBarMode ShowHealthBars { get; set; } = HealthBarMode.Damaged;
	public GameLanguage Language { get; set; } = GameLanguage.English;
	public bool DisplayFps { get; set; } = false;
	public bool DisplayPing { get; set; } = false;
	public int PruneOldReplaysDays { get; set; } = 30;
	public bool DisableShadows { get; set; } = false;
	public bool DisableDayNightLighting { get; set; } = false;
	public bool DisableWeatherEffects { get; set; } = false;
	public int FpsLimit { get; set; } = 0;
	public bool FloatingCombatText { get; set; } = true;
	public bool OccludedUnitOutlines { get; set; } = true;
	public string? LastOpenedFolder { get; set; }
	public string? LastHostedMapName { get; set; }
	public string? LastHostedMapVersion { get; set; }
	public string PlayerName { get; set; } = string.Empty;
	public List<string> ReferenceStyleSelections { get; set; } = new() { "Sci-Fi", "Medieval_Fantasy", "Anime", "Gothic" };
}