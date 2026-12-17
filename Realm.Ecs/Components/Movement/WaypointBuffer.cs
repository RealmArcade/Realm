using System.Runtime.InteropServices;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Realm.Ecs.Components.Movement;

/// <summary>
/// An inline fixed buffer of 16 Vector3 waypoint positions for unit pathing.
/// </summary>
[InlineArray(16)]
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct WaypointBuffer
{
	/// <summary>The first waypoint, which starts the inline run of sixteen the buffer holds.</summary>
	public Vector3 Element0;
	public const int Length = 16;
}