using System.Runtime.InteropServices;
using System.Numerics;

namespace Realm.Ecs.Components.Core
{
	/// <summary>
	/// Represents a request to spawn a unit with specified parameters.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public struct UnitSpawnRequest
	{
		/// <summary>The content id of the unit definition to spawn.</summary>
		public int StringId;

		/// <summary>Where the unit starts, in world units.</summary>
		public Vector3 Position;

		/// <summary>The facing the unit starts with, in radians around the vertical axis.</summary>
		public float RotationY;

		/// <summary>The size the unit is drawn at, where one is the model's authored size.</summary>
		public float Scale;

		/// <summary>The player slot the unit belongs to.</summary>
		public int Player;

		/// <summary>The level the unit starts at, which a map that spawns upgrades states.</summary>
		public int Level;

		/// <summary>States one unit to spawn, which the spawn step carries out once and then removes.</summary>
		/// <param name="unitId">The unit definition to spawn.</param>
		/// <param name="position">Where the unit starts, in world units.</param>
		/// <param name="rotationY">The facing the unit starts with, in radians around the vertical axis.</param>
		/// <param name="scale">The size the unit is drawn at, where one is the model's authored size.</param>
		/// <param name="player">The player slot the unit belongs to; a negative slot becomes zero.</param>
		/// <param name="level">The level the unit starts at.</param>
		public UnitSpawnRequest(string unitId, Vector3 position, float rotationY, float scale, int player = 0, int level = 0)
		{
			StringId = StringRegistry.GetOrAdd(unitId);
			Position = position;
			RotationY = rotationY;
			Scale = scale;
			Player = player >= 0 ? player : 0;
			Level = level;
		}

		/// <summary>
		///     The unit definition to spawn, read and written by name while the request stores an id, so the component stays
		///     blittable.
		/// </summary>
		public string UnitId
		{
			get => StringRegistry.Get(StringId);
			set => StringId = StringRegistry.GetOrAdd(value);
		}
	}
}
