namespace Realm.Ecs.Components.Terrain;

/// <summary>How deep the water on one terrain cell is, which decides what can cross it.</summary>
public enum WaterType : byte
{
	/// <summary>The cell holds no water.</summary>
	None = 0,
	/// <summary>The water is shallow enough for ground units to wade through.</summary>
	Shallow = 1,
	/// <summary>The water is deep, so only units that swim or fly may cross it.</summary>
	Deep = 2
}