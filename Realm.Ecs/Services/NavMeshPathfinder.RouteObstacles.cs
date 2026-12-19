using System;
using System.Numerics;
using DotRecast.Core.Numerics;
using DotRecast.Detour;
using WaypointBuffer = Realm.Ecs.Components.Movement.WaypointBuffer;

namespace Realm.Ecs.Services;

public partial class NavMeshPathfinder
{
	public const float RouteObstacleClearance = 1.5f;
	public const int MaximumRouteObstacles = 32;

	private const int RouteNodeBudget = 256;
	private const int MaxRouteDetours = 24;
	private const int RoutePointCapacity = WaypointBuffer.Length + MaxRouteDetours * 2 + 8;
	private const int RouteDepthCapacity = MaxRouteDetours + 1;
	private const float RouteGroundSampleStep = 0.5f;
	private const float RouteProbeExtents = 0.75f;
	private const float RouteProbeHeight = 1000f;
	private const float RouteSegmentEpsilon = 0.0001f;
	private const float RouteOverlapEpsilon = 0.001f;
	private const float RouteCrossingEpsilon = 0.02f;
	private const float RouteBoundsReach = 2f;

	private static readonly RcVec3f RouteProbeExtentsVector = new(RouteProbeExtents, RouteProbeHeight, RouteProbeExtents);

	private readonly RouteRect[] _routeRects = new RouteRect[MaximumRouteObstacles];
	private readonly RoutePoint[] _routePoints = new RoutePoint[RouteDepthCapacity * RoutePointCapacity];
	private readonly int[] _routeCounts = new int[RouteDepthCapacity];
	private readonly RouteGroundProbeQuery _routeGroundProbe = new();

	private readonly struct RouteRect
	{
		public readonly float CentreX;
		public readonly float CentreZ;
		public readonly float AxisLengthX;
		public readonly float AxisLengthZ;
		public readonly float AxisWidthX;
		public readonly float AxisWidthZ;
		public readonly float HalfLength;
		public readonly float HalfWidth;
		public readonly float MinX;
		public readonly float MaxX;
		public readonly float MinZ;
		public readonly float MaxZ;

		public RouteRect(float centreX, float centreZ, float halfLength, float halfWidth, float yawDegrees, float clearance)
		{
			float radians = yawDegrees * (MathF.PI / 180f);
			CentreX = centreX;
			CentreZ = centreZ;
			AxisLengthX = MathF.Sin(radians);
			AxisLengthZ = MathF.Cos(radians);
			AxisWidthX = MathF.Cos(radians);
			AxisWidthZ = -MathF.Sin(radians);
			HalfLength = halfLength + clearance;
			HalfWidth = halfWidth + clearance;

			float extentX = MathF.Abs(AxisLengthX) * HalfLength + MathF.Abs(AxisWidthX) * HalfWidth;
			float extentZ = MathF.Abs(AxisLengthZ) * HalfLength + MathF.Abs(AxisWidthZ) * HalfWidth;
			MinX = centreX - extentX;
			MaxX = centreX + extentX;
			MinZ = centreZ - extentZ;
			MaxZ = centreZ + extentZ;
		}
	}

	private struct RoutePoint
	{
		public float X;
		public float Z;

		public RoutePoint(float x, float z)
		{
			X = x;
			Z = z;
		}
	}

	public bool TryPlanRoute(DtNavMeshQuery query, ushort includeFlags, ReadOnlySpan<RouteObstacle> obstacles, float clearance, ref PathFollow pf)
	{
		if (pf.WaypointCount <= 0) return false;

		float minX = float.MaxValue;
		float maxX = float.MinValue;
		float minZ = float.MaxValue;
		float maxZ = float.MinValue;
		for (int index = 0; index < pf.WaypointCount; index++)
		{
			Vector3 waypoint = pf.Waypoints[index];
			if (waypoint.X < minX) minX = waypoint.X;
			if (waypoint.X > maxX) maxX = waypoint.X;
			if (waypoint.Z < minZ) minZ = waypoint.Z;
			if (waypoint.Z > maxZ) maxZ = waypoint.Z;
		}

		minX -= RouteBoundsReach;
		maxX += RouteBoundsReach;
		minZ -= RouteBoundsReach;
		maxZ += RouteBoundsReach;

		int rectCount = 0;
		for (int index = 0; index < obstacles.Length; index++)
		{
			RouteObstacle obstacle = obstacles[index];
			if ((obstacle.Flags & includeFlags) == 0) continue;

			var rect = new RouteRect(obstacle.CentreX, obstacle.CentreZ, obstacle.HalfLength, obstacle.HalfWidth, obstacle.YawDegrees, clearance);
			float reach = MathF.Max(rect.HalfLength, rect.HalfWidth) + RouteBoundsReach;
			if (rect.MaxX < minX - reach || rect.MinX > maxX + reach) continue;
			if (rect.MaxZ < minZ - reach || rect.MinZ > maxZ + reach) continue;
			if (rectCount == _routeRects.Length) return false;

			_routeRects[rectCount++] = rect;
		}

		if (rectCount == 0) return true;

		rectCount = DropContainedRects(_routeRects, rectCount);

		_routeCounts[0] = 0;
		for (int index = 0; index < pf.WaypointCount; index++)
		{
			Vector3 waypoint = pf.Waypoints[index];
			AppendRoutePoint(0, new RoutePoint(waypoint.X, waypoint.Z));
		}

		int budget = RouteNodeBudget;
		int resolvedDepth = 0;
		int resolvedCount = 0;
		if (!TryAvoidRoute(query, rectCount, 0, ref budget, ref resolvedDepth, ref resolvedCount)) return false;

		int waypointCount = resolvedCount - 1;
		if (waypointCount <= 0 || waypointCount > WaypointBuffer.Length) return false;

		float fallbackY = pf.Waypoints[0].Y;
		int resolvedOffset = RouteBufferOffset(resolvedDepth);
		for (int index = 0; index < waypointCount; index++)
		{
			pf.Waypoints[index] = RouteWorldPoint(query, _routePoints[resolvedOffset + index + 1], fallbackY);
		}

		pf.WaypointCount = waypointCount;
		pf.CurrentWaypointIndex = 0;
		pf.HasValidCorridor = true;
		return true;
	}

	private bool TryAvoidRoute(DtNavMeshQuery query, int rectCount, int depth, ref int budget, ref int resolvedDepth, ref int resolvedCount)
	{
		int offset = RouteBufferOffset(depth);
		int count = _routeCounts[depth];

		if (!TryFindCrossing(offset, count, rectCount, out int segment, out int rectIndex))
		{
			resolvedDepth = depth;
			resolvedCount = count;
			return true;
		}

		if (depth + 1 >= RouteDepthCapacity || budget <= 0) return false;
		if (count + 2 > RoutePointCapacity) return false;

		RoutePoint from = _routePoints[offset + segment];
		RoutePoint to = _routePoints[offset + segment + 1];
		float deltaX = to.X - from.X;
		float deltaZ = to.Z - from.Z;
		float length = MathF.Sqrt(deltaX * deltaX + deltaZ * deltaZ);
		if (length < RouteOverlapEpsilon)
		{
			for (int index = segment + 1; index + 1 < count; index++)
			{
				_routePoints[offset + index] = _routePoints[offset + index + 1];
			}

			_routeCounts[depth] = count - 1;
			return TryAvoidRoute(query, rectCount, depth, ref budget, ref resolvedDepth, ref resolvedCount);
		}

		float directionX = deltaX / length;
		float directionZ = deltaZ / length;
		RouteRect rect = _routeRects[rectIndex];
		float side = directionX * (rect.CentreZ - from.Z) - directionZ * (rect.CentreX - from.X) >= 0f ? 1f : -1f;

		Span<RoutePoint> corners = stackalloc RoutePoint[4];
		for (int attempt = 0; attempt < 2; attempt++)
		{
			OrderDetourCorners(rect, directionX, directionZ, attempt == 0 ? side : -side, corners);

			for (int order = 0; order < 2; order++)
			{
				RoutePoint first = order == 0 ? corners[0] : corners[1];
				RoutePoint second = order == 0 ? corners[1] : corners[0];
				if (TryRouteThrough(from, to, first, second, segment, depth, rectIndex, rectCount, query, ref budget, ref resolvedDepth, ref resolvedCount)) return true;
			}
		}

		return false;
	}

	private bool TryRouteThrough(RoutePoint from, RoutePoint to, RoutePoint first, RoutePoint second, int segment, int depth, int avoided, int rectCount, DtNavMeshQuery query, ref int budget, ref int resolvedDepth, ref int resolvedCount)
	{
		if (budget <= 0) return false;
		budget--;

		if (!IsDetourSegmentValid(avoided, from, first, query)) return false;
		if (!IsDetourSegmentValid(avoided, first, second, query)) return false;
		if (!IsDetourSegmentValid(avoided, second, to, query)) return false;

		int sourceOffset = RouteBufferOffset(depth);
		int sourceCount = _routeCounts[depth];
		int targetDepth = depth + 1;
		int targetOffset = RouteBufferOffset(targetDepth);

		Array.Copy(_routePoints, sourceOffset, _routePoints, targetOffset, segment + 1);
		int targetCount = segment + 1;
		if (!TryAppendRoutePoint(ref targetCount, targetOffset, first)) return false;
		if (!TryAppendRoutePoint(ref targetCount, targetOffset, second)) return false;
		for (int index = segment + 1; index < sourceCount; index++)
		{
			if (!TryAppendRoutePoint(ref targetCount, targetOffset, _routePoints[sourceOffset + index])) return false;
		}

		_routeCounts[targetDepth] = targetCount;
		return TryAvoidRoute(query, rectCount, targetDepth, ref budget, ref resolvedDepth, ref resolvedCount);
	}

	private int RouteBufferOffset(int depth) => depth * RoutePointCapacity;

	private void AppendRoutePoint(int depth, RoutePoint point)
	{
		int count = _routeCounts[depth];
		TryAppendRoutePoint(ref count, RouteBufferOffset(depth), point);
		_routeCounts[depth] = count;
	}

	private bool TryAppendRoutePoint(ref int count, int offset, RoutePoint point)
	{
		if (count > 0)
		{
			RoutePoint last = _routePoints[offset + count - 1];
			float deltaX = point.X - last.X;
			float deltaZ = point.Z - last.Z;
			if (deltaX * deltaX + deltaZ * deltaZ < RouteSegmentEpsilon) return true;
		}

		if (count == RoutePointCapacity) return false;

		_routePoints[offset + count] = point;
		count++;
		return true;
	}

	private bool TryFindCrossing(int offset, int count, int rectCount, out int segment, out int rectIndex)
	{
		for (int index = 0; index + 1 < count; index++)
		{
			RoutePoint from = _routePoints[offset + index];
			RoutePoint to = _routePoints[offset + index + 1];
			float nearest = float.MaxValue;
			int nearestRect = -1;

			for (int other = 0; other < rectCount; other++)
			{
				if (!SegmentCrossesRect(_routeRects[other], from, to, out float enter)) continue;
				if (enter >= nearest) continue;

				nearest = enter;
				nearestRect = other;
			}

			if (nearestRect < 0) continue;

			segment = index;
			rectIndex = nearestRect;
			return true;
		}

		segment = -1;
		rectIndex = -1;
		return false;
	}

	private bool IsDetourSegmentValid(int avoided, RoutePoint from, RoutePoint to, DtNavMeshQuery query)
	{
		if (MathF.Abs(from.X - to.X) < RouteSegmentEpsilon && MathF.Abs(from.Z - to.Z) < RouteSegmentEpsilon) return true;
		if (SegmentCrossesRect(_routeRects[avoided], from, to, out _)) return false;

		return IsSegmentNavigable(query, from, to);
	}

	private bool IsSegmentNavigable(DtNavMeshQuery query, RoutePoint from, RoutePoint to)
	{
		float deltaX = to.X - from.X;
		float deltaZ = to.Z - from.Z;
		float length = MathF.Sqrt(deltaX * deltaX + deltaZ * deltaZ);
		int steps = Math.Max(1, (int)MathF.Ceiling(length / RouteGroundSampleStep));

		for (int index = 0; index <= steps; index++)
		{
			float t = (float)index / steps;
			if (!IsGroundNavigableAt(query, from.X + deltaX * t, from.Z + deltaZ * t)) return false;
		}

		return true;
	}

	private bool IsGroundNavigableAt(DtNavMeshQuery query, float worldX, float worldZ)
	{
		var probe = new RcVec3f(worldX, 0f, worldZ);
		_routeGroundProbe.Found = false;
		query.QueryPolygons(probe, RouteProbeExtentsVector, _filter, _routeGroundProbe);
		return _routeGroundProbe.Found;
	}

	private class RouteGroundProbeQuery : IDtPolyQuery
	{
		public bool Found;
		public DtMeshTile? Tile;
		public int PolyIndex;

		public void Process(DtMeshTile tile, ReadOnlySpan<int> polygons, ReadOnlySpan<long> polygonRefs, int total)
		{
			if (polygonRefs.Length == 0) return;

			Found = true;
			if (Tile != null) return;

			Tile = tile;
			PolyIndex = polygons[0];
		}
	}

	private Vector3 RouteWorldPoint(DtNavMeshQuery query, RoutePoint point, float fallbackY)
	{
		var probe = new RcVec3f(point.X, fallbackY, point.Z);
		_routeGroundProbe.Found = false;
		_routeGroundProbe.Tile = null;
		query.QueryPolygons(probe, RouteProbeExtentsVector, _filter, _routeGroundProbe);

		DtNavMesh? navMesh = query.GetAttachedNavMesh();
		if (!_routeGroundProbe.Found || navMesh == null || _routeGroundProbe.Tile == null) return new Vector3(point.X, fallbackY, point.Z);

		DtPoly poly = _routeGroundProbe.Tile.data.polys[_routeGroundProbe.PolyIndex];
		navMesh.GetPolyHeight(_routeGroundProbe.Tile, poly, probe, out float height);
		return new Vector3(point.X, height, point.Z);
	}

	private static int DropContainedRects(RouteRect[] rects, int count)
	{
		for (int outer = 0; outer < count; outer++)
		{
			bool contained = false;
			for (int inner = 0; inner < count && !contained; inner++)
			{
				if (inner == outer) continue;
				contained = RectContainsRect(rects[inner], rects[outer]);
			}

			if (!contained) continue;

			for (int index = outer; index + 1 < count; index++) rects[index] = rects[index + 1];
			count--;
			outer--;
		}

		return count;
	}

	private static bool RectContainsRect(in RouteRect outer, in RouteRect inner)
	{
		Span<RoutePoint> corners = stackalloc RoutePoint[4];
		FillCorners(inner, corners);
		return RectContainsPoint(outer, corners[0])
			&& RectContainsPoint(outer, corners[1])
			&& RectContainsPoint(outer, corners[2])
			&& RectContainsPoint(outer, corners[3]);
	}

	private static bool RectContainsPoint(in RouteRect rect, RoutePoint point)
	{
		float offsetX = point.X - rect.CentreX;
		float offsetZ = point.Z - rect.CentreZ;
		float alongLength = offsetX * rect.AxisLengthX + offsetZ * rect.AxisLengthZ;
		float alongWidth = offsetX * rect.AxisWidthX + offsetZ * rect.AxisWidthZ;
		return MathF.Abs(alongLength) < rect.HalfLength && MathF.Abs(alongWidth) < rect.HalfWidth;
	}

	private static void FillCorners(in RouteRect rect, Span<RoutePoint> corners)
	{
		float lengthX = rect.AxisLengthX * rect.HalfLength;
		float lengthZ = rect.AxisLengthZ * rect.HalfLength;
		float widthX = rect.AxisWidthX * rect.HalfWidth;
		float widthZ = rect.AxisWidthZ * rect.HalfWidth;

		corners[0] = new RoutePoint(rect.CentreX + lengthX + widthX, rect.CentreZ + lengthZ + widthZ);
		corners[1] = new RoutePoint(rect.CentreX + lengthX - widthX, rect.CentreZ + lengthZ - widthZ);
		corners[2] = new RoutePoint(rect.CentreX - lengthX - widthX, rect.CentreZ - lengthZ - widthZ);
		corners[3] = new RoutePoint(rect.CentreX - lengthX + widthX, rect.CentreZ - lengthZ + widthZ);
	}

	private static void OrderDetourCorners(in RouteRect rect, float directionX, float directionZ, float side, Span<RoutePoint> corners)
	{
		FillCorners(rect, corners);

		float normalX = -directionZ * side;
		float normalZ = directionX * side;
		int first = -1;
		int second = -1;
		float firstRank = float.MinValue;
		float secondRank = float.MinValue;

		for (int index = 0; index < 4; index++)
		{
			float rank = (corners[index].X - rect.CentreX) * normalX + (corners[index].Z - rect.CentreZ) * normalZ;
			if (rank > firstRank)
			{
				secondRank = firstRank;
				second = first;
				firstRank = rank;
				first = index;
			}
			else if (rank > secondRank)
			{
				secondRank = rank;
				second = index;
			}
		}

		RoutePoint firstPoint = corners[first];
		RoutePoint secondPoint = corners[second];
		bool swap = firstPoint.X * directionX + firstPoint.Z * directionZ > secondPoint.X * directionX + secondPoint.Z * directionZ;
		corners[0] = swap ? secondPoint : firstPoint;
		corners[1] = swap ? firstPoint : secondPoint;
	}

	private static bool SegmentCrossesRect(in RouteRect rect, RoutePoint from, RoutePoint to, out float enter)
	{
		float fromLength = (from.X - rect.CentreX) * rect.AxisLengthX + (from.Z - rect.CentreZ) * rect.AxisLengthZ;
		float fromWidth = (from.X - rect.CentreX) * rect.AxisWidthX + (from.Z - rect.CentreZ) * rect.AxisWidthZ;
		float toLength = (to.X - rect.CentreX) * rect.AxisLengthX + (to.Z - rect.CentreZ) * rect.AxisLengthZ;
		float toWidth = (to.X - rect.CentreX) * rect.AxisWidthX + (to.Z - rect.CentreZ) * rect.AxisWidthZ;

		float fromT = 0f;
		float toT = 1f;
		float halfLength = rect.HalfLength - RouteCrossingEpsilon;
		float halfWidth = rect.HalfWidth - RouteCrossingEpsilon;
		if (!ClipSegmentAxis(fromLength, toLength - fromLength, halfLength, ref fromT, ref toT))
		{
			enter = 0f;
			return false;
		}

		if (!ClipSegmentAxis(fromWidth, toWidth - fromWidth, halfWidth, ref fromT, ref toT))
		{
			enter = 0f;
			return false;
		}

		if (toT - fromT <= RouteOverlapEpsilon)
		{
			enter = 0f;
			return false;
		}

		enter = MathF.Max(0f, fromT);
		return true;
	}

	private static bool ClipSegmentAxis(float start, float travel, float half, ref float fromT, ref float toT)
	{
		if (MathF.Abs(travel) < RouteSegmentEpsilon)
		{
			return MathF.Abs(start) <= half;
		}

		float first = (-half - start) / travel;
		float second = (half - start) / travel;
		if (first > second)
		{
			float swap = first;
			first = second;
			second = swap;
		}

		if (first > fromT) fromT = first;
		if (second < toT) toT = second;
		return fromT <= toT;
	}
}
