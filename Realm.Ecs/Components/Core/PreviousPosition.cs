using System.Numerics;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Stores prior simulation tick 3D spatial world position vector coordinates for visual state-snapshot interpolation.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public struct PreviousPosition
{
	/// <summary>The position the unit held on the previous tick, which the presentation interpolates from.</summary>
	public Vector3 Value;

	/// <summary>Creates the previous position from a world position.</summary>
	/// <param name="value">The position the unit held.</param>
	public PreviousPosition(Vector3 value)
	{
		Value = value;
	}

	/// <summary>Creates the previous position from its three coordinates.</summary>
	/// <param name="x">The position along the first axis.</param>
	/// <param name="y">The position along the vertical axis.</param>
	/// <param name="z">The position along the third axis.</param>
	public PreviousPosition(float x, float y, float z)
	{
		Value = new Vector3(x, y, z);
	}

	/// <summary>Lets the stored position stand where a plain vector is expected.</summary>
	/// <param name="position">The stored position.</param>
	/// <returns>The position as a vector.</returns>
	public static implicit operator Vector3(PreviousPosition position) => position.Value;

	/// <summary>Lets a plain vector stand where a previous position is expected.</summary>
	/// <param name="value">The position as a vector.</param>
	/// <returns>The stored previous position.</returns>
	public static implicit operator PreviousPosition(Vector3 value) => new(value);
}
