using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace Realm.Ecs.Components.Terrain
{
	/// <summary>
	/// Represents cell quad terrain data including tier, absolute corner heights, and per-cell discrete water state.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public struct TerrainCell
	{
		public const float TIER_HEIGHT = 3.0f;
		public const sbyte MIN_MACRO_TIER = -16;
		public const sbyte MAX_MACRO_TIER = 16;
		public const float MIN_Y = MIN_MACRO_TIER * TIER_HEIGHT;
		public const float MAX_Y = MAX_MACRO_TIER * TIER_HEIGHT;

		private float _centerHeight;

		/// <summary>The height of the cell's centre, averaged from its four corners and kept within the tier range.</summary>
		public float CenterHeight
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => _centerHeight;
		}

		private sbyte _macroTier;

		/// <summary>
		///     The centre height rounded to the nearest tier. It groups cells of one step height together, which is what a
		///     renderer reads to decide how much detail a stretch of ground needs.
		/// </summary>
		public sbyte MacroTier
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => _macroTier;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void UpdateCalculations()
		{
			_centerHeight = Math.Clamp((_yNW + _yNE + _ySE + _ySW) * 0.25f, MIN_Y, MAX_Y);
			_macroTier = (sbyte)Math.Clamp((int)MathF.Round(_centerHeight / TIER_HEIGHT), MIN_MACRO_TIER, MAX_MACRO_TIER);
		}

		private float _yNW;

		/// <summary>The height of the north-west corner, clamped to the tier range. Writing it recomputes the centre and tier.</summary>
		public float Y_NW
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => _yNW;
			set
			{
				_yNW = Math.Clamp(value, MIN_Y, MAX_Y);
				UpdateCalculations();
			}
		}

		private float _yNE;

		/// <summary>The height of the north-east corner, clamped to the tier range. Writing it recomputes the centre and tier.</summary>
		public float Y_NE
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => _yNE;
			set
			{
				_yNE = Math.Clamp(value, MIN_Y, MAX_Y);
				UpdateCalculations();
			}
		}

		private float _ySE;

		/// <summary>The height of the south-east corner, clamped to the tier range. Writing it recomputes the centre and tier.</summary>
		public float Y_SE
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => _ySE;
			set
			{
				_ySE = Math.Clamp(value, MIN_Y, MAX_Y);
				UpdateCalculations();
			}
		}

		private float _ySW;

		/// <summary>The height of the south-west corner, clamped to the tier range. Writing it recomputes the centre and tier.</summary>
		public float Y_SW
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => _ySW;
			set
			{
				_ySW = Math.Clamp(value, MIN_Y, MAX_Y);
				UpdateCalculations();
			}
		}

		/// <summary>How this cell carries water, which the renderer reads to build the water surface over it.</summary>
		public WaterType WaterMode;

		/// <summary>Which water profile the cell draws with, so neighbouring cells of one body of water share its look.</summary>
		public byte WaterProfileIndex;

		/// <summary>The height of the water surface over this cell, which is zero when the cell carries none.</summary>
		public float WaterHeight;

		/// <summary>States a cell's four corner heights and the water it carries.</summary>
		/// <param name="nw">The height of the north-west corner.</param>
		/// <param name="ne">The height of the north-east corner.</param>
		/// <param name="se">The height of the south-east corner.</param>
		/// <param name="sw">The height of the south-west corner.</param>
		/// <param name="waterMode">How the cell carries water.</param>
		/// <param name="waterProfileIndex">Which water profile the cell draws with.</param>
		/// <param name="waterHeight">The height of the water surface over the cell.</param>
		public TerrainCell(float nw, float ne, float se, float sw, WaterType waterMode = WaterType.None, byte waterProfileIndex = 0, float waterHeight = 0f)
		{
			_yNW = Math.Clamp(nw, MIN_Y, MAX_Y);
			_yNE = Math.Clamp(ne, MIN_Y, MAX_Y);
			_ySE = Math.Clamp(se, MIN_Y, MAX_Y);
			_ySW = Math.Clamp(sw, MIN_Y, MAX_Y);
			_centerHeight = Math.Clamp((_yNW + _yNE + _ySE + _ySW) * 0.25f, MIN_Y, MAX_Y);
			_macroTier = (sbyte)Math.Clamp((int)MathF.Round(_centerHeight / TIER_HEIGHT), MIN_MACRO_TIER, MAX_MACRO_TIER);
			WaterMode = waterMode;
			WaterProfileIndex = waterProfileIndex;
			WaterHeight = waterHeight;
		}

		/// <summary>States a flat cell, whose four corners all take the same height.</summary>
		/// <param name="uniformHeight">The height of every corner.</param>
		/// <param name="waterMode">How the cell carries water.</param>
		/// <param name="waterProfileIndex">Which water profile the cell draws with.</param>
		/// <param name="waterHeight">The height of the water surface over the cell.</param>
		public TerrainCell(float uniformHeight, WaterType waterMode = WaterType.None, byte waterProfileIndex = 0, float waterHeight = 0f)
			: this(uniformHeight, uniformHeight, uniformHeight, uniformHeight, waterMode, waterProfileIndex, waterHeight)
		{
		}
	}
}