using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Realm.Ecs.Services;

namespace Realm.Ecs;

/// <summary>
///     The world's component access surface: it adds, reads, writes and removes the values behind the component masks, and it
///     is the only place a structural change to an entity's component set is made.
/// </summary>
public partial class EcsWorld
{
	/// <summary>
	///     Gives an entity a value for a component and returns it by reference, so a construction path can fill the stored value
	///     in place instead of copying it again.
	/// </summary>
	/// <typeparam name="T">The component type to add.</typeparam>
	/// <param name="entity">The entity that receives the component.</param>
	/// <param name="component">The value to store, or the type's default.</param>
	/// <returns>A reference to the stored value.</returns>
	public ref T Add<T>(Entity entity, in T component = default) where T : unmanaged
	{
		AssertNotForkedIntoWorkers("Adding a component");

		int id = entity.Id;
		int cId = ComponentType<T>.Id;
		var buffer = GetOrCreateBuffer<T>(cId);
		buffer.Set(id, component);

		int chunk = id >> 6;
		ulong bit = 1UL << (id & 63);
		_componentBitsets[cId][chunk] |= bit;

		_entityMasks.Set(id, _entityMasks.Get(id) | ComponentMask.FromId(cId));
		return ref buffer.Get(id);
	}

	/// <summary>Returns the value an entity already holds for a component, and adds it first when the entity does not hold it.</summary>
	/// <typeparam name="T">The component type.</typeparam>
	/// <param name="entity">The entity to read or extend.</param>
	/// <param name="component">The value to store when the entity does not hold the component.</param>
	/// <returns>A reference to the stored value.</returns>
	public ref T AddOrGet<T>(Entity entity, in T component = default) where T : unmanaged
	{
		if (Has<T>(entity))
		{
			return ref Get<T>(entity);
		}
		return ref Add(entity, component);
	}

	/// <summary>Writes a value into the entity's storage for a component, adding the slot first when the entity has none.</summary>
	/// <typeparam name="T">The component type to write.</typeparam>
	/// <param name="entity">The entity that receives the value.</param>
	/// <param name="component">The value to store.</param>
	public void Set<T>(Entity entity, in T component) where T : unmanaged
	{
		AssertNotForkedIntoWorkers("Setting a component");

		int id = entity.Id;
		int cId = ComponentType<T>.Id;
		var buffer = GetOrCreateBuffer<T>(cId);
		buffer.Set(id, component);

		int chunk = id >> 6;
		ulong bit = 1UL << (id & 63);
		_componentBitsets[cId][chunk] |= bit;

		_entityMasks.Set(id, _entityMasks.Get(id) | ComponentMask.FromId(cId));
	}

	/// <summary>
	///     Writes a value the way <see cref="Set{T}" /> does. It exists for call sites that read as "store this, adding it if the
	///     entity does not have it", which is what most of the simulation asks for.
	/// </summary>
	/// <typeparam name="T">The component type to write.</typeparam>
	/// <param name="entity">The entity that receives the value.</param>
	/// <param name="component">The value to store.</param>
	public void SetOrAdd<T>(Entity entity, in T component) where T : unmanaged
	{
		Set<T>(entity, component);
	}

	/// <summary>
	///     Reads the stored value of a component by reference, so the caller writes the component in place without a copy. The
	///     caller must know the entity holds the component; it allocates nothing and checks nothing.
	/// </summary>
	/// <typeparam name="T">The component type to read.</typeparam>
	/// <param name="entity">The entity to read.</param>
	/// <returns>A reference to the stored value.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public ref T Get<T>(Entity entity) where T : unmanaged
	{
		int id = entity.Id;
		int cId = ComponentType<T>.Id;
		var buffer = (ComponentBuffer<T>)_buffers[cId];
		return ref buffer.Get(id);
	}

	/// <summary>Reads a component into a local copy, and reports false when the entity does not hold it.</summary>
	/// <typeparam name="T">The component type to read.</typeparam>
	/// <param name="entity">The entity to read.</param>
	/// <param name="component">Receives the value, or the type's default when the entity does not hold it.</param>
	/// <returns>Whether the entity held the component.</returns>
	public bool TryGet<T>(Entity entity, out T component) where T : unmanaged
	{
		if (Has<T>(entity))
		{
			component = Get<T>(entity);
			return true;
		}
		component = default;
		return false;
	}

	/// <summary>Reports whether a live entity holds a component, tested against the component bitset of its type.</summary>
	/// <typeparam name="T">The component type to test.</typeparam>
	/// <param name="entity">The entity to test.</param>
	/// <returns>Whether the entity is alive and holds the component.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public bool Has<T>(Entity entity) where T : unmanaged
	{
		int id = entity.Id;
		if (id < 0 || id >= MAX_ENTITIES || _alive.Get(id) == 0) return false;
		int cId = ComponentType<T>.Id;
		int chunk = id >> 6;
		ulong bit = 1UL << (id & 63);
		ulong[]? componentBitset = Volatile.Read(ref _componentBitsets[cId]);
		return componentBitset != null && (componentBitset[chunk] & bit) != 0;
	}

	/// <summary>Reports whether a live entity holds every component a mask names, answered from its component mask.</summary>
	/// <param name="entity">The entity to test.</param>
	/// <param name="mask">The components that must all be present.</param>
	/// <returns>Whether the entity is alive and holds every named component.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public bool Has(Entity entity, ComponentMask mask)
	{
		int id = entity.Id;
		if (id < 0 || id >= MAX_ENTITIES || _alive.Get(id) == 0) return false;
		return _entityMasks.Get(id).HasAll(mask);
	}

	/// <summary>
	///     Takes a component away from an entity: its bit is cleared and its value is cleared, which runs the payload cleanup the
	///     type registers. A handle that is not alive, or holds no such component, does nothing.
	/// </summary>
	/// <typeparam name="T">The component type to remove.</typeparam>
	/// <param name="entity">The entity that loses the component.</param>
	public void Remove<T>(Entity entity) where T : unmanaged
	{
		AssertNotForkedIntoWorkers("Removing a component");

		int id = entity.Id;
		if (id < 0 || id >= MAX_ENTITIES || _alive.Get(id) == 0) return;
		int cId = ComponentType<T>.Id;
		if (_componentBitsets[cId] == null) return;

		int chunk = id >> 6;
		ulong bit = 1UL << (id & 63);
		_componentBitsets[cId][chunk] &= ~bit;

		_buffers[cId]?.Clear(id);
		_entityMasks.Set(id, ClearMaskBit(_entityMasks.Get(id), cId));
	}

	/// <summary>Returns the buffer a component type stores its values in, so a caller can read the whole array at once.</summary>
	/// <typeparam name="T">The component type whose buffer is wanted.</typeparam>
	/// <returns>The buffer of that component type.</returns>
	public ComponentBuffer<T> GetBuffer<T>() where T : unmanaged
	{
		int cId = ComponentType<T>.Id;
		return GetOrCreateBuffer<T>(cId);
	}

	/// <summary>
	///     Points a component buffer at memory that belongs to someone else, which is how the WebAssembly host shares one ECS
	///     between the map script and the authority.
	/// </summary>
	/// <typeparam name="T">The component type stored in the shared memory.</typeparam>
	/// <param name="pointer">The start of the shared region.</param>
	/// <param name="lengthInBytes">How many bytes of the region belong to this component.</param>
	/// <param name="capacity">How many values the region holds, or -1 to derive it from the length.</param>
	public void BindExternalComponentMemory<T>(IntPtr pointer, int lengthInBytes, int capacity = -1) where T : unmanaged
	{
		int cId = ComponentType<T>.Id;
		var buffer = GetOrCreateBuffer<T>(cId);
		buffer.BindExternalMemory(pointer, lengthInBytes, capacity);
	}
}
