using System;
using System.Runtime.CompilerServices;

namespace Realm.Ecs.Components.Terrain;

/// <summary>
///     The shroud one world keeps: what each vision group has explored, what it sees this tick, and the vision sources
///     that produced both. The buffers are unmanaged, so a grid reaches WASM linear memory without a copy.
/// </summary>
public unsafe class ShroudGridData
{
	/// <summary>One byte per cell and group: whether the group has ever seen that cell.</summary>
	public byte* ExploredCells;
	/// <summary>One byte per cell and group: whether the group sees that cell on this tick.</summary>
	public byte* VisibleCells;
	/// <summary>One byte per cell and group: how much of the cell the group sees, which partial shroud fades with.</summary>
	public byte* VisibleCoverage;
	/// <summary>Per tracked entity bookkeeping of the vision source that last touched its cells.</summary>
	public ushort* SourceMeta;
	/// <summary>The cell each tracked vision source stands in, or -1 when it reveals nothing.</summary>
	public int* SourceCells;
	/// <summary>The tick each tracked vision source last revealed at, so a source that stopped revealing can be dropped.</summary>
	public int* SourceLastSeenTick;
	/// <summary>The vision group each player index reads, so players that share vision share one set of cells.</summary>
	public byte[] GroupOfPlayer = new byte[ShroudGrid.MaxGroups];
	/// <summary>How many vision groups the cell buffers hold.</summary>
	public int GroupCount;
	/// <summary>How many cells one group's buffer holds.</summary>
	public int CellCount;
	/// <summary>The grid width in cells.</summary>
	public int GridWidth;
	/// <summary>The grid height in cells.</summary>
	public int GridHeight;
	/// <summary>Bumped on every reset, so a consumer holding a copied view knows that view is stale.</summary>
	public int Version;
	/// <summary>The newest tick any vision source was recorded at.</summary>
	public int LastSeenTick;
	/// <summary>The world size of one cell, in meters.</summary>
	public float CellSize;
	/// <summary>The world X of the grid's low corner.</summary>
	public float WorldMinX;
	/// <summary>The world Z of the grid's low corner.</summary>
	public float WorldMinZ;
	/// <summary>The world width the grid was built for.</summary>
	public float WorldWidth;
	/// <summary>The world depth the grid was built for.</summary>
	public float WorldDepth;
	/// <summary>The visibility mode the buffers were last reset with.</summary>
	public ShroudVisibilityMode AppliedVisibilityMode;

	/// <summary>Whether every buffer of the grid exists, so the grid can be read and written.</summary>
	public bool IsAllocated => ExploredCells != null && VisibleCells != null && VisibleCoverage != null && SourceMeta != null && SourceCells != null && SourceLastSeenTick != null;

	/// <summary>
	///     Sizes the grid to a world and allocates its buffers. A grid that already matches the world is left alone, so a tick
	///     that only re-reads the terrain pays nothing.
	/// </summary>
	/// <param name="worldWidth">The world width the grid must cover.</param>
	/// <param name="worldDepth">The world depth the grid must cover.</param>
	/// <returns>Whether the grid was rebuilt, which means every explored and visible cell was cleared.</returns>
	public bool EnsureLayout(float worldWidth, float worldDepth)
	{
		if (worldWidth <= 0.0001f) worldWidth = 1f;
		if (worldDepth <= 0.0001f) worldDepth = 1f;

		ShroudGrid.ResolveGrid(worldWidth, worldDepth, out float cellSize, out int gridWidth, out int gridHeight);

		bool layoutMatches = IsAllocated
		                     && GridWidth == gridWidth
		                     && GridHeight == gridHeight
		                     && MathF.Abs(CellSize - cellSize) < 0.0001f
		                     && MathF.Abs(WorldWidth - worldWidth) < 0.0001f
		                     && MathF.Abs(WorldDepth - worldDepth) < 0.0001f;
		if (layoutMatches) return false;

		int groupCapacity = GroupCount > 0 ? GroupCount : 1;
		ReleaseBuffers();

		GroupCount = groupCapacity;
		GridWidth = gridWidth;
		GridHeight = gridHeight;
		CellCount = gridWidth * gridHeight;
		CellSize = cellSize;
		WorldWidth = worldWidth;
		WorldDepth = worldDepth;
		WorldMinX = worldWidth * -0.5f;
		WorldMinZ = worldDepth * -0.5f;
		Version = 0;
		LastSeenTick = 0;
		AllocateBuffers(groupCapacity);

		return true;
	}

	/// <summary>
	///     Grows the cell buffers to hold more vision groups, copying what each group already explored. A request beyond the
	///     engine's group limit is clamped instead of refused, because a map with many players still needs a grid.
	/// </summary>
	/// <param name="requiredGroupCount">The number of vision groups the buffers must hold.</param>
	public void EnsureGroupCapacity(int requiredGroupCount)
	{
		if (!IsAllocated) return;
		if (requiredGroupCount <= GroupCount) return;
		if (requiredGroupCount > ShroudGrid.MaxGroups) requiredGroupCount = ShroudGrid.MaxGroups;

		int previousBufferLength = GroupCount * CellCount;
		int requiredBufferLength = requiredGroupCount * CellCount;

		byte* expandedExploredCells = (byte*)ShroudGrid.AllocateZeroed((nuint)requiredBufferLength);
		byte* expandedVisibleCells = (byte*)ShroudGrid.AllocateZeroed((nuint)requiredBufferLength);
		byte* expandedVisibleCoverage = (byte*)ShroudGrid.AllocateZeroed((nuint)requiredBufferLength);

		new Span<byte>(ExploredCells, previousBufferLength).CopyTo(new Span<byte>(expandedExploredCells, requiredBufferLength));
		new Span<byte>(VisibleCells, previousBufferLength).CopyTo(new Span<byte>(expandedVisibleCells, requiredBufferLength));
		new Span<byte>(VisibleCoverage, previousBufferLength).CopyTo(new Span<byte>(expandedVisibleCoverage, requiredBufferLength));

		if (AppliedVisibilityMode == ShroudVisibilityMode.Partial)
		{
			new Span<byte>(expandedExploredCells + previousBufferLength, requiredBufferLength - previousBufferLength).Fill(1);
		}

		ShroudGrid.Free(ExploredCells);
		ShroudGrid.Free(VisibleCells);
		ShroudGrid.Free(VisibleCoverage);

		ExploredCells = expandedExploredCells;
		VisibleCells = expandedVisibleCells;
		VisibleCoverage = expandedVisibleCoverage;
		GroupCount = requiredGroupCount;
	}

	/// <summary>
	///     Clears every cell of every group and forgets the tracked vision sources. Partial visibility keeps exploration on,
	///     because that mode shows explored ground as dim rather than dark.
	/// </summary>
	/// <param name="visibilityMode">The visibility mode the new grid is used in.</param>
	public void ResetGroupData(ShroudVisibilityMode visibilityMode)
	{
		if (!IsAllocated) return;

		int cellBufferLength = GroupCount * CellCount;
		new Span<byte>(ExploredCells, cellBufferLength).Clear();
		new Span<byte>(VisibleCells, cellBufferLength).Clear();
		new Span<byte>(VisibleCoverage, cellBufferLength).Clear();
		new Span<ushort>(SourceMeta, ShroudGrid.MaxTrackedEntities).Clear();
		new Span<int>(SourceLastSeenTick, ShroudGrid.MaxTrackedEntities).Clear();
		new Span<int>(SourceCells, ShroudGrid.MaxTrackedEntities).Fill(-1);

		if (visibilityMode == ShroudVisibilityMode.Partial)
		{
			new Span<byte>(ExploredCells, cellBufferLength).Fill(1);
		}

		AppliedVisibilityMode = visibilityMode;
		LastSeenTick = 0;
		Version++;
	}

	/// <summary>Frees the grid's buffers and forgets its layout. The grid cannot be read until it is laid out again.</summary>
	public void Release()
	{
		ReleaseBuffers();
		GroupCount = 0;
		CellCount = 0;
		GridWidth = 0;
		GridHeight = 0;
		CellSize = 0f;
		WorldMinX = 0f;
		WorldMinZ = 0f;
		WorldWidth = 0f;
		WorldDepth = 0f;
		Version = 0;
		LastSeenTick = 0;
	}

	/// <summary>Resolves the vision group a player index reads, or -1 for an index the grid does not track.</summary>
	/// <param name="playerIndex">The player index the shroud state names.</param>
	/// <returns>The vision group that player reads, or -1.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public int GetGroupIndex(int playerIndex)
	{
		if ((uint)playerIndex >= (uint)GroupOfPlayer.Length) return -1;
		return GroupOfPlayer[playerIndex];
	}

	/// <summary>Turns a world position into a cell index, so a caller can ask whether that ground is visible.</summary>
	/// <param name="worldX">The world X to resolve.</param>
	/// <param name="worldZ">The world Z to resolve.</param>
	/// <param name="cellIndex">The cell the position falls in, or -1 when it falls outside the grid.</param>
	/// <returns>Whether the position is inside the grid.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public bool TryGetCellIndex(float worldX, float worldZ, out int cellIndex)
	{
		if (!IsAllocated)
		{
			cellIndex = -1;
			return false;
		}

		return ShroudGrid.TryGetCellIndex(worldX, worldZ, WorldMinX, WorldMinZ, CellSize, GridWidth, GridHeight, out cellIndex);
	}

	/// <summary>Whether a group has ever seen a cell, which is what partial shroud draws dim.</summary>
	/// <param name="cellIndex">The cell to test.</param>
	/// <param name="groupIndex">The vision group that reads the cell.</param>
	/// <returns>Whether the group explored the cell; false for any index outside the grid.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public bool IsExplored(int cellIndex, int groupIndex)
	{
		if (!IsAllocated || (uint)cellIndex >= (uint)CellCount || (uint)groupIndex >= (uint)GroupCount) return false;
		return ExploredCells[groupIndex * CellCount + cellIndex] != 0;
	}

	/// <summary>Whether a group sees a cell on this tick, which decides what it may target and draw.</summary>
	/// <param name="cellIndex">The cell to test.</param>
	/// <param name="groupIndex">The vision group that reads the cell.</param>
	/// <returns>Whether the group sees the cell; false for any index outside the grid.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public bool IsVisible(int cellIndex, int groupIndex)
	{
		if (!IsAllocated || (uint)cellIndex >= (uint)CellCount || (uint)groupIndex >= (uint)GroupCount) return false;
		return VisibleCells[groupIndex * CellCount + cellIndex] != 0;
	}

	private void AllocateBuffers(int groupCapacity)
	{
		int cellBufferLength = groupCapacity * CellCount;
		ExploredCells = (byte*)ShroudGrid.AllocateZeroed((nuint)cellBufferLength);
		VisibleCells = (byte*)ShroudGrid.AllocateZeroed((nuint)cellBufferLength);
		VisibleCoverage = (byte*)ShroudGrid.AllocateZeroed((nuint)cellBufferLength);
		SourceMeta = (ushort*)ShroudGrid.AllocateZeroed((nuint)(ShroudGrid.MaxTrackedEntities * sizeof(ushort)));
		SourceCells = (int*)ShroudGrid.AllocateZeroed((nuint)(ShroudGrid.MaxTrackedEntities * sizeof(int)));
		SourceLastSeenTick = (int*)ShroudGrid.AllocateZeroed((nuint)(ShroudGrid.MaxTrackedEntities * sizeof(int)));

		for (int entityId = 0; entityId < ShroudGrid.MaxTrackedEntities; entityId++)
		{
			SourceCells[entityId] = -1;
		}

		for (int playerIndex = 0; playerIndex < ShroudGrid.MaxGroups; playerIndex++)
		{
			GroupOfPlayer[playerIndex] = (byte)playerIndex;
		}
	}

	private void ReleaseBuffers()
	{
		ShroudGrid.Free(ExploredCells);
		ShroudGrid.Free(VisibleCells);
		ShroudGrid.Free(VisibleCoverage);
		ShroudGrid.Free(SourceMeta);
		ShroudGrid.Free(SourceCells);
		ShroudGrid.Free(SourceLastSeenTick);

		ExploredCells = null;
		VisibleCells = null;
		VisibleCoverage = null;
		SourceMeta = null;
		SourceCells = null;
		SourceLastSeenTick = null;
	}
}
