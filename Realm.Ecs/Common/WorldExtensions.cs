using System;

namespace Realm.Ecs.Common;

/// <summary>
///     Reads and writes that tolerate an entity which is gone or never had the component, so a caller does not repeat the
///     alive-and-holds check at every site. A missing component reads as the fallback and a write to it is dropped.
/// </summary>
public static class WorldExtensions
{
	/// <summary>Reads a component, and the fallback when the entity is gone or does not hold it.</summary>
	/// <typeparam name="TComponent">The component type to read.</typeparam>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity to read.</param>
	/// <param name="fallback">The value returned when the component cannot be read.</param>
	/// <returns>The component the entity holds, or the fallback.</returns>
	public static TComponent GetOrDefault<TComponent>(
		this EcsWorld world,
		Entity entity,
		TComponent fallback = default)
		where TComponent : unmanaged
	{
		if (world.IsAlive(entity) && world.Has<TComponent>(entity))
			return world.Get<TComponent>(entity);
		return fallback;
	}

	/// <summary>
	///     Reads one field of a component, and the fallback when the entity is gone or does not hold the component. It saves
	///     the caller from copying the whole component to read one value out of it.
	/// </summary>
	/// <typeparam name="TComponent">The component type to read.</typeparam>
	/// <typeparam name="TField">The field type the selector returns.</typeparam>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity to read.</param>
	/// <param name="selector">Reads the wanted field from the component.</param>
	/// <param name="fallback">The value returned when the component cannot be read.</param>
	/// <returns>The field the selector read, or the fallback.</returns>
	public static TField GetFieldOrDefault<TComponent, TField>(
		this EcsWorld world,
		Entity entity,
		Func<TComponent, TField> selector,
		TField fallback = default!)
		where TComponent : unmanaged
	{
		if (world.IsAlive(entity) && world.Has<TComponent>(entity))
			return selector(world.Get<TComponent>(entity));
		return fallback;
	}

	/// <summary>Changes a component in place, and does nothing when the entity is gone or does not hold it.</summary>
	/// <typeparam name="TComponent">The component type to change.</typeparam>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity to change.</param>
	/// <param name="mutator">Changes the component by reference, so no component is copied.</param>
	public static void Mutate<TComponent>(
		this EcsWorld world,
		Entity entity,
		ComponentMutator<TComponent> mutator)
		where TComponent : unmanaged
	{
		if (world.IsAlive(entity) && world.Has<TComponent>(entity))
			mutator(ref world.Get<TComponent>(entity));
	}

	/// <summary>Writes a component, and does nothing when the entity is gone or does not hold it.</summary>
	/// <typeparam name="TComponent">The component type to write.</typeparam>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity to write.</param>
	/// <param name="newValue">The component to store.</param>
	public static void SetIfAlive<TComponent>(
		this EcsWorld world,
		Entity entity,
		TComponent newValue)
		where TComponent : unmanaged
	{
		if (world.IsAlive(entity) && world.Has<TComponent>(entity))
			world.Set(entity, newValue);
	}

	/// <summary>
	///     Returns the component an entity holds, adding it first when the entity has none, so a caller that only needs the
	///     final value never asks whether the component was there.
	/// </summary>
	/// <typeparam name="TComponent">The component type to add or read.</typeparam>
	/// <param name="world">The world the entity lives in.</param>
	/// <param name="entity">The entity to add the component to.</param>
	/// <param name="component">The value to add when the entity holds none.</param>
	/// <returns>The component now held, by reference.</returns>
	public static ref TComponent AddOrGet<TComponent>(
		this EcsWorld world,
		Entity entity,
		in TComponent component = default)
		where TComponent : unmanaged
	{
		if (world.Has<TComponent>(entity))
			return ref world.Get<TComponent>(entity);
		return ref world.Add(entity, component);
	}

	/// <summary>Creates an entity that carries one component, in one call.</summary>
	/// <typeparam name="T1">The component type the entity is created with.</typeparam>
	/// <param name="world">The world the entity is created in.</param>
	/// <param name="c1">The component to add.</param>
	/// <returns>The new entity.</returns>
	public static Entity Create<T1>(this EcsWorld world, in T1 c1) where T1 : unmanaged
	{
		Entity e = world.Create();
		world.Add(e, c1);
		return e;
	}

	/// <summary>Creates an entity that carries two components, in one call.</summary>
	/// <typeparam name="T1">The first component type the entity is created with.</typeparam>
	/// <typeparam name="T2">The second component type the entity is created with.</typeparam>
	/// <param name="world">The world the entity is created in.</param>
	/// <param name="c1">The first component to add.</param>
	/// <param name="c2">The second component to add.</param>
	/// <returns>The new entity.</returns>
	public static Entity Create<T1, T2>(this EcsWorld world, in T1 c1, in T2 c2) where T1 : unmanaged where T2 : unmanaged
	{
		Entity e = world.Create();
		world.Add(e, c1);
		world.Add(e, c2);
		return e;
	}

	/// <summary>Creates an entity that carries three components, in one call.</summary>
	/// <typeparam name="T1">The first component type the entity is created with.</typeparam>
	/// <typeparam name="T2">The second component type the entity is created with.</typeparam>
	/// <typeparam name="T3">The third component type the entity is created with.</typeparam>
	/// <param name="world">The world the entity is created in.</param>
	/// <param name="c1">The first component to add.</param>
	/// <param name="c2">The second component to add.</param>
	/// <param name="c3">The third component to add.</param>
	/// <returns>The new entity.</returns>
	public static Entity Create<T1, T2, T3>(this EcsWorld world, in T1 c1, in T2 c2, in T3 c3) where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged
	{
		Entity e = world.Create();
		world.Add(e, c1);
		world.Add(e, c2);
		world.Add(e, c3);
		return e;
	}

	/// <summary>Creates an entity that carries four components, in one call.</summary>
	/// <typeparam name="T1">The first component type the entity is created with.</typeparam>
	/// <typeparam name="T2">The second component type the entity is created with.</typeparam>
	/// <typeparam name="T3">The third component type the entity is created with.</typeparam>
	/// <typeparam name="T4">The fourth component type the entity is created with.</typeparam>
	/// <param name="world">The world the entity is created in.</param>
	/// <param name="c1">The first component to add.</param>
	/// <param name="c2">The second component to add.</param>
	/// <param name="c3">The third component to add.</param>
	/// <param name="c4">The fourth component to add.</param>
	/// <returns>The new entity.</returns>
	public static Entity Create<T1, T2, T3, T4>(this EcsWorld world, in T1 c1, in T2 c2, in T3 c3, in T4 c4) where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged
	{
		Entity e = world.Create();
		world.Add(e, c1);
		world.Add(e, c2);
		world.Add(e, c3);
		world.Add(e, c4);
		return e;
	}

	/// <summary>Creates an entity that carries five components, in one call.</summary>
	/// <typeparam name="T1">The first component type the entity is created with.</typeparam>
	/// <typeparam name="T2">The second component type the entity is created with.</typeparam>
	/// <typeparam name="T3">The third component type the entity is created with.</typeparam>
	/// <typeparam name="T4">The fourth component type the entity is created with.</typeparam>
	/// <typeparam name="T5">The fifth component type the entity is created with.</typeparam>
	/// <param name="world">The world the entity is created in.</param>
	/// <param name="c1">The first component to add.</param>
	/// <param name="c2">The second component to add.</param>
	/// <param name="c3">The third component to add.</param>
	/// <param name="c4">The fourth component to add.</param>
	/// <param name="c5">The fifth component to add.</param>
	/// <returns>The new entity.</returns>
	public static Entity Create<T1, T2, T3, T4, T5>(this EcsWorld world, in T1 c1, in T2 c2, in T3 c3, in T4 c4, in T5 c5) where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged where T5 : unmanaged
	{
		Entity e = world.Create();
		world.Add(e, c1);
		world.Add(e, c2);
		world.Add(e, c3);
		world.Add(e, c4);
		world.Add(e, c5);
		return e;
	}
}
