using System.Runtime.InteropServices;
using System.Numerics;

namespace Realm.Ecs.Components.Movement;

/// <summary>Patrol component: unit walks back and forth between PointA and PointB, attacking enemies on sight.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Patrol
{
	/// <summary>The first end of the route the unit walks between.</summary>
	public Vector3 PointA;

	/// <summary>The second end of the route the unit walks between.</summary>
	public Vector3 PointB;

	/// <summary>Which end the unit is walking to, kept as a byte so the component stays blittable.</summary>
	public byte GoingToBByte;

	/// <summary>Whether the unit is walking to the second end of the route.</summary>
	public bool GoingToB
	{
		get => GoingToBByte != 0;
		set => GoingToBByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>Creates a patrol route, with the unit starting towards the second end.</summary>
	/// <param name="a">The first end of the route.</param>
	/// <param name="b">The second end of the route.</param>
	public Patrol(Vector3 a, Vector3 b)
	{
		PointA = a;
		PointB = b;
		GoingToBByte = 1;
	}
}