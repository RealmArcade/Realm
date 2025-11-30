using System;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Terrain;

/// <summary>
/// Represents the domain data for atmospheric weather conditions and environmental fog.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct WeatherState
{
	/// <summary>The weather the map currently shows.</summary>
	public WeatherType Type;

	/// <summary>The fog the map authored, which the current weather thickens or thins rather than replaces.</summary>
	public float BaseFogDensity;

	/// <summary>States the weather and the fog it starts from.</summary>
	/// <param name="weatherType">The weather to show.</param>
	/// <param name="baseFogDensity">The fog the map authored.</param>
	public WeatherState(WeatherType weatherType, float baseFogDensity)
	{
		Type = weatherType;
		BaseFogDensity = baseFogDensity;
	}

	/// <summary>States the weather by the name a map writes in its metadata, which is read without case or space.</summary>
	/// <param name="currentWeather">The weather name, such as 'rain', 'snow', 'fog' or 'clear'.</param>
	/// <param name="baseFogDensity">The fog the map authored.</param>
	public WeatherState(string currentWeather, float baseFogDensity)
		: this(ParseWeatherType(currentWeather), baseFogDensity)
	{
	}

	/// <summary>The weather as the name a map writes, so a saved map keeps the value it was authored with.</summary>
	public string CurrentWeather
	{
		get => Type switch
		{
			WeatherType.Rain => "rain",
			WeatherType.Snow => "snow",
			WeatherType.Fog => "fog",
			_ => "clear"
		};
		set => Type = ParseWeatherType(value);
	}

	private static WeatherType ParseWeatherType(string? weather)
	{
		return weather?.Trim().ToLowerInvariant() switch
		{
			"rain" => WeatherType.Rain,
			"snow" => WeatherType.Snow,
			"fog" => WeatherType.Fog,
			_ => WeatherType.Clear
		};
	}
}
