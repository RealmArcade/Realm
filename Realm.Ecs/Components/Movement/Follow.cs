using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Movement;

/// <summary>Follow component: unit follows a target entity.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Follow
{
	/// <summary>The entity the unit keeps close to, until it is told to do something else.</summary>
	public Entity Target;

	/// <summary>Makes a unit follow an entity.</summary>
	/// <param name="target">The entity the unit keeps close to.</param>
	public Follow(Entity target)
	{
		Target = target;
	}
}