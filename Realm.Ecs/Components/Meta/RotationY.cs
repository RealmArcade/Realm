using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Meta;

/// <summary>
/// Tracks rotational azimuth heading around the vertical Y-axis in radians.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public struct RotationY
{
	/// <summary>The heading in radians, measured around the vertical axis.</summary>
	public float Value;

	/// <summary>Creates a heading from an angle in radians.</summary>
	/// <param name="value">The heading in radians.</param>
	public RotationY(float value)
	{
		Value = value;
	}

	/// <summary>Reads the heading as the plain radians a rotation calculation takes.</summary>
	/// <param name="rotation">The heading to read.</param>
	/// <returns>The heading in radians.</returns>
	public static implicit operator float(RotationY rotation) => rotation.Value;

	/// <summary>Wraps plain radians as a heading, so a calculation can store its result directly.</summary>
	/// <param name="value">The heading in radians.</param>
	/// <returns>The heading component.</returns>
	public static implicit operator RotationY(float value) => new(value);
}
