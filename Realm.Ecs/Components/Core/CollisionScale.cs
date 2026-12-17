using System.Runtime.InteropServices;
namespace Realm.Ecs.Components.Core
{
	/// <summary>
	/// Represents the uniform collision scale or multiplier for physics calculations on the entity.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public struct CollisionScale
	{
		/// <summary>The multiplier applied to the entity's collision size, where one is its authored size.</summary>
		public float Value;

		/// <summary>Creates the component with the multiplier the entity is scaled by.</summary>
		/// <param name="value">The multiplier applied to the entity's collision size.</param>
		public CollisionScale(float value)
		{
			Value = value;
		}
	}
}