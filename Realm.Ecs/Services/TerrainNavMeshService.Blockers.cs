// Extracted from TerrainNavMeshService.cs (task 6 decomposition).
using System;
using System.Collections.Generic;
using System.Numerics;
using DotRecast.Detour;
using Realm.Ecs.Components.Terrain;

namespace Realm.Ecs.Services;

/// <summary>
///     A rectangle stood on the ground at an angle, which keeps bodies off the ground it covers while it is alive. It is
///     held against the navigation mesh polygon by polygon: a polygon is closed when it overlaps the rectangle at all, so
///     the blocked ground is the rectangle plus the parts of those polygons that lie outside it, and that reach follows
///     the mesh rather than a grid.
/// </summary>
public readonly record struct OrientedBlocker(int Handle, float CentreX, float CentreZ, float HalfLength, float HalfWidth, float YawDegrees, int Flags);

/// <summary>
///     A rectangle stood on the ground that the route planner sends units around while it stands, leaving the navigation
///     mesh as it was baked. A route keeps a fixed clearance from its edge instead of losing whole navigation polygons,
///     so the ground a body stays off is the rectangle plus that clearance rather than the rectangle plus every polygon
///     it overlaps.
/// </summary>
public readonly record struct RouteObstacle(int Handle, float CentreX, float CentreZ, float HalfLength, float HalfWidth, float YawDegrees, int Flags);

public partial class TerrainNavMeshService
{
	/// <summary>
	/// A navigation polygon and its bounds, cached so a stood rectangle can find the polygons its footprint reaches.
	/// </summary>
	private readonly record struct PolygonSlot(long PolyRef, DtMeshTile Tile, int Index, float MinX, float MaxX, float MinZ, float MaxZ);

	private readonly List<OrientedBlocker> _orientedBlockers = new();
	private readonly Dictionary<int, List<long>> _blockerPolygons = new();
	private readonly List<PolygonSlot> _polygonSlots = new();
	private int _nextBlockerHandle = 1;
	private int[,]? _blockerOwnerCodes;
	private DtNavMesh? _blockerNavMesh;
	private readonly DtQueryDefaultFilter _navigablePointFilter = new DtQueryDefaultFilter();
	private const float NavigablePointExtents = 0.25f;
	private const float RouteObstacleEdgeEpsilon = 0.02f;
	private readonly List<RouteObstacle> _routeObstacles = new();
	private int _nextRouteObstacleHandle = 1;
	private int[,]? _routeObstacleOwnerCodes;

	/// <summary>
	///     Stands an oriented rectangle on the ground, blocking the given movement flags across the whole of it, and
	///     returns the handle that takes it away again. Every navigation polygon that overlaps the rectangle is closed to
	///     those flags, so a path is never drawn through it and a body is never routed across it, and the ground a body
	///     stays off is the rectangle plus the parts of those polygons that lie outside it. Only the polygons whose bounds
	///     meet the rectangle are examined, so the work follows the ground the rectangle covers rather than the size of the
	///     mesh. Returns 0 when there is no navigation mesh to carve or the extents are not positive.
	/// </summary>
	/// <remarks>
	///     Standing the rectangle invalidates the paths of units close to it: a unit is replanned when its position, or a
	///     waypoint of the corridor it has not reached yet, lies within <c>max(halfLength, halfWidth) + 2 * quadSize</c> of
	///     the rectangle's centre on the ground plane, where <c>quadSize</c> is the size of a terrain grid cell. A replanned
	///     unit keeps the order it holds and works out a new corridor from where it stands to that order's target, so a map
	///     does not have to issue the order again. A unit whose position and remaining waypoints all lie outside that
	///     radius is left alone and keeps the corridor it already had, which means it can keep walking a detour around a
	///     rectangle that has since been removed until it receives another order.
	/// </remarks>
	public int AddOrientedBlocker(ref TerrainState state, float centreX, float centreZ, float halfLength, float halfWidth, float yawDegrees, int flags)
	{
		if (state.NavMesh == null) return 0;
		if (halfLength <= 0f || halfWidth <= 0f) return 0;

		AdoptBlockerOwner(ref state);
		bool meshApplied = BlockerMeshAppliedTo(in state);
		int handle = _nextBlockerHandle++;
		var blocker = new OrientedBlocker(handle, centreX, centreZ, halfLength, halfWidth, yawDegrees, flags);
		_orientedBlockers.Add(blocker);

		float invalidationRadius = MathF.Max(halfLength, halfWidth) + state.QuadSize * 2f;
		InvalidateIntersectingPaths(new Vector3(centreX, 0f, centreZ), invalidationRadius);

		if (meshApplied)
		{
			AddBlockerPolygons(ref state, blocker);
		}
		else
		{
			ApplyOrientedBlockers(ref state);
		}

		return handle;
	}

	/// <summary>
	///     Takes a stood rectangle away again, restoring the ground it covered, and reports whether that handle was one
	///     this instance had stood. Only the polygons that rectangle closed are revisited, and a polygon another standing
	///     rectangle still overlaps stays closed to that rectangle's flags.
	/// </summary>
	/// <remarks>
	///     Removal invalidates paths with the same rule as <c>AddOrientedBlocker</c>:
	///     a unit within <c>max(halfLength, halfWidth) + 2 * quadSize</c> of the rectangle's centre, by its position or by
	///     a waypoint it has not reached, replans from where it stands toward the order it already holds. A unit outside
	///     that radius keeps its corridor, so it can keep walking a detour around the ground that was just reopened until
	///     it receives another order.
	/// </remarks>
	public bool RemoveOrientedBlocker(ref TerrainState state, int handle)
	{
		for (int index = 0; index < _orientedBlockers.Count; index++)
		{
			if (_orientedBlockers[index].Handle != handle) continue;

			OrientedBlocker blocker = _orientedBlockers[index];
			_orientedBlockers.RemoveAt(index);
			bool hadPolygons = _blockerPolygons.Remove(handle, out List<long>? polygons);

			if (state.NavMesh != null)
			{
				if (hadPolygons && polygons is not null && BlockerMeshAppliedTo(in state))
				{
					RestoreBlockerPolygons(ref state, polygons);
				}
				else
				{
					ApplyOrientedBlockers(ref state);
				}

				float radius = MathF.Max(blocker.HalfLength, blocker.HalfWidth) + state.QuadSize * 2f;
				InvalidateIntersectingPaths(new Vector3(blocker.CentreX, 0f, blocker.CentreZ), radius);
			}

			return true;
		}

		return false;
	}

	/// <summary>
	///     The rectangles currently stood on this terrain, which is what a rebake has to reapply so a wall outlives the
	///     rebuild a building placement triggers.
	/// </summary>
	public ReadOnlySpan<OrientedBlocker> OrientedBlockers => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_orientedBlockers);

	public int AddRouteObstacle(ref TerrainState state, float centreX, float centreZ, float halfLength, float halfWidth, float yawDegrees, int flags)
	{
		if (state.NavMesh == null) return 0;
		if (halfLength <= 0f || halfWidth <= 0f) return 0;
		if (_routeObstacles.Count >= NavMeshPathfinder.MaximumRouteObstacles) return 0;

		AdoptRouteObstacleOwner(ref state);
		int handle = _nextRouteObstacleHandle++;
		var obstacle = new RouteObstacle(handle, centreX, centreZ, halfLength, halfWidth, yawDegrees, flags);
		_routeObstacles.Add(obstacle);
		InvalidatePathsCrossing(obstacle);
		return handle;
	}

	public bool RemoveRouteObstacle(int handle)
	{
		for (int index = 0; index < _routeObstacles.Count; index++)
		{
			if (_routeObstacles[index].Handle != handle) continue;

			_routeObstacles.RemoveAt(index);
			return true;
		}

		return false;
	}

	public ReadOnlySpan<RouteObstacle> RouteObstacles => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_routeObstacles);

	public bool IsInsideRouteObstacle(float worldX, float worldZ, int flags)
	{
		for (int index = 0; index < _routeObstacles.Count; index++)
		{
			RouteObstacle obstacle = _routeObstacles[index];
			if ((obstacle.Flags & flags) == 0) continue;
			if (RouteObstacleContains(obstacle, RouteObstacleFootprintHalfLength(obstacle), RouteObstacleFootprintHalfWidth(obstacle), worldX, worldZ)) return true;
		}

		return false;
	}

	private static float RouteObstacleFootprintHalfLength(in RouteObstacle obstacle) => obstacle.HalfLength + NavMeshPathfinder.RouteObstacleClearance;

	private static float RouteObstacleFootprintHalfWidth(in RouteObstacle obstacle) => obstacle.HalfWidth + NavMeshPathfinder.RouteObstacleClearance;

	private void AdoptRouteObstacleOwner(ref TerrainState state)
	{
		if (ReferenceEquals(_routeObstacleOwnerCodes, state.PathingCodes)) return;

		_routeObstacleOwnerCodes = state.PathingCodes;
		_routeObstacles.Clear();
		_nextRouteObstacleHandle = 1;
	}

	private void InvalidatePathsCrossing(in RouteObstacle obstacle)
	{
		EcsWorld? world = _context.World;
		if (world == null) return;

		_routeObstacleToInvalidate = obstacle;
		world.Query(in QueryCache.AllPositionAndMoveToAndPathFollowNoneDeadQuery, _invalidateRouteObstaclePathsDelegate);
	}

	private void InvalidateRouteObstaclePathsQueryAction(Entity entity, ref Position position, ref MoveTo moveTo, ref PathFollow pf)
	{
		RouteObstacle obstacle = _routeObstacleToInvalidate;
		float halfLength = RouteObstacleFootprintHalfLength(in obstacle);
		float halfWidth = RouteObstacleFootprintHalfWidth(in obstacle);
		if (pf.WaypointCount <= 0) return;

		float previousX = position.Value.X;
		float previousZ = position.Value.Z;
		int start = Math.Min(pf.CurrentWaypointIndex, pf.WaypointCount - 1);
		for (int index = start; index < pf.WaypointCount; index++)
		{
			Vector3 waypoint = pf.Waypoints[index];
			bool crosses = RouteObstacleCrossesSegment(in obstacle, halfLength, halfWidth, previousX, previousZ, waypoint.X, waypoint.Z);
			previousX = waypoint.X;
			previousZ = waypoint.Z;
			if (!crosses) continue;

			pf.WaypointCount = 0;
			pf.HasValidCorridor = false;
			pf.TimeSinceLastReplan = 10f;
			return;
		}
	}

	private static bool RouteObstacleContains(in RouteObstacle obstacle, float halfLength, float halfWidth, float worldX, float worldZ)
	{
		RouteObstacleAxes(obstacle.YawDegrees, out float lengthX, out float lengthZ, out float widthX, out float widthZ);
		float offsetX = worldX - obstacle.CentreX;
		float offsetZ = worldZ - obstacle.CentreZ;
		float alongLength = offsetX * lengthX + offsetZ * lengthZ;
		float alongWidth = offsetX * widthX + offsetZ * widthZ;
		return MathF.Abs(alongLength) <= halfLength && MathF.Abs(alongWidth) <= halfWidth;
	}

	private static bool RouteObstacleCrossesSegment(in RouteObstacle obstacle, float halfLength, float halfWidth, float fromX, float fromZ, float toX, float toZ)
	{
		RouteObstacleAxes(obstacle.YawDegrees, out float lengthX, out float lengthZ, out float widthX, out float widthZ);
		float fromLength = (fromX - obstacle.CentreX) * lengthX + (fromZ - obstacle.CentreZ) * lengthZ;
		float fromWidth = (fromX - obstacle.CentreX) * widthX + (fromZ - obstacle.CentreZ) * widthZ;
		float toLength = (toX - obstacle.CentreX) * lengthX + (toZ - obstacle.CentreZ) * lengthZ;
		float toWidth = (toX - obstacle.CentreX) * widthX + (toZ - obstacle.CentreZ) * widthZ;

		float enter = 0f;
		float exit = 1f;
		if (!ClipRouteAxis(fromLength, toLength - fromLength, halfLength - RouteObstacleEdgeEpsilon, ref enter, ref exit)) return false;
		if (!ClipRouteAxis(fromWidth, toWidth - fromWidth, halfWidth - RouteObstacleEdgeEpsilon, ref enter, ref exit)) return false;
		return exit - enter > 0.001f;
	}

	private static bool ClipRouteAxis(float start, float travel, float half, ref float enter, ref float exit)
	{
		if (MathF.Abs(travel) < 0.0001f) return MathF.Abs(start) <= half;

		float first = (-half - start) / travel;
		float second = (half - start) / travel;
		if (first > second)
		{
			float swap = first;
			first = second;
			second = swap;
		}

		if (first > enter) enter = first;
		if (second < exit) exit = second;
		return enter <= exit;
	}

	private static void RouteObstacleAxes(float yawDegrees, out float lengthX, out float lengthZ, out float widthX, out float widthZ)
	{
		float radians = yawDegrees * (MathF.PI / 180f);
		lengthX = MathF.Sin(radians);
		lengthZ = MathF.Cos(radians);
		widthX = MathF.Cos(radians);
		widthZ = -MathF.Sin(radians);
	}

	/// <summary>
	///     Closes every navigation polygon that overlaps a stood rectangle to that rectangle's flags, and reopens the ones
	///     that no longer do. This is the full pass a new mesh has to go through, and it also records which polygons each
	///     rectangle closed so a later removal can revisit only those. A polygon is the smallest unit the mesh can close,
	///     so the area that stops a body is the rectangle plus the parts of the polygons that cross its edges, whose reach
	///     follows how large the baked polygons are rather than any fixed margin. Where two rectangles overlap, a polygon
	///     stays closed while either of them still overlaps it.
	/// </summary>
	public void ApplyOrientedBlockers(ref TerrainState state)
	{
		DtNavMesh? navMesh = state.NavMesh;
		_blockerNavMesh = navMesh;
		_blockerOwnerCodes = state.PathingCodes;
		_blockerPolygons.Clear();
		if (navMesh == null) return;

		int width = state.Width;
		int depth = state.Depth;
		float quadSize = state.QuadSize;

		for (int index = 0; index < _orientedBlockers.Count; index++)
		{
			_blockerPolygons[_orientedBlockers[index].Handle] = new List<long>();
		}

		_polygonSlots.Clear();
		_polygonSlots.Capacity = Math.Max(_polygonSlots.Capacity, 4096);

		IterateNavMeshPolys(ref state, navMesh, (ref TerrainState s, DtMeshTile tile, DtPoly poly, long polyRefBase, int p) =>
		{
			Span<System.Numerics.Vector2> polygonVertices = stackalloc System.Numerics.Vector2[poly.vertCount];
			int vertexCount = CollectPolygonVertices(tile, poly, polygonVertices);
			int flags = ClassifyPolygonPathingFlags(s.PathingCodes, width, depth, quadSize, polygonVertices[..vertexCount]);

			int blockedFlags = 0;
			long polyRef = polyRefBase | (long)p;
			for (int index = 0; index < _orientedBlockers.Count; index++)
			{
				OrientedBlocker blocker = _orientedBlockers[index];
				if (!IntersectsBlocker(polygonVertices[..vertexCount], blocker)) continue;
				blockedFlags |= blocker.Flags;
				_blockerPolygons[blocker.Handle].Add(polyRef);
			}

			PolygonBounds(polygonVertices[..vertexCount], out float minX, out float maxX, out float minZ, out float maxZ);
			_polygonSlots.Add(new PolygonSlot(polyRef, tile, p, minX, maxX, minZ, maxZ));
			SetPolygonBlocking(navMesh, polyRef, flags, blockedFlags);
		});
	}

	private bool BlockerMeshAppliedTo(in TerrainState state) =>
		state.NavMesh != null
		&& ReferenceEquals(_blockerNavMesh, state.NavMesh)
		&& _blockerPolygons.Count == _orientedBlockers.Count;

	private void AddBlockerPolygons(ref TerrainState state, OrientedBlocker blocker)
	{
		DtNavMesh navMesh = state.NavMesh!;
		int[,]? pathingCodes = state.PathingCodes;
		int width = state.Width;
		int depth = state.Depth;
		float quadSize = state.QuadSize;
		var polygons = new List<long>();
		var polygonVertexBuffer = new System.Numerics.Vector2[6];

		BlockerBounds(blocker, out float blockMinX, out float blockMaxX, out float blockMinZ, out float blockMaxZ);

		for (int index = 0; index < _polygonSlots.Count; index++)
		{
			PolygonSlot slot = _polygonSlots[index];
			if (slot.MaxX < blockMinX || slot.MinX > blockMaxX) continue;
			if (slot.MaxZ < blockMinZ || slot.MinZ > blockMaxZ) continue;

			DtPoly poly = slot.Tile.data.polys[slot.Index];
			Span<System.Numerics.Vector2> polygonVertices = polygonVertexBuffer;
			int vertexCount = CollectPolygonVertices(slot.Tile, poly, polygonVertices);
			if (!IntersectsBlocker(polygonVertices[..vertexCount], blocker)) continue;

			int blockedFlags = blocker.Flags;
			for (int other = 0; other < _orientedBlockers.Count; other++)
			{
				OrientedBlocker standing = _orientedBlockers[other];
				if (standing.Handle == blocker.Handle) continue;
				if (!BlockerCoversPolygon(standing.Handle, slot.PolyRef)) continue;
				blockedFlags |= standing.Flags;
			}

			int flags = ClassifyPolygonPathingFlags(pathingCodes, width, depth, quadSize, polygonVertices[..vertexCount]);
			SetPolygonBlocking(navMesh, slot.PolyRef, flags, blockedFlags);
			polygons.Add(slot.PolyRef);
		}

		_blockerPolygons[blocker.Handle] = polygons;
	}

	private void RestoreBlockerPolygons(ref TerrainState state, List<long> polygons)
	{
		DtNavMesh? navMesh = state.NavMesh;
		if (navMesh == null || polygons.Count == 0) return;

		int[,]? pathingCodes = state.PathingCodes;
		int width = state.Width;
		int depth = state.Depth;
		float quadSize = state.QuadSize;
		var affected = new HashSet<long>(polygons);
		var polygonVertexBuffer = new System.Numerics.Vector2[6];

		for (int index = 0; index < _polygonSlots.Count; index++)
		{
			PolygonSlot slot = _polygonSlots[index];
			if (!affected.Contains(slot.PolyRef)) continue;

			DtPoly poly = slot.Tile.data.polys[slot.Index];
			Span<System.Numerics.Vector2> polygonVertices = polygonVertexBuffer;
			int vertexCount = CollectPolygonVertices(slot.Tile, poly, polygonVertices);

			int blockedFlags = 0;
			for (int other = 0; other < _orientedBlockers.Count; other++)
			{
				OrientedBlocker standing = _orientedBlockers[other];
				if (!BlockerCoversPolygon(standing.Handle, slot.PolyRef)) continue;
				blockedFlags |= standing.Flags;
			}

			int flags = ClassifyPolygonPathingFlags(pathingCodes, width, depth, quadSize, polygonVertices[..vertexCount]);
			SetPolygonBlocking(navMesh, slot.PolyRef, flags, blockedFlags);
		}
	}

	private bool BlockerCoversPolygon(int handle, long polyRef) =>
		_blockerPolygons.TryGetValue(handle, out List<long>? polygons) && polygons is not null && polygons.Contains(polyRef);

	private static void SetPolygonBlocking(DtNavMesh navMesh, long polyRef, int flags, int blockedFlags)
	{
		int finalFlags = blockedFlags == 0 ? flags : flags & ~blockedFlags;
		navMesh.SetPolyFlags(polyRef, finalFlags);
		bool isWalkable = (finalFlags & (int)TerrainPathingFlags.Ground) != 0;
		navMesh.SetPolyArea(polyRef, isWalkable ? (char)1 : (char)0);
	}

	/// <summary>
	///     Reports whether the navigation mesh holds a polygon at a world point that carries all of the given pathing
	///     flags, reading the flags the mesh itself carries rather than the pathing grid. Since a stood rectangle closes
	///     the whole of every polygon it overlaps, a point that the grid still reports open reads as blocked here once a
	///     rectangle has taken the polygon it stands on, which is what lets a map show the ground a rectangle closed
	///     instead of assuming that ground is the rectangle alone.
	/// </summary>
	/// <param name="state">The terrain whose navigation mesh is sampled.</param>
	/// <param name="worldX">The world X coordinate of the point.</param>
	/// <param name="worldZ">The world Z coordinate of the point.</param>
	/// <param name="flags">The movement flags the polygon has to carry, as pathing flag bits.</param>
	/// <returns>True when a polygon within a quarter of a world unit of the point carries every given flag.</returns>
	public bool IsPointNavigable(in TerrainState state, float worldX, float worldZ, int flags)
	{
		if (flags == 0) return false;
		if (!TryGetPointPolyFlags(in state, worldX, worldZ, out int polyFlags)) return false;

		return (polyFlags & flags) == flags;
	}

	/// <summary>
	///     Reports whether a navigation polygon near the point carries any of the given movement flags, which is how a
	///     destination is cleared against a unit's whole traversable mask rather than against every bit of it.
	/// </summary>
	/// <param name="state">The terrain whose navigation mesh is sampled.</param>
	/// <param name="worldX">The world X coordinate of the point.</param>
	/// <param name="worldZ">The world Z coordinate of the point.</param>
	/// <param name="flags">The movement flags to match, as pathing flag bits.</param>
	/// <returns>True when a polygon within a quarter of a world unit of the point carries at least one given flag.</returns>
	public bool IsPointNavigableForAny(in TerrainState state, float worldX, float worldZ, int flags)
	{
		if (flags == 0) return false;
		if (!TryGetPointPolyFlags(in state, worldX, worldZ, out int polyFlags)) return false;

		return (polyFlags & flags) != 0;
	}

	private bool TryGetPointPolyFlags(in TerrainState state, float worldX, float worldZ, out int polyFlags)
	{
		polyFlags = 0;
		DtNavMesh? navMesh = state.NavMesh;
		DtNavMeshQuery? query = state.NavMeshQuery;
		if (navMesh == null || query == null) return false;

		_navigablePointFilter.SetIncludeFlags(ushort.MaxValue);
		_navigablePointFilter.SetExcludeFlags(0);

		var point = new DotRecast.Core.Numerics.RcVec3f(worldX, 0f, worldZ);
		var extents = new DotRecast.Core.Numerics.RcVec3f(NavigablePointExtents, 1000f, NavigablePointExtents);
		query.FindNearestPoly(point, extents, _navigablePointFilter, out long polyRef, out _, out _);
		if (polyRef == 0) return false;

		navMesh.GetPolyFlags(polyRef, out polyFlags);
		return true;
	}

	private void AdoptBlockerOwner(ref TerrainState state)
	{
		if (ReferenceEquals(_blockerOwnerCodes, state.PathingCodes)) return;

		_blockerOwnerCodes = state.PathingCodes;
		_orientedBlockers.Clear();
		_blockerPolygons.Clear();
		_blockerNavMesh = null;
		_nextBlockerHandle = 1;
	}

	private static void PolygonBounds(ReadOnlySpan<System.Numerics.Vector2> polygonVertices, out float minX, out float maxX, out float minZ, out float maxZ)
	{
		minX = float.MaxValue;
		maxX = float.MinValue;
		minZ = float.MaxValue;
		maxZ = float.MinValue;
		for (int index = 0; index < polygonVertices.Length; index++)
		{
			System.Numerics.Vector2 vertex = polygonVertices[index];
			if (vertex.X < minX) minX = vertex.X;
			if (vertex.X > maxX) maxX = vertex.X;
			if (vertex.Y < minZ) minZ = vertex.Y;
			if (vertex.Y > maxZ) maxZ = vertex.Y;
		}
	}

	private static void BlockerBounds(OrientedBlocker blocker, out float minX, out float maxX, out float minZ, out float maxZ)
	{
		float radians = blocker.YawDegrees * (MathF.PI / 180f);
		float extentX = MathF.Abs(MathF.Sin(radians)) * blocker.HalfLength + MathF.Abs(MathF.Cos(radians)) * blocker.HalfWidth;
		float extentZ = MathF.Abs(MathF.Cos(radians)) * blocker.HalfLength + MathF.Abs(MathF.Sin(radians)) * blocker.HalfWidth;

		minX = blocker.CentreX - extentX;
		maxX = blocker.CentreX + extentX;
		minZ = blocker.CentreZ - extentZ;
		maxZ = blocker.CentreZ + extentZ;
	}

	private static bool IntersectsBlocker(ReadOnlySpan<System.Numerics.Vector2> polygonVertices, OrientedBlocker blocker)
	{
		if (polygonVertices.Length < 3) return false;

		float radians = blocker.YawDegrees * (MathF.PI / 180f);
		float lengthX = MathF.Sin(radians);
		float lengthZ = MathF.Cos(radians);
		float widthX = MathF.Cos(radians);
		float widthZ = -MathF.Sin(radians);

		Span<System.Numerics.Vector2> rectangle = stackalloc System.Numerics.Vector2[4];
		rectangle[0] = new(blocker.CentreX + lengthX * blocker.HalfLength + widthX * blocker.HalfWidth, blocker.CentreZ + lengthZ * blocker.HalfLength + widthZ * blocker.HalfWidth);
		rectangle[1] = new(blocker.CentreX + lengthX * blocker.HalfLength - widthX * blocker.HalfWidth, blocker.CentreZ + lengthZ * blocker.HalfLength - widthZ * blocker.HalfWidth);
		rectangle[2] = new(blocker.CentreX - lengthX * blocker.HalfLength - widthX * blocker.HalfWidth, blocker.CentreZ - lengthZ * blocker.HalfLength - widthZ * blocker.HalfWidth);
		rectangle[3] = new(blocker.CentreX - lengthX * blocker.HalfLength + widthX * blocker.HalfWidth, blocker.CentreZ - lengthZ * blocker.HalfLength + widthZ * blocker.HalfWidth);

		return !HasSeparatingAxis(polygonVertices, rectangle) && !HasSeparatingAxis(rectangle, polygonVertices);
	}

	private static bool HasSeparatingAxis(ReadOnlySpan<System.Numerics.Vector2> edges, ReadOnlySpan<System.Numerics.Vector2> other)
	{
		for (int index = 0; index < edges.Length; index++)
		{
			System.Numerics.Vector2 start = edges[index];
			System.Numerics.Vector2 end = edges[(index + 1) % edges.Length];
			System.Numerics.Vector2 edge = end - start;
			System.Numerics.Vector2 axis = new(-edge.Y, edge.X);
			if (axis.LengthSquared() < 0.000001f) continue;

			Project(edges, axis, out float minEdges, out float maxEdges);
			Project(other, axis, out float minOther, out float maxOther);
			if (maxEdges < minOther || maxOther < minEdges) return true;
		}

		return false;
	}

	private static void Project(ReadOnlySpan<System.Numerics.Vector2> points, System.Numerics.Vector2 axis, out float min, out float max)
	{
		float first = System.Numerics.Vector2.Dot(points[0], axis);
		min = first;
		max = first;
		for (int index = 1; index < points.Length; index++)
		{
			float value = System.Numerics.Vector2.Dot(points[index], axis);
			if (value < min) min = value;
			if (value > max) max = value;
		}
	}
}
