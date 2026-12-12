using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Meta;

/// <summary>
/// Tracks accumulated hero experience points.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public struct Experience
{
	public int Current;

	public Experience(int current)
	{
		Current = current;
	}

	public int Value => Current;

	public static implicit operator int(Experience experience) => experience.Current;
	public static implicit operator Experience(int current) => new(current);
}
