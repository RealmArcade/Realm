using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Meta;

/// <summary>
/// Tracks accumulated hero experience points.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public struct Experience
{
	/// <summary>Experience points the entity has collected in total.</summary>
	public int Current;

	/// <summary>Creates the experience an entity starts with, which is zero for a new hero.</summary>
	public Experience(int current)
	{
		Current = current;
	}

	/// <summary>The stored amount, readable without unwrapping the struct.</summary>
	public int Value => Current;

	/// <summary>Lets experience be read as a plain number, so a threshold check needs no unwrapping.</summary>
	public static implicit operator int(Experience experience) => experience.Current;
	/// <summary>Lets a plain number be stored as experience, so a computed total needs no wrapping.</summary>
	public static implicit operator Experience(int current) => new(current);
}
