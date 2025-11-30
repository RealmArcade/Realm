using System;
using System.Runtime.InteropServices;

namespace Realm.Ecs;

/// <summary>
/// Represents an entity handle in the ECS world.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct Entity(int Id) : IEquatable<Entity>
{
	/// <summary>The handle that stands for no entity, which a reference that points at nothing holds.</summary>
	public static readonly Entity Null = new Entity(-1);

	/// <summary>Whether the handle stands for no entity, which a reference that points at nothing reports.</summary>
	public bool IsNull => Id < 0;

	/// <summary>Reads the identifier as the plain integer the component arrays are indexed with.</summary>
	/// <param name="entity">The handle to read.</param>
	/// <returns>The entity identifier.</returns>
	public static implicit operator int(Entity entity) => entity.Id;

	/// <summary>Wraps an identifier as a handle, so a stored integer can address the world again.</summary>
	/// <param name="id">The entity identifier.</param>
	/// <returns>The handle.</returns>
	public static implicit operator Entity(int id) => new Entity(id);

	public override string ToString() => IsNull ? "Entity.Null" : $"Entity({Id})";
}
