using System.Runtime.InteropServices;
using System.Numerics;

namespace Realm.Ecs.Components.Core
{
	/// <summary>
	///     Represents a request to spawn a decal with specified parameters.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public struct DecalSpawnRequest
	{
		/// <summary>The identifier of the decal's content in the string registry.</summary>
		public int StringId;

		/// <summary>Where the decal is placed on the terrain.</summary>
		public Vector3 Position;

		/// <summary>The rotation of the decal around the X axis, in radians.</summary>
		public float RotationX;

		/// <summary>The rotation of the decal around the Y axis, in radians.</summary>
		public float RotationY;

		/// <summary>The rotation of the decal around the Z axis, in radians.</summary>
		public float RotationZ;

		/// <summary>How large the decal is drawn against its authored size.</summary>
		public float Scale;

		/// <summary>Requests a decal turned only around the vertical axis, which is the common case on flat ground.</summary>
		/// <param name="decalId">The decal's content identifier.</param>
		/// <param name="position">Where the decal is placed.</param>
		/// <param name="rotationY">The rotation around the vertical axis, in radians.</param>
		/// <param name="scale">How large the decal is drawn.</param>
		public DecalSpawnRequest(string decalId, Vector3 position, float rotationY, float scale)
		{
			StringId = StringRegistry.GetOrAdd(decalId);
			Position = position;
			RotationX = 0f;
			RotationY = rotationY;
			RotationZ = 0f;
			Scale = scale;
		}

		/// <summary>Requests a decal turned around all three axes, for one placed on a sloping or vertical surface.</summary>
		/// <param name="decalId">The decal's content identifier.</param>
		/// <param name="position">Where the decal is placed.</param>
		/// <param name="rotation">The rotation around each axis, in radians.</param>
		/// <param name="scale">How large the decal is drawn.</param>
		public DecalSpawnRequest(string decalId, Vector3 position, Vector3 rotation, float scale)
		{
			StringId = StringRegistry.GetOrAdd(decalId);
			Position = position;
			RotationX = rotation.X;
			RotationY = rotation.Y;
			RotationZ = rotation.Z;
			Scale = scale;
		}

		/// <summary>The decal's content identifier as text, resolved through the string registry.</summary>
		public string DecalId
		{
			get => StringRegistry.Get(StringId);
			set => StringId = StringRegistry.GetOrAdd(value);
		}
	}
}
