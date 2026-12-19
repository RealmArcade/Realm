using System;
using System.Numerics;
using DotRecast.Core.Numerics;
using DotRecast.Detour;
using Realm.Ecs.Components.Terrain;
using Realm.Ecs.Services;
using WaypointBuffer = Realm.Ecs.Components.Movement.WaypointBuffer;

namespace Realm.Ecs.Services
{
	/// <summary>
	///     Computes the straight waypoints a unit walks along between two points on the navigation mesh. Each search snaps its
	///     start and its goal onto the mesh, falling back to a wider search when a point sits off it, so a unit at the edge of
	///     the walkable ground still receives a route.
	/// </summary>
	public partial class NavMeshPathfinder
	{
		private readonly long[] _pathCorridorBuffer = new long[512];
		private readonly DtStraightPath[] _straightPathBuffer = new DtStraightPath[512];
		/// <summary>How far from a point the search looks for a polygon, scaled to one unit's footprint and step height.</summary>
		public static readonly RcVec3f PathfindingExtents = new RcVec3f(2f, 4f, 2f);
		private static readonly RcVec3f WideStartExtents = new RcVec3f(10f, 10f, 10f);
		private static readonly RcVec3f TargetPathfindingExtents = new RcVec3f(2f, 4f, 2f);
		private static readonly RcVec3f WideTargetExtents = new RcVec3f(50f, 50f, 50f);

		private static readonly RcVec3f GroundTargetExtents = new RcVec3f(50f, 2.5f, 50f);

		private readonly DtQueryDefaultFilter _filter = new DtQueryDefaultFilter();
		private readonly DtQueryDefaultFilter _standingStartFilter = new DtQueryDefaultFilter();

		/// <summary>The query filter the pathfinder owns, so a caller can inspect the flags the last search ran with.</summary>
		public DtQueryDefaultFilter Filter => _filter;

		/// <summary>Computes a path and discards how the start point was recovered onto the mesh.</summary>
		/// <param name="query">The navigation query to run the search against.</param>
		/// <param name="start">Where the unit stands.</param>
		/// <param name="end">Where the unit is going.</param>
		/// <param name="includeFlags">The pathing layers the unit may cross.</param>
		/// <param name="pf">The follow state that receives the waypoints.</param>
		public void ComputePath(DtNavMeshQuery query, Vector3 start, Vector3 end, ushort includeFlags, ref PathFollow pf)
		{
			ComputePath(query, start, end, includeFlags, ref pf, out _);
		}

		/// <summary>
		///     Computes a path and reports how the start point was recovered onto the mesh, which a caller needs when a unit
		///     stands just off the walkable ground. The follow state holds no corridor when either end cannot be snapped.
		/// </summary>
		/// <param name="query">The navigation query to run the search against.</param>
		/// <param name="start">Where the unit stands.</param>
		/// <param name="end">Where the unit is going.</param>
		/// <param name="includeFlags">The pathing layers the unit may cross.</param>
		/// <param name="pf">The follow state that receives the waypoints.</param>
		/// <param name="startRecovery">Receives how the start point was snapped onto the mesh.</param>
		public void ComputePath(DtNavMeshQuery query, Vector3 start, Vector3 end, ushort includeFlags, ref PathFollow pf, out NavMeshStartRecovery startRecovery)
		{
			ComputePath(query, start, end, includeFlags, ref pf, out startRecovery, ReadOnlySpan<RouteObstacle>.Empty);
		}

		public void ComputePath(DtNavMeshQuery query, Vector3 start, Vector3 end, ushort includeFlags, ref PathFollow pf, out NavMeshStartRecovery startRecovery, ReadOnlySpan<RouteObstacle> obstacles)
		{
			pf.Target = end;

			pf.WaypointCount = 0;
			pf.CurrentWaypointIndex = 0;
			pf.HasValidCorridor = false;

			_filter.SetIncludeFlags(includeFlags);
			_filter.SetExcludeFlags(0);

			var startPos = new RcVec3f(start.X, start.Y, start.Z);
			var endPos = new RcVec3f(end.X, end.Y, end.Z);
			bool isGround = ((TerrainPathingFlags)includeFlags & TerrainPathingFlags.Flying) == 0;

			if (!TryFindStartPoly(query, startPos, out long startRef, out var startPt, out startRecovery))
			{
				return;
			}

			if (!TryFindEndPoly(query, startPos, endPos, isGround, out long endRef, out var endPt))
			{
				return;
			}

			int corridorCount = FindPathCorridor(query, startRef, endRef, startPt, endPt, startPos, endPos, isGround, out endPt);

			if (corridorCount <= 0)
			{
				return;
			}

			PopulateWaypoints(query, startPt, endPt, corridorCount, ref pf);

			if (!pf.HasValidCorridor || obstacles.IsEmpty) return;

			if (TryPlanRoute(query, includeFlags, obstacles, RouteObstacleClearance, ref pf)) return;

			pf.WaypointCount = 0;
			pf.CurrentWaypointIndex = 0;
			pf.HasValidCorridor = false;
		}

		private bool TryFindStartPoly(DtNavMeshQuery query, RcVec3f startPos, out long startRef, out RcVec3f startPt, out NavMeshStartRecovery startRecovery)
		{
			query.FindNearestPoly(startPos, PathfindingExtents, _filter, out startRef, out startPt, out _);
			if (startRef == 0 && TryFindStandingStartPoly(query, startPos, out startRef, out startPt))
			{
				startRecovery = default;
				return true;
			}

			if (startRef == 0)
			{
				query.FindNearestPoly(startPos, WideStartExtents, _filter, out startRef, out startPt, out _);
				startRecovery = BuildStartRecovery(startPos, startRef, startPt);
			}
			else
			{
				startRecovery = default;
			}

			return startRef != 0;
		}

		private bool TryFindStandingStartPoly(DtNavMeshQuery query, RcVec3f startPos, out long startRef, out RcVec3f startPt)
		{
			_standingStartFilter.SetIncludeFlags(ushort.MaxValue);
			_standingStartFilter.SetExcludeFlags(0);
			query.FindNearestPoly(startPos, PathfindingExtents, _standingStartFilter, out startRef, out startPt, out _);
			return startRef != 0;
		}

		private static NavMeshStartRecovery BuildStartRecovery(RcVec3f requested, long startRef, RcVec3f snapped)
		{
			if (startRef == 0)
			{
				return new NavMeshStartRecovery(true, false, requested, snapped, 0, 0f, 0f);
			}

			float deltaX = snapped.X - requested.X;
			float deltaZ = snapped.Z - requested.Z;
			float lateralDistance = MathF.Sqrt(deltaX * deltaX + deltaZ * deltaZ);
			return new NavMeshStartRecovery(true, true, requested, snapped, startRef, lateralDistance, snapped.Y - requested.Y);
		}

		private bool TryFindEndPoly(DtNavMeshQuery query, RcVec3f startPos, RcVec3f endPos, bool isGround, out long endRef, out RcVec3f endPt)
		{
			query.FindNearestPoly(endPos, TargetPathfindingExtents, _filter, out endRef, out endPt, out _);

			if (endRef == 0 && isGround)
			{
				var groundEnd = new RcVec3f(endPos.X, startPos.Y, endPos.Z);
				query.FindNearestPoly(groundEnd, GroundTargetExtents, _filter, out endRef, out endPt, out _);
			}

			if (endRef == 0)
			{
				query.FindNearestPoly(endPos, WideTargetExtents, _filter, out endRef, out endPt, out _);
			}

			return endRef != 0;
		}

		private int FindPathCorridor(DtNavMeshQuery query, long startRef, long endRef, RcVec3f startPt, RcVec3f endPt, RcVec3f startPos, RcVec3f endPos, bool isGround, out RcVec3f finalEndPt)
		{
			finalEndPt = endPt;
			query.FindPath(startRef, endRef, startPt, endPt, _filter, _pathCorridorBuffer, out int corridorCount, _pathCorridorBuffer.Length);

			if (corridorCount == 0 && isGround)
			{
				var groundEnd = new RcVec3f(endPos.X, startPos.Y, endPos.Z);
				query.FindNearestPoly(groundEnd, GroundTargetExtents, _filter, out long groundEndRef, out var groundEndPt, out _);
				if (groundEndRef != 0)
				{
					query.FindPath(startRef, groundEndRef, startPt, groundEndPt, _filter, _pathCorridorBuffer, out corridorCount, _pathCorridorBuffer.Length);
					finalEndPt = groundEndPt;
				}
			}

			return corridorCount;
		}

		private void PopulateWaypoints(DtNavMeshQuery query, RcVec3f startPt, RcVec3f endPt, int corridorCount, ref PathFollow pf)
		{
			query.FindStraightPath(startPt, endPt, _pathCorridorBuffer, corridorCount, _straightPathBuffer, out int straightPathCount, _straightPathBuffer.Length, 0);
			if (straightPathCount > WaypointBuffer.Length)
			{
				pf.WaypointCount = 0;
				pf.CurrentWaypointIndex = 0;
				pf.HasValidCorridor = false;
				return;
			}

			pf.WaypointCount = straightPathCount;
			pf.CurrentWaypointIndex = 0;
			for (int i = 0; i < pf.WaypointCount; i++)
			{
				pf.Waypoints[i] = new Vector3(_straightPathBuffer[i].pos.X, _straightPathBuffer[i].pos.Y, _straightPathBuffer[i].pos.Z);
			}

			pf.HasValidCorridor = pf.WaypointCount > 0;
		}
	}
}