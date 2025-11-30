using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Realm.Ecs;

/// <summary>
/// Provides zero-allocation enumeration over entities matching an ECS query.
/// </summary>
public readonly ref struct QueryEnumerable
{
	private readonly EcsWorld _world;
	private readonly QueryDescription _query;

	/// <summary>Binds a world and a filter, which the loop over this value then walks.</summary>
	/// <param name="world">The world to enumerate.</param>
	/// <param name="query">The filter the entities must match.</param>
	public QueryEnumerable(EcsWorld world, QueryDescription query)
	{
		_world = world;
		_query = query;
	}

	/// <summary>The enumerator a foreach loop over this value uses, which allocates nothing.</summary>
	/// <returns>A fresh enumerator over the same world and filter.</returns>
	public QueryEnumerator GetEnumerator() => new QueryEnumerator(_world, _query);
}

/// <summary>
/// Enumerator yielding entities that match an ECS query chunk by chunk using bit manipulation.
/// </summary>
public ref struct QueryEnumerator
{
	private readonly EcsWorld _world;
	private readonly QueryDescription _query;
	private int _chunkIndex;
	private ulong _currentMatch;
	private Entity _current;

	/// <summary>Binds a world and a filter to one enumeration.</summary>
	/// <param name="world">The world to enumerate.</param>
	/// <param name="query">The filter the entities must match.</param>
	public QueryEnumerator(EcsWorld world, QueryDescription query)
	{
		_world = world;
		_query = query;
		_chunkIndex = 0;
		_currentMatch = 0;
		_current = Entity.Null;
	}

	/// <summary>Steps to the next matching entity, skipping the chunks that hold no match.</summary>
	/// <returns>Whether another matching entity was found.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public bool MoveNext()
	{
		while (_currentMatch == 0)
		{
			if (_chunkIndex >= EcsWorld.BITSET_CHUNKS) return false;
			_currentMatch = _world.GetMatchingChunk(_query, _chunkIndex);
			_chunkIndex++;
			if (_currentMatch == 0) continue;
		}

		int bit = BitOperations.TrailingZeroCount(_currentMatch);
		int entityId = ((_chunkIndex - 1) << 6) | bit;
		_currentMatch &= ~(1UL << bit);
		_current = new Entity(entityId);
		return true;
	}

	/// <summary>The matching entity the last step landed on.</summary>
	public readonly Entity Current => _current;
}
