using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Associates an entity with its controlling player slot index.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public struct UnitOwnerPlayer
{
	/// <summary>The player slot index that owns the entity.</summary>
	public int Value;

	/// <summary>Creates the owner component from a player slot index.</summary>
	/// <param name="value">The player slot index that owns the entity.</param>
	public UnitOwnerPlayer(int value)
	{
		Value = value;
	}

	/// <summary>The player slot index that owns the entity, named as map scripts address it.</summary>
	public int PlayerIndex => Value;

	/// <summary>Reads the owner as the plain player slot index.</summary>
	/// <param name="owner">The owner component to read.</param>
	/// <returns>The player slot index.</returns>
	public static implicit operator int(UnitOwnerPlayer owner) => owner.Value;

	/// <summary>Wraps a player slot index as an owner, so an owner can be assigned from an integer.</summary>
	/// <param name="value">The player slot index that owns the entity.</param>
	/// <returns>The owner component.</returns>
	public static implicit operator UnitOwnerPlayer(int value) => new(value);
}
