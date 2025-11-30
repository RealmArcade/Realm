using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Meta;

/// <summary>
/// Stores prior simulation tick rotational azimuth heading around the vertical Y-axis in radians for visual state-snapshot interpolation.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public struct PreviousRotationY
{
	/// <summary>The facing the unit had one simulation tick ago, in radians around the vertical axis.</summary>
	public float Value;

	/// <summary>States the facing a unit had a tick ago.</summary>
	/// <param name="value">The facing, in radians around the vertical axis.</param>
	public PreviousRotationY(float value)
	{
		Value = value;
	}

	/// <summary>Reads the stored facing as a plain angle, so it compares and interpolates like any other.</summary>
	/// <param name="rotation">The stored facing.</param>
	/// <returns>The facing, in radians.</returns>
	public static implicit operator float(PreviousRotationY rotation) => rotation.Value;

	/// <summary>Wraps an angle so it can be stored as the facing of the tick before.</summary>
	/// <param name="value">The facing, in radians.</param>
	/// <returns>The component holding that facing.</returns>
	public static implicit operator PreviousRotationY(float value) => new(value);
}
