using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Terrain;

/// <summary>
/// Points the world entity at its registry-owned shroud grid buffers and stores the map-authored shroud visibility mode.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct ShroudState
{
	/// <summary>The handle of the shroud grid the world owns, which points into the world's payload store.</summary>
	public int GridHandle;

	/// <summary>How much of the map the shroud hides, as the map authored it.</summary>
	public ShroudVisibilityMode VisibilityMode;
}
