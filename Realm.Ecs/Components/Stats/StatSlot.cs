using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Stats;

/// <summary>
/// Describes one stat and the value an entity currently has for it.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct StatSlot
{
	/// <summary>The content id of the stat this slot states.</summary>
	public int StatStringId;

	/// <summary>The value the entity has for that stat.</summary>
	public float Value;
}
