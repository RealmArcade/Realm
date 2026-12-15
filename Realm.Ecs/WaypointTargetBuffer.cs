using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Realm.Ecs;

/// <summary>
/// An inline fixed buffer of 16 entity references that stand beside the queued waypoints of a unit.
/// </summary>
[InlineArray(16)]
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct WaypointTargetBuffer
{
	/// <summary>The first entity reference, which starts the inline run of sixteen the buffer holds.</summary>
	public Entity Element0;
	public const int Length = 16;
}
