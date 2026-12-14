using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Resources;

/// <summary>
///     Tracks the active construction task assigned to a worker unit, referencing the building entity being constructed.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct BuildTask
{
	/// <summary>The building the worker is raising.</summary>
	public Entity BuildingEntity;
	/// <summary>Seconds the worker needs on the building in total.</summary>
	public float TotalBuildTime;
	/// <summary>Seconds of building this worker has done so far.</summary>
	public float Progress;

	/// <summary>Assigns a worker to a building it has not started on yet.</summary>
	/// <param name="buildingEntity">The building to raise.</param>
	/// <param name="totalBuildTime">Seconds the worker needs in total.</param>
	public BuildTask(Entity buildingEntity, float totalBuildTime)
	{
		BuildingEntity = buildingEntity;
		TotalBuildTime = totalBuildTime;
		Progress = 0f;
	}
}