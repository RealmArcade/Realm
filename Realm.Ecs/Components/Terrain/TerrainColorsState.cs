using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Terrain;

/// <summary>
/// Holds the terrain color palette configurations.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct TerrainColorsState
{
	/// <summary>The handle the colour palette is held under in the world's payload store.</summary>
	public int Handle;

	/// <summary>Stores a colour palette and keeps the handle the component names it by.</summary>
	/// <param name="colors">The colours the terrain is drawn with.</param>
	public TerrainColorsState(string[] colors)
	{
		Handle = ColdPayloadRegistry<string[]>.Register(colors);
	}

	/// <summary>The colour palette the handle resolves to, stored afresh when it is set.</summary>
	public string[] Colors
	{
		get => ColdPayloadRegistry<string[]>.Get(Handle)!;
		set => Handle = ColdPayloadRegistry<string[]>.Register(value);
	}
}
