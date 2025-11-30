using System.Runtime.InteropServices;

namespace Realm.Ecs.Common;

/// <summary>
///     A type-safe wrapper for an Entity that is guaranteed to represent a player.
///     This enforces compile-time type safety for player references.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct PlayerEntity
{
	/// <summary>Wraps the entity that stands for one player slot.</summary>
	/// <param name="value">The player's entity.</param>
	public PlayerEntity(Entity value)
	{
		Value = value;
	}

	/// <summary>The entity that stands for the player slot.</summary>
	public Entity Value { get; }
}
