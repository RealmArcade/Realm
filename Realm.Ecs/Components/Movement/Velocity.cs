using System.Runtime.InteropServices;
using System.Numerics;

namespace Realm.Ecs.Components.Movement
{
	/// <summary>
	///     A component holding the movement velocity vector of an entity.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public struct Velocity
	{
		/// <summary>The velocity in world units per second.</summary>
		public Vector3 Value;

		/// <summary>Sets the velocity of an entity that moves without a movement order.</summary>
		/// <param name="value">The velocity in world units per second.</param>
		public Velocity(Vector3 value)
		{
			Value = value;
		}
	}
}