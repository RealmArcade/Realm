using System.Runtime.InteropServices;
using Realm.Ecs.Common;

namespace Realm.Ecs.Components.Resources;

/// <summary>
///     Names the resource a worker was assigned to by the building that raised it, which is what the map's worker AI
///     sends it to gather.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct WorkerAssignment
{
	/// <summary>The content id of the resource the worker was assigned to gather.</summary>
	public int ResourceTypeStringId;

	/// <summary>Assigns a worker to one resource.</summary>
	/// <param name="resourceType">The resource the worker gathers.</param>
	public WorkerAssignment(string resourceType)
	{
		ResourceTypeStringId = StringRegistry.GetOrAdd(resourceType);
	}

	/// <summary>The resource the worker gathers, read and written by name while the component stores an id.</summary>
	public string ResourceType
	{
		get => StringRegistry.Get(ResourceTypeStringId);
		set => ResourceTypeStringId = StringRegistry.GetOrAdd(value);
	}
}
