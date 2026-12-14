using System.Runtime.InteropServices;
using System.Numerics;

namespace Realm.Ecs.Components.Core
{
	/// <summary>
	///     Represents a request to spawn a prop with specified parameters.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public struct PropSpawnRequest
	{
		/// <summary>Registry id of the prop to spawn.</summary>
		public int StringId;
		/// <summary>World position the prop is placed at.</summary>
		public Vector3 Position;
		/// <summary>Turn of the prop around the vertical axis, in degrees.</summary>
		public float RotationY;
		/// <summary>Uniform scale the prop is drawn at.</summary>
		public float Scale;
		/// <summary>Level of a prop that changes appearance as it grows, such as a tree or a mine.</summary>
		public int Level;

		/// <summary>Creates a request to spawn one prop at a place, turn and scale.</summary>
		/// <param name="propId">The authored prop id.</param>
		/// <param name="position">World position to place the prop at.</param>
		/// <param name="rotationY">Turn around the vertical axis, in degrees.</param>
		/// <param name="scale">Uniform scale to draw the prop at.</param>
		/// <param name="level">Growth level of the prop.</param>
		public PropSpawnRequest(string propId, Vector3 position, float rotationY, float scale, int level = 0)
		{
			StringId = StringRegistry.GetOrAdd(propId);
			Position = position;
			RotationY = rotationY;
			Scale = scale;
			Level = level;
		}

		/// <summary>Prop id as it was authored, resolved through the string registry on each read.</summary>
		public string PropId
		{
			get => StringRegistry.Get(StringId);
			set => StringId = StringRegistry.GetOrAdd(value);
		}
	}
}
