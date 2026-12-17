using System.Runtime.InteropServices;
using System.Numerics;

namespace Realm.Ecs.Components.Core;

/// <summary>
///     Represents a saved camera location and zoom level.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct CameraLocationSlot
{
	/// <summary>The world position the camera returns to.</summary>
	public Vector3 Position;
	/// <summary>The zoom level the camera returns to.</summary>
	public float ZoomLevel;
	/// <summary>Whether the slot holds a location, kept as a byte because the component stays blittable.</summary>
	public byte IsSetByte;

	/// <summary>Whether the slot holds a location, because an empty slot must not move the camera.</summary>
	public bool IsSet
	{
		get => IsSetByte != 0;
		set => IsSetByte = value ? (byte)1 : (byte)0;
	}
}