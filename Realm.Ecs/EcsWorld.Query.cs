using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Realm.Ecs.Services;

namespace Realm.Ecs;

/// <inheritdoc/>
public partial class EcsWorld
{
	/// <summary>
	///     Returns the entities of one chunk that hold every component the query requires and none of the components it
	///     excludes. Work is done per chunk of 64 entities, so a query costs one bitmask read per component per chunk
	///     rather than a read per entity.
	/// </summary>
	/// <param name="query">The query that states which components must be present and which must be absent.</param>
	/// <param name="chunkIndex">The chunk of 64 entities to filter.</param>
	/// <returns>The matching entities as one bitmask, where a zero result means no entity in the chunk matches.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public ulong GetMatchingChunk(QueryDescription query, int chunkIndex)
	{
		ulong match = GetMatchingChunk(query.All, chunkIndex);
		if (match == 0 || query.None == ComponentMask.Empty) return match;

		ulong noneMatch = GetAnyMatchingChunk(query.None, chunkIndex);
		return match & ~noneMatch;
	}

	/// <summary>
	///     Returns the entities of one chunk that hold every component in the mask, by intersecting the bitset of each
	///     component it names.
	/// </summary>
	/// <param name="mask">The component types that must all be present.</param>
	/// <param name="chunkIndex">The chunk of 64 entities to filter.</param>
	/// <returns>The matching entities as one bitmask, where a zero result means no entity in the chunk matches.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public ulong GetMatchingChunk(ComponentMask mask, int chunkIndex)
	{
		ulong result = ~0UL;

		ulong m0 = mask.Mask0;
		while (m0 != 0)
		{
			int bit = BitOperations.TrailingZeroCount(m0);
			ulong[]? bitset = _componentBitsets[bit];
			if (bitset == null) return 0;
			result &= bitset[chunkIndex];
			if (result == 0) return 0;
			m0 &= m0 - 1;
		}

		ulong m1 = mask.Mask1;
		while (m1 != 0)
		{
			int bit = BitOperations.TrailingZeroCount(m1);
			ulong[]? bitset = _componentBitsets[64 + bit];
			if (bitset == null) return 0;
			result &= bitset[chunkIndex];
			if (result == 0) return 0;
			m1 &= m1 - 1;
		}

		ulong m2 = mask.Mask2;
		while (m2 != 0)
		{
			int bit = BitOperations.TrailingZeroCount(m2);
			ulong[]? bitset = _componentBitsets[128 + bit];
			if (bitset == null) return 0;
			result &= bitset[chunkIndex];
			if (result == 0) return 0;
			m2 &= m2 - 1;
		}

		ulong m3 = mask.Mask3;
		while (m3 != 0)
		{
			int bit = BitOperations.TrailingZeroCount(m3);
			ulong[]? bitset = _componentBitsets[192 + bit];
			if (bitset == null) return 0;
			result &= bitset[chunkIndex];
			if (result == 0) return 0;
			m3 &= m3 - 1;
		}

		return result;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private ulong GetAnyMatchingChunk(ComponentMask mask, int chunkIndex)
	{
		ulong result = 0UL;

		ulong m0 = mask.Mask0;
		while (m0 != 0)
		{
			int bit = BitOperations.TrailingZeroCount(m0);
			ulong[]? bitset = _componentBitsets[bit];
			if (bitset != null) result |= bitset[chunkIndex];
			m0 &= m0 - 1;
		}

		ulong m1 = mask.Mask1;
		while (m1 != 0)
		{
			int bit = BitOperations.TrailingZeroCount(m1);
			ulong[]? bitset = _componentBitsets[64 + bit];
			if (bitset != null) result |= bitset[chunkIndex];
			m1 &= m1 - 1;
		}

		ulong m2 = mask.Mask2;
		while (m2 != 0)
		{
			int bit = BitOperations.TrailingZeroCount(m2);
			ulong[]? bitset = _componentBitsets[128 + bit];
			if (bitset != null) result |= bitset[chunkIndex];
			m2 &= m2 - 1;
		}

		ulong m3 = mask.Mask3;
		while (m3 != 0)
		{
			int bit = BitOperations.TrailingZeroCount(m3);
			ulong[]? bitset = _componentBitsets[192 + bit];
			if (bitset != null) result |= bitset[chunkIndex];
			m3 &= m3 - 1;
		}

		return result;
	}

	/// <summary>Enumerates the entities a query describes, allocated once per call and reusable in a loop.</summary>
	/// <param name="query">The query that states which components must be present and which must be absent.</param>
	/// <returns>An enumerable that walks the matching entities without allocating per entity.</returns>
	public QueryEnumerable Query(in QueryDescription query) => new QueryEnumerable(this, query);

	/// <summary>Enumerates the entities that hold every component in the mask.</summary>
	/// <param name="mask">The component types that must all be present.</param>
	/// <returns>An enumerable that walks the matching entities without allocating per entity.</returns>
	public QueryEnumerable Query(ComponentMask mask) => new QueryEnumerable(this, mask);

	/// <summary>Enumerates the entities that hold one component type.</summary>
	/// <typeparam name="T">The component type an entity must hold.</typeparam>
	/// <returns>An enumerable that walks the matching entities without allocating per entity.</returns>
	public QueryEnumerable Query<T>() where T : unmanaged => Query(ComponentMasks.Of<T>());

	/// <summary>Enumerates the entities that hold both component types.</summary>
	/// <typeparam name="T1">The first component type an entity must hold.</typeparam>
	/// <typeparam name="T2">The second component type an entity must hold.</typeparam>
	/// <returns>An enumerable that walks the matching entities without allocating per entity.</returns>
	public QueryEnumerable Query<T1, T2>() where T1 : unmanaged where T2 : unmanaged => Query(ComponentMasks.Of<T1, T2>());

	/// <summary>Enumerates the entities that hold all three component types.</summary>
	/// <typeparam name="T1">The first component type an entity must hold.</typeparam>
	/// <typeparam name="T2">The second component type an entity must hold.</typeparam>
	/// <typeparam name="T3">The third component type an entity must hold.</typeparam>
	/// <returns>An enumerable that walks the matching entities without allocating per entity.</returns>
	public QueryEnumerable Query<T1, T2, T3>() where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged => Query(ComponentMasks.Of<T1, T2, T3>());

	/// <summary>Enumerates the entities that hold all four component types.</summary>
	/// <typeparam name="T1">The first component type an entity must hold.</typeparam>
	/// <typeparam name="T2">The second component type an entity must hold.</typeparam>
	/// <typeparam name="T3">The third component type an entity must hold.</typeparam>
	/// <typeparam name="T4">The fourth component type an entity must hold.</typeparam>
	/// <returns>An enumerable that walks the matching entities without allocating per entity.</returns>
	public QueryEnumerable Query<T1, T2, T3, T4>() where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged => Query(ComponentMasks.Of<T1, T2, T3, T4>());

	/// <summary>Counts the live entities a query describes, without materialising them.</summary>
	/// <param name="query">The query to count.</param>
	/// <returns>The number of live entities that match the query.</returns>
	public int CountEntities(in QueryDescription query)
	{
		int count = 0;
		for (int chunkIndex = 0; chunkIndex < BITSET_CHUNKS; chunkIndex++)
		{
			ulong active = _activeEntityBitset[chunkIndex];
			if (active == 0) continue;
			ulong match = active & GetMatchingChunk(query, chunkIndex);
			if (match != 0)
			{
				count += BitOperations.PopCount(match);
			}
		}
		return count;
	}

	/// <summary>Calls one callback per entity a query describes, with no component data.</summary>
	/// <param name="query">The query that states which entities to visit.</param>
	/// <param name="callback">The callback the matching entities are passed to.</param>
	public void Query(in QueryDescription query, EntityCallback callback)
	{
		foreach (var entity in Query(query))
		{
			callback(entity);
		}
	}

	/// <summary>Calls one callback per matching entity together with one component of it, by reference.</summary>
	/// <typeparam name="T1">The component type handed to the callback.</typeparam>
	/// <param name="query">The query that states which entities to visit.</param>
	/// <param name="callback">The callback each matching entity and its component are passed to.</param>
	public void Query<T1>(in QueryDescription query, EntityCallback<T1> callback) where T1 : unmanaged
	{
		var b1 = GetOrCreateBuffer<T1>(ComponentType<T1>.Id);
		foreach (var entity in Query(query))
		{
			callback(entity, ref b1.Get(entity.Id));
		}
	}

	/// <summary>Calls one callback per matching entity together with two components of it, by reference.</summary>
	/// <typeparam name="T1">The first component type handed to the callback.</typeparam>
	/// <typeparam name="T2">The second component type handed to the callback.</typeparam>
	/// <param name="query">The query that states which entities to visit.</param>
	/// <param name="callback">The callback each matching entity and its components are passed to.</param>
	public void Query<T1, T2>(in QueryDescription query, EntityCallback<T1, T2> callback) where T1 : unmanaged where T2 : unmanaged
	{
		var b1 = GetOrCreateBuffer<T1>(ComponentType<T1>.Id);
		var b2 = GetOrCreateBuffer<T2>(ComponentType<T2>.Id);
		foreach (var entity in Query(query))
		{
			callback(entity, ref b1.Get(entity.Id), ref b2.Get(entity.Id));
		}
	}

	/// <summary>Calls one callback per matching entity together with three components of it, by reference.</summary>
	/// <typeparam name="T1">The first component type handed to the callback.</typeparam>
	/// <typeparam name="T2">The second component type handed to the callback.</typeparam>
	/// <typeparam name="T3">The third component type handed to the callback.</typeparam>
	/// <param name="query">The query that states which entities to visit.</param>
	/// <param name="callback">The callback each matching entity and its components are passed to.</param>
	public void Query<T1, T2, T3>(in QueryDescription query, EntityCallback<T1, T2, T3> callback) where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged
	{
		var b1 = GetOrCreateBuffer<T1>(ComponentType<T1>.Id);
		var b2 = GetOrCreateBuffer<T2>(ComponentType<T2>.Id);
		var b3 = GetOrCreateBuffer<T3>(ComponentType<T3>.Id);
		foreach (var entity in Query(query))
		{
			callback(entity, ref b1.Get(entity.Id), ref b2.Get(entity.Id), ref b3.Get(entity.Id));
		}
	}

	/// <summary>Calls one callback per matching entity together with four components of it, by reference.</summary>
	/// <typeparam name="T1">The first component type handed to the callback.</typeparam>
	/// <typeparam name="T2">The second component type handed to the callback.</typeparam>
	/// <typeparam name="T3">The third component type handed to the callback.</typeparam>
	/// <typeparam name="T4">The fourth component type handed to the callback.</typeparam>
	/// <param name="query">The query that states which entities to visit.</param>
	/// <param name="callback">The callback each matching entity and its components are passed to.</param>
	public void Query<T1, T2, T3, T4>(in QueryDescription query, EntityCallback<T1, T2, T3, T4> callback) where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged
	{
		var b1 = GetOrCreateBuffer<T1>(ComponentType<T1>.Id);
		var b2 = GetOrCreateBuffer<T2>(ComponentType<T2>.Id);
		var b3 = GetOrCreateBuffer<T3>(ComponentType<T3>.Id);
		var b4 = GetOrCreateBuffer<T4>(ComponentType<T4>.Id);
		foreach (var entity in Query(query))
		{
			callback(entity, ref b1.Get(entity.Id), ref b2.Get(entity.Id), ref b3.Get(entity.Id), ref b4.Get(entity.Id));
		}
	}
}
