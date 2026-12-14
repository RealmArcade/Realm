using System;
using DotRecast.Detour;
using Realm.Ecs.Components.Terrain;

namespace Realm.Ecs.Services;

/// <summary>
///     What a world's navigation looked like at one instant: the pathing grid it was built from, the mesh baked over it
///     and the obstacle volumes the bake consumed. Two processes that agree on all three route a unit the same way, so
///     this is what the authority's copy is measured against.
/// </summary>
public struct NavigationParityDigest
{
	/// <summary>Whether the world carried terrain at all, because a world without it digests nothing.</summary>
	public bool HasTerrainState;
	/// <summary>Whether the terrain carried a baked nav mesh at the captured instant.</summary>
	public bool HasNavMesh;
	/// <summary>The pathing grid width in cells.</summary>
	public int Width;
	/// <summary>The pathing grid depth in cells.</summary>
	public int Depth;
	/// <summary>A hash of every cell's pathing code, which is the input the bake read.</summary>
	public uint PathingHash;
	/// <summary>How many cells allow any movement at all.</summary>
	public int WalkableCellCount;
	/// <summary>How many cells allow no movement at all.</summary>
	public int BlockedCellCount;
	/// <summary>How many navigation polygons the baked mesh holds.</summary>
	public int PolyCount;
	/// <summary>How many of those polygons are ground, so a mesh that lost a cliff still differs.</summary>
	public int GroundPolyCount;
	/// <summary>A hash of every polygon's centre, flags, area and vertex count.</summary>
	public uint PolyHash;
	/// <summary>How many obstacle volumes the bake consumed.</summary>
	public int ObstacleVolumeCount;
	/// <summary>A hash of every obstacle volume's position and radius.</summary>
	public uint ObstacleHash;

	/// <summary>Whether two digests were taken over the same pathing grid, which is what decides a route before the bake.</summary>
	/// <param name="other">The digest to compare against.</param>
	/// <returns>Whether the grid matches in size, hash and walkable and blocked counts.</returns>
	public bool HasEqualPathing(in NavigationParityDigest other)
	{
		return Width == other.Width
			&& Depth == other.Depth
			&& PathingHash == other.PathingHash
			&& WalkableCellCount == other.WalkableCellCount
			&& BlockedCellCount == other.BlockedCellCount;
	}

	/// <summary>Whether two digests were taken over the same baked mesh, which is what a unit actually walks on.</summary>
	/// <param name="other">The digest to compare against.</param>
	/// <returns>Whether both worlds hold a mesh and the meshes match in size and hash.</returns>
	public bool HasEqualNavMesh(in NavigationParityDigest other)
	{
		return HasNavMesh == other.HasNavMesh
			&& PolyCount == other.PolyCount
			&& GroundPolyCount == other.GroundPolyCount
			&& PolyHash == other.PolyHash;
	}

	/// <summary>
	///     Takes the digest of one world. The nav mesh service is passed in rather than read from a global because the
	///     authority and a client each have their own, and a digest of the wrong one would compare a world against itself.
	/// </summary>
	public static NavigationParityDigest Capture(EcsWorld? world, Entity worldEntity, TerrainNavMeshService? navMeshService)
	{
		NavigationParityDigest digest = default;
		if (world == null || worldEntity == Entity.Null) return digest;
		if (!world.IsAlive(worldEntity) || !world.Has<TerrainState>(worldEntity)) return digest;

		TerrainState state = world.Get<TerrainState>(worldEntity);
		digest.HasTerrainState = true;
		digest.Width = state.Width;
		digest.Depth = state.Depth;
		CapturePathing(ref digest, in state);
		CaptureNavMesh(ref digest, in state);
		CaptureObstacleVolumes(ref digest, navMeshService);
		return digest;
	}

	/// <summary>
	///     Hashes the obstacle volumes the mesh was baked from. Two meshes that were built from the same volumes and the
	///     same terrain are the same mesh, so this is the input a differing mesh is reported against.
	/// </summary>
	private static void CaptureObstacleVolumes(ref NavigationParityDigest digest, TerrainNavMeshService? navMeshService)
	{
		if (navMeshService == null) return;

		ReadOnlySpan<System.Numerics.Vector3> positions = navMeshService.BakedObstaclePositions;
		ReadOnlySpan<float> radii = navMeshService.BakedObstacleRadii;
		uint hash = 2166136261u;
		for (int index = 0; index < positions.Length; index++)
		{
			unchecked
			{
				hash = (hash ^ (uint)(int)MathF.Round(positions[index].X * 100f)) * 16777619u;
				hash = (hash ^ (uint)(int)MathF.Round(positions[index].Z * 100f)) * 16777619u;
				hash = (hash ^ (uint)(int)MathF.Round(radii[index] * 100f)) * 16777619u;
			}
		}

		digest.ObstacleVolumeCount = positions.Length;
		digest.ObstacleHash = hash;
	}

	private static void CapturePathing(ref NavigationParityDigest digest, in TerrainState state)
	{
		int[,]? pathingCodes = state.PathingCodes;
		if (pathingCodes == null) return;

		int width = Math.Min(pathingCodes.GetLength(0), state.Width);
		int depth = Math.Min(pathingCodes.GetLength(1), state.Depth);
		uint hash = 2166136261u;
		int walkableCells = 0;
		int blockedCells = 0;
		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				int code = pathingCodes[x, z];
				if (code == (int)TerrainPathingFlags.None) blockedCells++;
				else walkableCells++;
				unchecked
				{
					hash = (hash ^ (uint)x) * 16777619u;
					hash = (hash ^ (uint)z) * 16777619u;
					hash = (hash ^ (uint)code) * 16777619u;
				}
			}
		}

		digest.PathingHash = hash;
		digest.WalkableCellCount = walkableCells;
		digest.BlockedCellCount = blockedCells;
	}

	private static void CaptureNavMesh(ref NavigationParityDigest digest, in TerrainState state)
	{
		DtNavMesh? navMesh = state.NavMesh;
		if (navMesh == null) return;

		digest.HasNavMesh = true;
		uint hash = 2166136261u;
		int polyCount = 0;
		int groundPolyCount = 0;
		int maxTiles = navMesh.GetMaxTiles();
		for (int tileIndex = 0; tileIndex < maxTiles; tileIndex++)
		{
			DtMeshTile? tile = navMesh.GetTile(tileIndex);
			if (tile?.data?.header == null) continue;

			long polyRefBase = navMesh.GetPolyRefBase(tile);
			for (int polyIndex = 0; polyIndex < tile.data.header.polyCount; polyIndex++)
			{
				DtPoly poly = tile.data.polys[polyIndex];
				CalculatePolyCenter(tile, poly, out float centerX, out float centerZ);
				long polyRef = polyRefBase | (long)polyIndex;
				navMesh.GetPolyFlags(polyRef, out int polyFlags);
				navMesh.GetPolyArea(polyRef, out int polyArea);
				bool isGround = (polyFlags & (int)TerrainPathingFlags.Ground) != 0;
				polyCount++;
				if (isGround) groundPolyCount++;
				unchecked
				{
					hash = (hash ^ (uint)(int)MathF.Round(centerX * 100f)) * 16777619u;
					hash = (hash ^ (uint)(int)MathF.Round(centerZ * 100f)) * 16777619u;
					hash = (hash ^ (uint)polyFlags) * 16777619u;
					hash = (hash ^ (uint)polyArea) * 16777619u;
					hash = (hash ^ (uint)poly.vertCount) * 16777619u;
				}
			}
		}

		digest.PolyCount = polyCount;
		digest.GroundPolyCount = groundPolyCount;
		digest.PolyHash = hash;
	}

	private static void CalculatePolyCenter(DtMeshTile tile, DtPoly poly, out float centerX, out float centerZ)
	{
		float sumX = 0f;
		float sumZ = 0f;
		int vertexCount = poly.vertCount;
		for (int vertexIndex = 0; vertexIndex < vertexCount; vertexIndex++)
		{
			int vertexOffset = poly.verts[vertexIndex] * 3;
			sumX += tile.data.verts[vertexOffset];
			sumZ += tile.data.verts[vertexOffset + 2];
		}

		if (vertexCount <= 0)
		{
			centerX = 0f;
			centerZ = 0f;
			return;
		}

		centerX = sumX / vertexCount;
		centerZ = sumZ / vertexCount;
	}
}
