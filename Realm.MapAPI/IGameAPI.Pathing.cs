// Extracted from IGameAPI.cs (task 6 decomposition).
using System.Numerics;


namespace Realm.MapAPI;


/// <summary>
/// Defines the safe, public API exposed to map scripts to interact with the game engine.
/// </summary>
public partial interface IGameAPI
{
	/// <summary>
	/// Dynamically alters the movement-type pathing flags for a designated rectangular region on the terrain navmesh.
	/// </summary>
	/// <param name="minX">The minimum X coordinate in world space.</param>
	/// <param name="minZ">The minimum Z coordinate in world space.</param>
	/// <param name="maxX">The maximum X coordinate in world space.</param>
	/// <param name="maxZ">The maximum Z coordinate in world space.</param>
	/// <param name="pathingFlags">The movement-type pathing flags to allow or block (e.g. Ground, Flying, ShallowWater).</param>
	/// <param name="blocked">True to block/remove the specified pathing flags; false to allow/restore them.</param>
	void SetRegionPathing(float minX, float minZ, float maxX, float maxZ, PathingFlags pathingFlags, bool blocked);

	/// <summary>
	/// Dynamically alters the movement-type pathing flags for a region that is turned away from the grid, such as a wall
	/// raised across the ground at an angle. The region is a rectangle of the given half extents, centred on the given
	/// point and rotated about the vertical axis, and it is resolved at the resolution of the terrain grid: a cell changes
	/// when its centre falls inside the turned rectangle. A map that wants a region aligned to the axes keeps using
	/// <see cref="SetRegionPathing(float, float, float, float, PathingFlags, bool)"/>, which covers the whole of every cell
	/// the rectangle touches.
	/// </summary>
	/// <param name="centreX">The X coordinate of the region's centre, in world space.</param>
	/// <param name="centreZ">The Z coordinate of the region's centre, in world space.</param>
	/// <param name="halfLength">Half of the region's length, measured along the direction it is turned to.</param>
	/// <param name="halfWidth">Half of the region's width, measured across that direction.</param>
	/// <param name="yawDegrees">How far the region is turned about the vertical axis, in degrees, measured the way a unit's facing is.</param>
	/// <param name="pathingFlags">The movement-type pathing flags to allow or block (e.g. Ground, Flying, ShallowWater).</param>
	/// <param name="blocked">True to block/remove the specified pathing flags; false to allow/restore them.</param>
	void SetOrientedRegionPathing(float centreX, float centreZ, float halfLength, float halfWidth, float yawDegrees, PathingFlags pathingFlags, bool blocked);

	/// <summary>
	/// Stands a rectangle on the ground at an angle, which keeps bodies off the ground it covers, and returns the handle
	/// that takes it away again. It is held against the navigation mesh polygon by polygon: every polygon that overlaps
	/// the rectangle at all is closed to the given flags, so a path is never drawn through the rectangle and a body is
	/// never routed across it. A polygon is the smallest unit the mesh can close, so the ground that stops a body is the
	/// rectangle plus the parts of the polygons that cross its edge, and how far that reaches depends on how large the
	/// polygons the mesh was baked with are, which follows the terrain and its resolution rather than a fixed margin. The
	/// block is conservative: it is never smaller than the rectangle and is wider wherever a large polygon crosses it.
	/// Two rectangles that overlap keep every polygon they share closed until the last of them is removed.
	/// </summary>
	/// <param name="centreX">The X coordinate of the rectangle's centre, in world space.</param>
	/// <param name="centreZ">The Z coordinate of the rectangle's centre, in world space.</param>
	/// <param name="halfLength">Half of the rectangle's length, measured along the direction it is turned to.</param>
	/// <param name="halfWidth">Half of the rectangle's width, measured across that direction.</param>
	/// <param name="yawDegrees">How far the rectangle is turned about the vertical axis, in degrees, measured the way a unit's facing is.</param>
	/// <param name="pathingFlags">The movement-type pathing flags the rectangle blocks (e.g. Ground, Flying, ShallowWater).</param>
	/// <returns>A handle for <see cref="RemoveOrientedObstacle(int)"/>, or 0 when there is no navigation mesh to carve or the extents are not positive.</returns>
	/// <remarks>
	/// Standing the rectangle invalidates the paths of units close to it. The test is a horizontal radius of
	/// <c>max(halfLength, halfWidth) + 2 * quadSize</c> measured from the rectangle's centre at
	/// (<paramref name="centreX"/>, <paramref name="centreZ"/>), where <c>quadSize</c> is the size of a terrain grid cell;
	/// a unit is replanned when its position, or a waypoint of the corridor it has not reached yet, falls inside that
	/// radius. A replanned unit keeps the order it holds and rebuilds its corridor from where it stands toward that
	/// order's target, so the map does not have to reissue the order. A unit whose position and remaining waypoints all
	/// lie outside the radius is left alone and keeps the corridor it already had, so it can keep walking a detour around
	/// a rectangle that is removed later until it receives another order.
	/// </remarks>
	int AddOrientedObstacle(float centreX, float centreZ, float halfLength, float halfWidth, float yawDegrees, PathingFlags pathingFlags);

	/// <summary>
	/// Takes a rectangle stood by <see cref="AddOrientedObstacle(float, float, float, float, float, PathingFlags)"/> away again,
	/// reopening the polygons no other standing rectangle still overlaps. A handle that was already removed, or that this
	/// match never stood, is ignored.
	/// </summary>
	/// <remarks>
	/// Removal invalidates paths with the same rule as standing the rectangle: <c>max(halfLength, halfWidth) + 2 * quadSize</c>
	/// from the rectangle's centre, reached by the unit's position or by a waypoint it has not reached yet, replans a unit
	/// from where it stands toward the order it already holds. A unit outside that radius keeps its corridor, so it can
	/// keep walking the detour it took around the ground that was just reopened until it receives another order.
	/// </remarks>
	/// <param name="obstacleId">The handle returned when the rectangle was stood.</param>
	void RemoveOrientedObstacle(int obstacleId);

	/// <summary>
	/// Stands a rectangle on the ground that the route planner sends units around, without touching the navigation mesh,
	/// and returns the handle that takes it away again. A unit ordered while the rectangle stands keeps a fixed clearance
	/// from its edge, and the route it walks is planned around the rectangle and every other one standing near it. The
	/// ground a body stays off is the rectangle plus that clearance, not the navigation polygons the rectangle overlaps,
	/// which is what makes this the right call for a wall raised during a match.
	/// </summary>
	/// <param name="centreX">The X coordinate of the rectangle's centre, in world space.</param>
	/// <param name="centreZ">The Z coordinate of the rectangle's centre, in world space.</param>
	/// <param name="halfLength">Half of the rectangle's length, measured along the direction it is turned to.</param>
	/// <param name="halfWidth">Half of the rectangle's width, measured across that direction.</param>
	/// <param name="yawDegrees">How far the rectangle is turned about the vertical axis, in degrees, measured the way a unit's facing is.</param>
	/// <param name="pathingFlags">The movement-type pathing flags the rectangle blocks (e.g. Ground, Flying, ShallowWater).</param>
	/// <returns>A handle for <see cref="RemoveRouteObstacle(int)"/>, or 0 when there is no navigation mesh to plan over or the extents are not positive.</returns>
	/// <remarks>
	/// A route is planned when an order is given, so a rectangle stood afterwards changes an accepted corridor only when a
	/// segment the unit has not walked yet would cross the ground the rectangle keeps a body off - the rectangle plus the
	/// clearance the route keeps from it, which is the same margin the planner uses: that unit replans from where it
	/// stands toward the order it already holds. A route that cannot reach its destination around the standing rectangles
	/// is reported as
	/// <see cref="MoveOrderResult.Unreachable"/> by <see cref="TryIssueMoveOrder(UnitId, System.Numerics.Vector3)"/>, and
	/// as <see cref="MoveOrderResult.StoppedShort"/> when the unit was already walking; a route is never cut through a
	/// rectangle to make one fit.
	/// </remarks>
	int AddRouteObstacle(float centreX, float centreZ, float halfLength, float halfWidth, float yawDegrees, PathingFlags pathingFlags);

	/// <summary>
	/// Takes a rectangle stood by <see cref="AddRouteObstacle(float, float, float, float, float, PathingFlags)"/> away again.
	/// A unit already walking a detour around it keeps that corridor until it is ordered again, because reopening ground
	/// is not a reason to interrupt a route that is still valid.
	/// </summary>
	/// <param name="obstacleId">The handle returned when the rectangle was stood.</param>
	/// <returns>True when the handle belonged to a rectangle this match stood; otherwise, false.</returns>
	bool RemoveRouteObstacle(int obstacleId);

	/// <summary>
	/// Dynamically alters the movement-type pathing flags for a named coordinate region.
	/// </summary>
	/// <param name="coordinateName">The name of the coordinate region defined in the map editor.</param>
	/// <param name="pathingFlags">The movement-type pathing flags to allow or block (e.g. Ground, Flying, ShallowWater).</param>
	/// <param name="blocked">True to block/remove the specified pathing flags; false to allow/restore them.</param>
	void SetRegionPathing(string coordinateName, PathingFlags pathingFlags, bool blocked)
	{
		if (TryGetCoordinate(coordinateName, out var coord))
		{
			SetRegionPathing(coord, pathingFlags, blocked);
		}
	}

	/// <summary>
	/// Dynamically alters the movement-type pathing flags for a coordinate bounding region.
	/// </summary>
	/// <param name="coordinate">The coordinate bounding region.</param>
	/// <param name="pathingFlags">The movement-type pathing flags to allow or block (e.g. Ground, Flying, ShallowWater).</param>
	/// <param name="blocked">True to block/remove the specified pathing flags; false to allow/restore them.</param>
	void SetRegionPathing(Coordinate coordinate, PathingFlags pathingFlags, bool blocked)
	{
		SetRegionPathing(
			MathF.Min(coordinate.Min.X, coordinate.Max.X),
			MathF.Min(coordinate.Min.Z, coordinate.Max.Z),
			MathF.Max(coordinate.Min.X, coordinate.Max.X),
			MathF.Max(coordinate.Min.Z, coordinate.Max.Z),
			pathingFlags,
			blocked);
	}

	/// <summary>
	/// Updates the traversability status of a rectangular world boundary region (alias for <see cref="SetRegionPathing(float, float, float, float, PathingFlags, bool)"/>).
	/// </summary>
	/// <param name="minX">The minimum X coordinate in world space.</param>
	/// <param name="minZ">The minimum Z coordinate in world space.</param>
	/// <param name="maxX">The maximum X coordinate in world space.</param>
	/// <param name="maxZ">The maximum Z coordinate in world space.</param>
	/// <param name="pathingFlags">The movement-type pathing flags to allow or block.</param>
	/// <param name="blocked">True to block the boundary; false to open/restore traversability.</param>
	void UpdateWorldBoundaryStatus(float minX, float minZ, float maxX, float maxZ, PathingFlags pathingFlags, bool blocked)
	{
		SetRegionPathing(minX, minZ, maxX, maxZ, pathingFlags, blocked);
	}

	/// <summary>
	/// Updates the traversability status of a named world boundary region (alias for <see cref="SetRegionPathing(string, PathingFlags, bool)"/>).
	/// </summary>
	/// <param name="coordinateName">The name of the coordinate region defined in the map editor.</param>
	/// <param name="pathingFlags">The movement-type pathing flags to allow or block.</param>
	/// <param name="blocked">True to block the boundary; false to open/restore traversability.</param>
	void UpdateWorldBoundaryStatus(string coordinateName, PathingFlags pathingFlags, bool blocked)
	{
		SetRegionPathing(coordinateName, pathingFlags, blocked);
	}

	/// <summary>
	/// Retrieves the combined active pathing flags across the specified rectangular region.
	/// </summary>
	/// <param name="minX">The minimum X coordinate in world space.</param>
	/// <param name="minZ">The minimum Z coordinate in world space.</param>
	/// <param name="maxX">The maximum X coordinate in world space.</param>
	/// <param name="maxZ">The maximum Z coordinate in world space.</param>
	/// <returns>A bitmask of <see cref="PathingFlags"/> representing traversability across the region.</returns>
	PathingFlags GetRegionPathing(float minX, float minZ, float maxX, float maxZ);

	/// <summary>
	/// Retrieves the combined active pathing flags across a named coordinate region.
	/// </summary>
	/// <param name="coordinateName">The name of the coordinate region defined in the map editor.</param>
	/// <returns>A bitmask of <see cref="PathingFlags"/> representing traversability across the region.</returns>
	PathingFlags GetRegionPathing(string coordinateName)
	{
		if (TryGetCoordinate(coordinateName, out var coord))
		{
			return GetRegionPathing(coord);
		}
		return PathingFlags.None;
	}

	/// <summary>
	/// Retrieves the combined active pathing flags across a coordinate bounding region.
	/// </summary>
	/// <param name="coordinate">The coordinate bounding region.</param>
	/// <returns>A bitmask of <see cref="PathingFlags"/> representing traversability across the region.</returns>
	PathingFlags GetRegionPathing(Coordinate coordinate)
	{
		return GetRegionPathing(
			MathF.Min(coordinate.Min.X, coordinate.Max.X),
			MathF.Min(coordinate.Min.Z, coordinate.Max.Z),
			MathF.Max(coordinate.Min.X, coordinate.Max.X),
			MathF.Max(coordinate.Min.Z, coordinate.Max.Z));
	}

	/// <summary>
	/// Checks whether the specified pathing flags are currently blocked in the designated rectangular region.
	/// </summary>
	/// <param name="minX">The minimum X coordinate in world space.</param>
	/// <param name="minZ">The minimum Z coordinate in world space.</param>
	/// <param name="maxX">The maximum X coordinate in world space.</param>
	/// <param name="maxZ">The maximum Z coordinate in world space.</param>
	/// <param name="pathingFlags">The movement-type pathing flags to test (defaults to Ground).</param>
	/// <returns>True if the specified flags are blocked; false if passable.</returns>
	bool IsRegionPathingBlocked(float minX, float minZ, float maxX, float maxZ, PathingFlags pathingFlags = PathingFlags.Ground)
	{
		return (GetRegionPathing(minX, minZ, maxX, maxZ) & pathingFlags) == 0;
	}

	/// <summary>
	/// Checks whether the specified pathing flags are currently blocked in a named coordinate region.
	/// </summary>
	/// <param name="coordinateName">The name of the coordinate region defined in the map editor.</param>
	/// <param name="pathingFlags">The movement-type pathing flags to test (defaults to Ground).</param>
	/// <returns>True if the specified flags are blocked; false if passable.</returns>
	bool IsRegionPathingBlocked(string coordinateName, PathingFlags pathingFlags = PathingFlags.Ground)
	{
		return (GetRegionPathing(coordinateName) & pathingFlags) == 0;
	}

	/// <summary>
	/// Checks whether the specified pathing flags are currently blocked in a coordinate bounding region.
	/// </summary>
	/// <param name="coordinate">The coordinate bounding region.</param>
	/// <param name="pathingFlags">The movement-type pathing flags to test (defaults to Ground).</param>
	/// <returns>True if the specified flags are blocked; false if passable.</returns>
	bool IsRegionPathingBlocked(Coordinate coordinate, PathingFlags pathingFlags = PathingFlags.Ground)
	{
		return (GetRegionPathing(coordinate) & pathingFlags) == 0;
	}

	/// <summary>
	/// Samples the terrain surface elevation (Y coordinate) at the specified 2D world coordinates (X, Z).
	/// </summary>
	/// <param name="worldX">The world X coordinate.</param>
	/// <param name="worldZ">The world Z coordinate.</param>
	/// <returns>The terrain surface height at that position, or 0 if terrain data is unavailable.</returns>
	float GetTerrainHeight(float worldX, float worldZ);

	/// <summary>
	/// Checks whether a single world point (X, Z) is passable for at least one of the specified movement flags.
	/// </summary>
	/// <param name="worldX">The world X coordinate.</param>
	/// <param name="worldZ">The world Z coordinate.</param>
	/// <param name="pathingFlags">The movement-type pathing flags to test (defaults to Ground).</param>
	/// <returns>True if the point is passable for the specified flags; otherwise, false.</returns>
	bool IsPointPassable(float worldX, float worldZ, PathingFlags pathingFlags = PathingFlags.Ground)
	{
		return (GetRegionPathing(worldX, worldZ, worldX, worldZ) & pathingFlags) != 0;
	}

	/// <summary>
	/// Checks whether the navigation mesh the pathfinder walks holds walkable ground at a single world point (X, Z) for
	/// the specified movement flags, including ground a standing rectangle from
	/// <see cref="AddOrientedObstacle(float, float, float, float, float, PathingFlags)"/> has closed.
	/// </summary>
	/// <remarks>
	/// This samples the bake, not the pathing grid <see cref="IsPointPassable(float, float, PathingFlags)"/> reads: the
	/// point is walkable when the navigation polygon under it carries the requested flags, and a stood rectangle closes
	/// the whole of every polygon it overlaps. A map that has to show the ground a rectangle took can sample this over
	/// the area around it and draw what it finds, which is the rectangle plus the parts of the polygons that cross its
	/// edges rather than the rectangle alone. The sample is taken within a quarter of a world unit of the point, so the
	/// edge it reports sits within that distance of the polygon edge it is reading.
	/// </remarks>
	/// <param name="worldX">The world X coordinate of the point.</param>
	/// <param name="worldZ">The world Z coordinate of the point.</param>
	/// <param name="pathingFlags">The movement-type pathing flags to test, for example <see cref="PathingFlags.Ground"/>.</param>
	/// <returns>True when the ground under the point is walkable for every specified flag; otherwise, false.</returns>
	bool IsPointNavigable(float worldX, float worldZ, PathingFlags pathingFlags);
}
