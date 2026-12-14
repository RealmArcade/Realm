using Godot;
using Realm.Client.Services;
using System;
using System.Collections.Generic;

namespace Realm.Client.UI.InGame;

public static class WeatherPresenter
{
	private sealed record Forecast(float FogDensity, Func<string> Feedback, Color Tint);

	private static readonly Dictionary<string, Forecast> Forecasts = new(StringComparer.OrdinalIgnoreCase)
	{
		["clear"] = new Forecast(0f, () => TranslationServer.Translate("Weather Forecast: Clear Skies"), new Color(0.3f, 0.9f, 1.0f)),
		["rain"] = new Forecast(0.0075f, () => TranslationServer.Translate("Weather Forecast: Light Rain Shower"), new Color(0.2f, 0.5f, 0.9f)),
		["snow"] = new Forecast(0.005f, () => TranslationServer.Translate("Weather Forecast: Snowfall"), new Color(0.8f, 0.9f, 1.0f)),
		["fog"] = new Forecast(0.045f, () => TranslationServer.Translate("Weather Forecast: Dense Fog Warning"), new Color(0.7f, 0.7f, 0.8f))
	};

	private static Forecast For(string weather) =>
		weather != null && Forecasts.TryGetValue(weather, out Forecast? forecast) ? forecast : Forecasts["clear"];

	public static void Sync(string weather, Action<string, Color> feedback)
	{
		if (GameContext.Host != null)
		{
			Forecast forecast = For(weather);
			GameContext.EnvironmentService.SetCurrentWeather(weather);
			GameContext.EnvironmentService.SetBaseFogDensity(forecast.FogDensity);
			GameContext.EnvironmentService.ApplyWeatherVisuals(weather);
		}

		ApplyEffects(weather, feedback);
	}

	public static void ApplyEffects(string weather, Action<string, Color> feedback)
	{
		if (GameContext.Host != null)
		{
			GameContext.EnvironmentService.ApplyWeatherVisuals(weather);
		}

		if (weather == null || !Forecasts.TryGetValue(weather, out Forecast? forecast)) return;
		feedback(forecast.Feedback(), forecast.Tint);
	}

	public static string ResolveCurrent()
	{
		if (GameContext.Host == null) return "clear";

		string mapDir = !string.IsNullOrEmpty(GameContext.MapStorageService.CurrentMapDirectory)
			? GameContext.MapStorageService.CurrentMapDirectory
			: MapWorkspaceService.GetActiveWorkspacePath();
		string metaPath = System.IO.Path.Combine(mapDir, "metadata.json").Replace("\\", "/");
		GameContext.Host.LoadMapProperties(metaPath);
		return GameContext.EnvironmentService?.GetCurrentWeather() ?? "clear";
	}
}
