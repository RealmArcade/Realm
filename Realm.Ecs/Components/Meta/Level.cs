using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Meta;

/// <summary>
/// Tracks current hero advancement level.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public struct Level
{
	/// <summary>The hero's current advancement level, starting at one.</summary>
	public int Value;

	/// <summary>Creates the level component.</summary>
	/// <param name="value">The level the hero starts at.</param>
	public Level(int value)
	{
		Value = value;
	}

	/// <summary>Lets the level stand where a plain number is expected.</summary>
	/// <param name="level">The level component.</param>
	/// <returns>The level as a number.</returns>
	public static implicit operator int(Level level) => level.Value;

	/// <summary>Lets a number stand where the level component is expected.</summary>
	/// <param name="value">The level as a number.</param>
	/// <returns>The level component.</returns>
	public static implicit operator Level(int value) => new(value);
}
