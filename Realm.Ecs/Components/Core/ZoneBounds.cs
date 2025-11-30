using System.Runtime.InteropServices;
using System.Numerics;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Represents the boundary coordinates of a zone defined by a script.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct ZoneBounds
{
	/// <summary>The smallest X the zone reaches.</summary>
	public float MinX;

	/// <summary>The smallest Z the zone reaches.</summary>
	public float MinZ;

	/// <summary>The largest X the zone reaches.</summary>
	public float MaxX;

	/// <summary>The largest Z the zone reaches.</summary>
	public float MaxZ;

	/// <summary>The middle of the zone, kept so a caller does not work it out from the corners on every use.</summary>
	public Vector3 Center;
}