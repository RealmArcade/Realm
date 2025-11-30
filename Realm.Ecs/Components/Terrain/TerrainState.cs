using System;
using System.Runtime.InteropServices;
using DotRecast.Detour;

namespace Realm.Ecs.Components.Terrain;

/// <summary>
/// Holds global terrain grid dimensions, height cells, navmesh handles, and pathing codes.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct TerrainState
{
	public const float DefaultQuadSize = 2.0f;
	public const float DefaultCellSize = .5f;

	/// <summary>The number of cells along the X axis; one cell spans one <see cref="QuadSize" /> of world space.</summary>
	public int Width;

	/// <summary>The number of cells along the Z axis; one cell spans one <see cref="QuadSize" /> of world space.</summary>
	public int Depth;

	/// <summary>The world size of one cell along X and Z, which turns a cell index into a world position and back.</summary>
	public float QuadSize;

	/// <summary>The cell size the navmesh is baked at, or zero to fall back to <see cref="DefaultCellSize" /> when it is built.</summary>
	public float CellSize;

	/// <summary>The cold payload handle that holds the cells, or zero when this state carries none.</summary>
	public int CellsHandle;

	/// <summary>The cold payload handle that holds the movement flags of every cell, or zero when this state carries none.</summary>
	public int PathingCodesHandle;

	/// <summary>The cold payload handle that holds the baked navmesh, or zero when the terrain has not been baked.</summary>
	public int NavMeshHandle;

	/// <summary>The cold payload handle that holds the query over the baked navmesh, or zero while the mesh is unbaked.</summary>
	public int NavMeshQueryHandle;

	/// <summary>The cold payload handle that holds the texture swatch parameters, or zero before the client states them.</summary>
	public int SwatchConfigsHandle;

	/// <summary>The height of every cell corner, read and written through the payload handle this state carries.</summary>
	public TerrainCell[,]? Cells
	{
		get => ColdPayloadRegistry<TerrainCell[,]>.Get(CellsHandle);
		set => CellsHandle = ColdPayloadRegistry<TerrainCell[,]>.Register(value);
	}

	/// <summary>The movement flags of every cell, one entry per cell, which say what may cross it and what may be built on it.</summary>
	public int[,]? PathingCodes
	{
		get => ColdPayloadRegistry<int[,]>.Get(PathingCodesHandle);
		set => PathingCodesHandle = ColdPayloadRegistry<int[,]>.Register(value);
	}

	/// <summary>The navmesh baked from the cell heights, which unit movement paths through.</summary>
	public DtNavMesh? NavMesh
	{
		get => ColdPayloadRegistry<DtNavMesh>.Get(NavMeshHandle);
		set => NavMeshHandle = ColdPayloadRegistry<DtNavMesh>.Register(value);
	}

	/// <summary>The query object that reads paths out of the baked navmesh.</summary>
	public DtNavMeshQuery? NavMeshQuery
	{
		get => ColdPayloadRegistry<DtNavMeshQuery>.Get(NavMeshQueryHandle);
		set => NavMeshQueryHandle = ColdPayloadRegistry<DtNavMeshQuery>.Register(value);
	}

	/// <summary>The height-blend parameters of each texture swatch, which the terrain shader blends the ground textures with.</summary>
	public TerrainSwatchConfig[]? SwatchConfigs
	{
		get => ColdPayloadRegistry<TerrainSwatchConfig[]>.Get(SwatchConfigsHandle);
		set => SwatchConfigsHandle = ColdPayloadRegistry<TerrainSwatchConfig[]>.Register(value);
	}

	/// <summary>
	///     The cell corner heights as a dense grid one sample wider and deeper than the cell grid, computed on every read
	///     from the cells this state holds.
	/// </summary>
	public float[,]? Heights => CalculateHeights(Width, Depth, Cells);

	/// <summary>
	///     Collects the corner heights of every cell into one grid whose edges repeat the last cell's corners, which is the
	///     sample-per-vertex layout the terrain height file uses.
	/// </summary>
	/// <param name="width">The number of cells along the X axis.</param>
	/// <param name="depth">The number of cells along the Z axis.</param>
	/// <param name="cells">The cells to read, or null for a terrain that has none.</param>
	/// <returns>The corner heights, or null when the cells are missing or the grid has no size.</returns>
	public static float[,]? CalculateHeights(int width, int depth, TerrainCell[,]? cells)
	{
		if (cells == null || width <= 0 || depth <= 0) return null;
		int w = cells.GetLength(0);
		int d = cells.GetLength(1);
		float[,] result = new float[w + 1, d + 1];
		for (int x = 0; x < w; x++)
		{
			for (int z = 0; z < d; z++)
			{
				result[x, z] = cells[x, z].Y_NW;
			}
			result[x, d] = cells[x, d - 1].Y_SW;
		}
		for (int z = 0; z < d; z++)
		{
			result[w, z] = cells[w - 1, z].Y_NE;
		}
		result[w, d] = cells[w - 1, d - 1].Y_SE;
		return result;
	}

	/// <summary>
	///     Builds the cells from a corner height grid, taking each cell's four corners from the samples around it so
	///     neighbouring cells share edges and no seam opens between them.
	/// </summary>
	/// <param name="width">The number of cells along the X axis.</param>
	/// <param name="depth">The number of cells along the Z axis.</param>
	/// <param name="heights">The corner heights to read, or null for a terrain that has none.</param>
	/// <param name="existingCells">
	///     The cells this terrain already had, whose water state is copied over; the height grid states no water, so a
	///     rebuild would otherwise drain every lake on the map.
	/// </param>
	/// <returns>The built cells, or null when the heights are missing or the grid has no size.</returns>
	public static TerrainCell[,]? CalculateCells(int width, int depth, float[,]? heights, TerrainCell[,]? existingCells = null)
	{
		if (heights == null || width <= 0 || depth <= 0) return null;
		var cells = new TerrainCell[width, depth];
		for (int x = 0; x < width; x++)
		{
			for (int z = 0; z < depth; z++)
			{
				int x0 = Math.Min(x, heights.GetLength(0) - 1);
				int z0 = Math.Min(z, heights.GetLength(1) - 1);
				int x1 = Math.Min(x + 1, heights.GetLength(0) - 1);
				int z1 = Math.Min(z + 1, heights.GetLength(1) - 1);

				float nw = heights[x0, z0];
				float ne = heights[x1, z0];
				float sw = heights[x0, z1];
				float se = heights[x1, z1];

				WaterType wMode = WaterType.None;
				byte wProfile = 0;
				float wHeight = 0f;

				if (existingCells != null && x < existingCells.GetLength(0) && z < existingCells.GetLength(1))
				{
					wMode = existingCells[x, z].WaterMode;
					wProfile = existingCells[x, z].WaterProfileIndex;
					wHeight = existingCells[x, z].WaterHeight;
				}

				cells[x, z] = new TerrainCell(nw, ne, se, sw, wMode, wProfile, wHeight);
			}
		}
		return cells;
	}

	/// <summary>Describes a terrain from cells that already exist, such as the terrain an editor is holding.</summary>
	/// <param name="width">The number of cells along the X axis.</param>
	/// <param name="depth">The number of cells along the Z axis.</param>
	/// <param name="quadSize">The world size of one cell along X and Z.</param>
	/// <param name="cellSize">The navmesh bake cell size, or zero for the default.</param>
	/// <param name="cells">The cells of the terrain.</param>
	/// <param name="pathingCodes">The movement flags of every cell.</param>
	/// <param name="navMesh">The baked navmesh, when the caller already has one.</param>
	/// <param name="navMeshQuery">The query over that navmesh.</param>
	public TerrainState(
		int width,
		int depth,
		float quadSize,
		float cellSize,
		TerrainCell[,]? cells,
		int[,]? pathingCodes,
		DtNavMesh? navMesh = null,
		DtNavMeshQuery? navMeshQuery = null)
	{
		Width = width;
		Depth = depth;
		QuadSize = quadSize;
		CellSize = cellSize;
		CellsHandle = ColdPayloadRegistry<TerrainCell[,]>.Register(cells);
		PathingCodesHandle = ColdPayloadRegistry<int[,]>.Register(pathingCodes);
		NavMeshHandle = ColdPayloadRegistry<DtNavMesh>.Register(navMesh);
		NavMeshQueryHandle = ColdPayloadRegistry<DtNavMeshQuery>.Register(navMeshQuery);
		SwatchConfigsHandle = 0;
	}

	/// <summary>Describes a terrain from a corner height grid, building the cells from it.</summary>
	/// <param name="width">The number of cells along the X axis.</param>
	/// <param name="depth">The number of cells along the Z axis.</param>
	/// <param name="quadSize">The world size of one cell along X and Z.</param>
	/// <param name="cellSize">The navmesh bake cell size, or zero for the default.</param>
	/// <param name="heights">The corner heights the cells are built from.</param>
	/// <param name="pathingCodes">The movement flags of every cell.</param>
	/// <param name="navMesh">The baked navmesh, when the caller already has one.</param>
	/// <param name="navMeshQuery">The query over that navmesh.</param>
	/// <param name="existingCells">
	///     The cells this terrain had before, whose water state is kept; a rebuild from heights alone would otherwise
	///     drain every lake on the map.
	/// </param>
	public TerrainState(
		int width,
		int depth,
		float quadSize,
		float cellSize,
		float[,] heights,
		int[,]? pathingCodes,
		DtNavMesh? navMesh = null,
		DtNavMeshQuery? navMeshQuery = null,
		TerrainCell[,]? existingCells = null)
	{
		Width = width;
		Depth = depth;
		QuadSize = quadSize;
		CellSize = cellSize;
		var cells = CalculateCells(width, depth, heights, existingCells);
		CellsHandle = ColdPayloadRegistry<TerrainCell[,]>.Register(cells);
		PathingCodesHandle = ColdPayloadRegistry<int[,]>.Register(pathingCodes);
		NavMeshHandle = ColdPayloadRegistry<DtNavMesh>.Register(navMesh);
		NavMeshQueryHandle = ColdPayloadRegistry<DtNavMeshQuery>.Register(navMeshQuery);
		SwatchConfigsHandle = 0;
	}

	/// <summary>Rebuilds the cells from a corner height grid, keeping the water state of the terrain as it is now.</summary>
	/// <param name="heights">The corner heights to read, or null to leave the terrain alone.</param>
	public void SetHeights(float[,]? heights)
	{
		if (heights == null) return;
		Cells = CalculateCells(Width, Depth, heights, Cells);
	}
}
