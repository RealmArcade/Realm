using System.Runtime.InteropServices;
using Realm.Ecs.Components.Terrain;

namespace Realm.Ecs.Components.Core
{
	/// <summary>
	///     Holds the state and configuration of the map editor, including block modes, camera boundary limits, and file status.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public struct EditorState
	{
		/// <summary>The byte behind <see cref="BlockMode" />, so the struct stays blittable.</summary>
		public byte BlockModeByte;

		/// <summary>
		///     Whether the terrain tools raise and lower in flat blocks at one height instead of following the brush. A map's
		///     plateaus and cliffs are built this way.
		/// </summary>
		public bool BlockMode
		{
			get => BlockModeByte != 0;
			set => BlockModeByte = value ? (byte)1 : (byte)0;
		}

		/// <summary>The height the block tools raise the terrain to.</summary>
		public float BlockLevelHeight;

		/// <summary>The left edge of the camera bounds the map saves.</summary>
		public float CameraBoundsLeft;

		/// <summary>The right edge of the camera bounds the map saves.</summary>
		public float CameraBoundsRight;

		/// <summary>The far edge of the camera bounds the map saves.</summary>
		public float CameraBoundsTop;

		/// <summary>The near edge of the camera bounds the map saves.</summary>
		public float CameraBoundsBottom;

		/// <summary>The skybox by string identifier, so the editor can save and reload it with the map.</summary>
		public int SkyboxStringId;

		/// <summary>The byte behind <see cref="HasUnsavedChanges" />, so the struct stays blittable.</summary>
		public byte HasUnsavedChangesByte;

		/// <summary>Whether the map holds edits that are not saved yet, which the editor warns about before it closes.</summary>
		public bool HasUnsavedChanges
		{
			get => HasUnsavedChangesByte != 0;
			set => HasUnsavedChangesByte = value ? (byte)1 : (byte)0;
		}

		/// <summary>The symmetry the editor repeats an edit across, so one stroke paints both halves of the map.</summary>
		public MirrorMode MirrorMode;

		/// <summary>The water the editor paints with, which decides how the painted water renders and where it may go.</summary>
		public WaterType WaterMode;

		/// <summary>The water profile the editor paints with, which picks the look of the water it adds.</summary>
		public byte WaterProfileIndex;

		/// <summary>
		///     Builds the editor state in one call. The skybox arrives by path and is stored by identifier, and the mirror mode,
		///     water mode and water profile default to the plain values a new map starts with.
		/// </summary>
		/// <param name="blockMode">Whether the terrain tools work in flat blocks.</param>
		/// <param name="blockLevelHeight">The height the block tools raise the terrain to.</param>
		/// <param name="cameraBoundsLeft">The left edge of the map's camera bounds.</param>
		/// <param name="cameraBoundsRight">The right edge of the map's camera bounds.</param>
		/// <param name="cameraBoundsTop">The far edge of the map's camera bounds.</param>
		/// <param name="cameraBoundsBottom">The near edge of the map's camera bounds.</param>
		/// <param name="skyboxPath">The skybox the map shows.</param>
		/// <param name="hasUnsavedChanges">Whether the map holds edits that are not saved yet.</param>
		/// <param name="mirrorMode">The symmetry the editor repeats an edit across.</param>
		/// <param name="waterMode">The water the editor paints with.</param>
		/// <param name="waterProfileIndex">The water profile the editor paints with.</param>
		public EditorState(
			bool blockMode,
			float blockLevelHeight,
			float cameraBoundsLeft,
			float cameraBoundsRight,
			float cameraBoundsTop,
			float cameraBoundsBottom,
			string skyboxPath,
			bool hasUnsavedChanges,
			MirrorMode mirrorMode = MirrorMode.None,
			WaterType waterMode = WaterType.None,
			byte waterProfileIndex = 0)
		{
			BlockModeByte = blockMode ? (byte)1 : (byte)0;
			BlockLevelHeight = blockLevelHeight;
			CameraBoundsLeft = cameraBoundsLeft;
			CameraBoundsRight = cameraBoundsRight;
			CameraBoundsTop = cameraBoundsTop;
			CameraBoundsBottom = cameraBoundsBottom;
			SkyboxStringId = StringRegistry.GetOrAdd(skyboxPath);
			HasUnsavedChangesByte = hasUnsavedChanges ? (byte)1 : (byte)0;
			MirrorMode = mirrorMode;
			WaterMode = waterMode;
			WaterProfileIndex = waterProfileIndex;
		}

		/// <summary>The skybox by path, which reads and writes the identifier the simulation uses.</summary>
		public string SkyboxPath
		{
			get => StringRegistry.Get(SkyboxStringId);
			set => SkyboxStringId = StringRegistry.GetOrAdd(value);
		}
	}
}
