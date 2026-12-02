using System.Runtime.InteropServices;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Realm.Ecs.Components.Movement;

/// <summary>
/// An inline fixed buffer of 48 Vector3 waypoint positions for unit pathing.
/// </summary>
[InlineArray(48)]
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct WaypointBuffer
{
	public Vector3 Element0;
	public const int Length = 48;
}