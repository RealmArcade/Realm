using DotRecast.Core.Numerics;

namespace Realm.Ecs.Services
{
	/// <summary>
	///     Outcome of finding a navmesh starting point for an entity that began off the mesh: what was asked for, what was
	///     found, and how far the start had to move to reach it.
	/// </summary>
	public readonly struct NavMeshStartRecovery
	{
		/// <summary>Whether the plain search failed and the wider fallback search found the start.</summary>
		public readonly bool UsedFallback;
		/// <summary>Whether a start point was found at all.</summary>
		public readonly bool Found;
		/// <summary>The position the entity asked to start from.</summary>
		public readonly RcVec3f Requested;
		/// <summary>The point on the mesh the search settled on, which is where the entity is moved.</summary>
		public readonly RcVec3f Snapped;
		/// <summary>The polygon reference of the start point, or 0 when none was found.</summary>
		public readonly long StartRef;
		/// <summary>How far sideways the start moved to reach the mesh, in meters.</summary>
		public readonly float LateralDistance;
		/// <summary>How far vertically the start moved to reach the mesh, which tells a cliff from a slope.</summary>
		public readonly float VerticalDelta;

		/// <summary>Reports where the search for a start point settled.</summary>
		/// <param name="usedFallback">Whether the wider fallback search produced the result.</param>
		/// <param name="found">Whether a start point was found.</param>
		/// <param name="requested">The position that was asked for.</param>
		/// <param name="snapped">The point on the mesh that was found.</param>
		/// <param name="startRef">The polygon reference of the start point.</param>
		/// <param name="lateralDistance">How far sideways the start moved.</param>
		/// <param name="verticalDelta">How far vertically the start moved.</param>
		public NavMeshStartRecovery(bool usedFallback, bool found, RcVec3f requested, RcVec3f snapped, long startRef, float lateralDistance, float verticalDelta)
		{
			UsedFallback = usedFallback;
			Found = found;
			Requested = requested;
			Snapped = snapped;
			StartRef = startRef;
			LateralDistance = lateralDistance;
			VerticalDelta = verticalDelta;
		}
	}
}
