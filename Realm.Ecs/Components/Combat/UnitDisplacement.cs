using System.Numerics;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Combat;

/// <summary>Holds a unit that is being pushed or pulled over a moment instead of being moved in one step.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct UnitDisplacement
{
	/// <summary>Where the unit stood when the displacement began.</summary>
	public Vector3 From;

	/// <summary>Where the displacement ends.</summary>
	public Vector3 To;

	/// <summary>How much of the displacement has been drawn, in seconds.</summary>
	public float Elapsed;

	/// <summary>How long the displacement lasts, in seconds.</summary>
	public float Duration;
}
