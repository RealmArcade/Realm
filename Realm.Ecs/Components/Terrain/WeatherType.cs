namespace Realm.Ecs.Components.Terrain;

/// <summary>The weather a map shows, which decides the particles and the light the client draws.</summary>
public enum WeatherType : byte
{
	/// <summary>No weather effects.</summary>
	Clear = 0,
	/// <summary>Rain falling over the map.</summary>
	Rain = 1,
	/// <summary>Snow falling over the map.</summary>
	Snow = 2,
	/// <summary>Fog lying over the map.</summary>
	Fog = 3
}
