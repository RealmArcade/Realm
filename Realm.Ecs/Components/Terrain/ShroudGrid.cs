using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Terrain;

/// <summary>
///     The geometry and the packing rules a shroud grid is built from. The grid itself is a set of unmanaged byte arrays,
///     so the arithmetic that turns a world position into a cell lives here as static helpers instead of on the data.
/// </summary>
public static class ShroudGrid
{
	/// <summary>The shroud cell size the grid prefers, in world units. A map too large for <see cref="MaxCellsPerAxis" /> cells grows the cell instead.</summary>
	public const float TargetCellSize = 2f;

	/// <summary>The most cells the grid may have along either axis, which bounds the memory one shroud grid spends.</summary>
	public const int MaxCellsPerAxis = 256;

	/// <summary>
	///     The most players the grid tracks, indexed by player slot. Players that share vision are merged into one vision
	///     group, so the grid describes sight per group rather than per player.
	/// </summary>
	public const int MaxGroups = 25;

	/// <summary>The largest radius one vision disc may have, in cells; a longer sight range is clamped so a disc stays cheap.</summary>
	public const int MaxVisionRadiusCells = 96;

	/// <summary>The light factor applied to ground decoration in a cell that has been explored but is not currently visible.</summary>
	public const float ExploredLightFactor = 0.45f;

	/// <summary>The most entities the grid tracks a vision source for, which is every entity the world can hold.</summary>
	public const int MaxTrackedEntities = EcsWorld.MAX_ENTITIES;
	private const int MaxGroupFieldShift = 8;
	private const int GroupFieldMask = 0xFF;

	/// <summary>
	///     Chooses the cell size and the grid dimensions for a map of the stated world size, growing the cell until the grid
	///     fits within <see cref="MaxCellsPerAxis" /> cells on either axis.
	/// </summary>
	/// <param name="worldWidth">The width of the map in world units.</param>
	/// <param name="worldDepth">The depth of the map in world units.</param>
	/// <param name="cellSize">The cell size the grid is held at, in world units.</param>
	/// <param name="gridWidth">The number of cells along the X axis.</param>
	/// <param name="gridHeight">The number of cells along the Z axis.</param>
	public static void ResolveGrid(float worldWidth, float worldDepth, out float cellSize, out int gridWidth, out int gridHeight)
	{
		if (worldWidth <= 0.0001f) worldWidth = 1f;
		if (worldDepth <= 0.0001f) worldDepth = 1f;

		cellSize = TargetCellSize;
		float requiredCellSize = MathF.Max(worldWidth, worldDepth) / MaxCellsPerAxis;
		if (requiredCellSize > cellSize) cellSize = requiredCellSize;

		gridWidth = (int)MathF.Ceiling(worldWidth / cellSize);
		gridHeight = (int)MathF.Ceiling(worldDepth / cellSize);
		if (gridWidth < 1) gridWidth = 1;
		if (gridWidth > MaxCellsPerAxis) gridWidth = MaxCellsPerAxis;
		if (gridHeight < 1) gridHeight = 1;
		if (gridHeight > MaxCellsPerAxis) gridHeight = MaxCellsPerAxis;
	}

	/// <summary>Finds the cell that contains a world position.</summary>
	/// <param name="worldX">The world X of the position.</param>
	/// <param name="worldZ">The world Z of the position.</param>
	/// <param name="worldMinX">The world X of the map's lower corner, which is cell 0's edge.</param>
	/// <param name="worldMinZ">The world Z of the map's lower corner.</param>
	/// <param name="cellSize">The cell size the grid is held at, in world units.</param>
	/// <param name="gridWidth">The number of cells along the X axis.</param>
	/// <param name="gridHeight">The number of cells along the Z axis.</param>
	/// <param name="cellIndex">The cell's index, or minus one when the position is off the grid.</param>
	/// <returns>True when the position lies inside the grid.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static bool TryGetCellIndex(float worldX, float worldZ, float worldMinX, float worldMinZ, float cellSize, int gridWidth, int gridHeight, out int cellIndex)
	{
		if (cellSize <= 0f || gridWidth <= 0 || gridHeight <= 0)
		{
			cellIndex = -1;
			return false;
		}

		int cellX = (int)MathF.Floor((worldX - worldMinX) / cellSize);
		int cellZ = (int)MathF.Floor((worldZ - worldMinZ) / cellSize);
		if ((uint)cellX >= (uint)gridWidth || (uint)cellZ >= (uint)gridHeight)
		{
			cellIndex = -1;
			return false;
		}

		cellIndex = cellZ * gridWidth + cellX;
		return true;
	}

	/// <summary>Reads the X of a cell index, which a vision disc walks around its centre.</summary>
	/// <param name="cellIndex">The index of the cell.</param>
	/// <param name="gridWidth">The number of cells along the X axis.</param>
	/// <returns>The cell's column.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static int GetCellX(int cellIndex, int gridWidth)
	{
		return gridWidth > 0 ? cellIndex % gridWidth : 0;
	}

	/// <summary>Reads the Z of a cell index, which a vision disc walks around its centre.</summary>
	/// <param name="cellIndex">The index of the cell.</param>
	/// <param name="gridWidth">The number of cells along the X axis.</param>
	/// <returns>The cell's row.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static int GetCellZ(int cellIndex, int gridWidth)
	{
		return gridWidth > 0 ? cellIndex / gridWidth : 0;
	}

	/// <summary>
	///     Packs a vision source's group and radius into the one value the grid keeps per entity, so removing its disc
	///     later takes away exactly the cells it added.
	/// </summary>
	/// <param name="groupIndex">The vision group the source sees for, from zero up to <see cref="MaxGroups" />.</param>
	/// <param name="radiusCells">The radius of the source's disc, in cells.</param>
	/// <returns>The packed group and radius.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static ushort PackSourceMeta(int groupIndex, int radiusCells)
	{
		return (ushort)((radiusCells & GroupFieldMask) | ((groupIndex & GroupFieldMask) << MaxGroupFieldShift));
	}

	/// <summary>Reads the radius out of a packed vision source.</summary>
	/// <param name="sourceMeta">The value <see cref="PackSourceMeta" /> produced.</param>
	/// <returns>The radius, in cells.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static int GetSourceRadius(ushort sourceMeta)
	{
		return sourceMeta & GroupFieldMask;
	}

	/// <summary>Reads the vision group out of a packed vision source.</summary>
	/// <param name="sourceMeta">The value <see cref="PackSourceMeta" /> produced.</param>
	/// <returns>The vision group the source sees for.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static int GetSourceGroup(ushort sourceMeta)
	{
		return (sourceMeta >> MaxGroupFieldShift) & GroupFieldMask;
	}

	/// <summary>
	///     Adds one vision disc to a group's grid, marking the cells it covers as visible and as explored. A cell stays
	///     explored after the disc leaves, which is what draws ground the player has seen but cannot see now.
	/// </summary>
	/// <param name="exploredCells">The group's explored flags, one byte per cell.</param>
	/// <param name="visibleCells">The group's visible flags, one byte per cell.</param>
	/// <param name="visibleCounts">How many visible discs cover each cell, so removing one keeps the rest visible.</param>
	/// <param name="cellCount">The number of cells, which every array above holds.</param>
	/// <param name="groupIndex">The vision group the disc belongs to.</param>
	/// <param name="centerCellX">The column of the cell the disc is centered on.</param>
	/// <param name="centerCellZ">The row of the cell the disc is centered on.</param>
	/// <param name="radiusCells">The radius of the disc, in cells.</param>
	/// <param name="gridWidth">The number of cells along the X axis.</param>
	/// <param name="gridHeight">The number of cells along the Z axis.</param>
	/// <returns>True when any cell changed, so a caller can skip redrawing a grid that stayed the same.</returns>
	public static unsafe bool AddVisionDisc(byte* exploredCells, byte* visibleCells, byte* visibleCounts, int cellCount, int groupIndex, int centerCellX, int centerCellZ, int radiusCells, int gridWidth, int gridHeight)
	{
		if (exploredCells == null || visibleCells == null || visibleCounts == null || cellCount <= 0) return false;
		return ModifyVisionDisc(true, exploredCells, visibleCells, visibleCounts, cellCount, groupIndex, centerCellX, centerCellZ, radiusCells, gridWidth, gridHeight);
	}

	/// <summary>
	///     Takes one vision disc away from a group's grid, leaving a cell visible while another disc still covers it and
	///     leaving explored cells explored.
	/// </summary>
	/// <param name="visibleCells">The group's visible flags, one byte per cell.</param>
	/// <param name="visibleCounts">How many visible discs cover each cell.</param>
	/// <param name="cellCount">The number of cells, which both arrays above hold.</param>
	/// <param name="groupIndex">The vision group the disc belonged to.</param>
	/// <param name="centerCellX">The column of the cell the disc was centered on.</param>
	/// <param name="centerCellZ">The row of the cell the disc was centered on.</param>
	/// <param name="radiusCells">The radius of the disc, in cells.</param>
	/// <param name="gridWidth">The number of cells along the X axis.</param>
	/// <param name="gridHeight">The number of cells along the Z axis.</param>
	/// <returns>True when any cell changed, so a caller can skip redrawing a grid that stayed the same.</returns>
	public static unsafe bool RemoveVisionDisc(byte* visibleCells, byte* visibleCounts, int cellCount, int groupIndex, int centerCellX, int centerCellZ, int radiusCells, int gridWidth, int gridHeight)
	{
		if (visibleCells == null || visibleCounts == null || cellCount <= 0) return false;
		return ModifyVisionDisc(false, null, visibleCells, visibleCounts, cellCount, groupIndex, centerCellX, centerCellZ, radiusCells, gridWidth, gridHeight);
	}

	private static unsafe bool ModifyVisionDisc(bool isAdd, byte* exploredCells, byte* visibleCells, byte* visibleCounts, int cellCount, int groupIndex, int centerCellX, int centerCellZ, int radiusCells, int gridWidth, int gridHeight)
	{
		if (radiusCells < 1) radiusCells = 1;
		if (radiusCells > MaxVisionRadiusCells) radiusCells = MaxVisionRadiusCells;

		int groupOffset = groupIndex * cellCount;
		int radiusSquared = radiusCells * radiusCells;
		int startX = Math.Max(0, centerCellX - radiusCells);
		int endX = Math.Min(gridWidth - 1, centerCellX + radiusCells);
		int startZ = Math.Max(0, centerCellZ - radiusCells);
		int endZ = Math.Min(gridHeight - 1, centerCellZ + radiusCells);
		bool changed = false;

		for (int cellZ = startZ; cellZ <= endZ; cellZ++)
		{
			int offsetZ = cellZ - centerCellZ;
			int rowOffset = offsetZ * offsetZ;
			int rowStart = groupOffset + cellZ * gridWidth;

			for (int cellX = startX; cellX <= endX; cellX++)
			{
				int offsetX = cellX - centerCellX;
				if ((offsetX * offsetX + rowOffset) > radiusSquared) continue;

				int index = rowStart + cellX;

				if (isAdd)
				{
					if (exploredCells[index] == 0)
					{
						exploredCells[index] = 1;
						changed = true;
					}

					byte coverage = visibleCounts[index];
					if (coverage == 0)
					{
						visibleCells[index] = 1;
						changed = true;
					}

					if (coverage < byte.MaxValue) visibleCounts[index] = (byte)(coverage + 1);
				}
				else
				{
					byte coverage = visibleCounts[index];
					if (coverage == 0) continue;

					coverage--;
					visibleCounts[index] = coverage;
					if (coverage == 0)
					{
						visibleCells[index] = 0;
						changed = true;
					}
				}
			}
		}

		return changed;
	}

	/// <summary>
	///     Allocates native memory cleared to zero for the grid's cell arrays, which the grid owns itself rather than on the
	///     managed heap the simulation tick must not grow.
	/// </summary>
	/// <param name="byteCount">The number of bytes to allocate.</param>
	/// <returns>The memory, or null for a request of no bytes.</returns>
	public static unsafe void* AllocateZeroed(nuint byteCount)
	{
		if (byteCount == 0) return null;
		return NativeMemory.AllocZeroed(byteCount);
	}

	/// <summary>Releases memory the grid allocated, so a released grid leaves nothing behind.</summary>
	/// <param name="memory">The memory to release, or null for a grid that allocated none.</param>
	public static unsafe void Free(void* memory)
	{
		if (memory == null) return;
		NativeMemory.Free(memory);
	}
}
