using System.Numerics;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Defines 3D spatial world position vector coordinates of an entity.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public struct Position
{
	/// <summary>The world position of the entity.</summary>
	public Vector3 Value;

	/// <summary>Creates a position from a vector the caller already has.</summary>
	public Position(Vector3 value)
	{
		Value = value;
	}

	/// <summary>Creates a position from separate axes, which a map authors one coordinate of at a time.</summary>
	public Position(float x, float y, float z)
	{
		Value = new Vector3(x, y, z);
	}

	/// <summary>Lets a position be read as a plain vector, so math needs no unwrapping.</summary>
	public static implicit operator Vector3(Position position) => position.Value;
	/// <summary>Lets a plain vector be stored as a position, so a computed result needs no wrapping.</summary>
	public static implicit operator Position(Vector3 value) => new(value);
}
