using System;
using System.Collections.Generic;
using Realm.Ecs.Components.Terrain;

namespace Realm.Ecs;

/// <summary>
///     The payloads a world keeps outside its component arrays, addressed by handle. The simulation thread is the only
///     writer, because handles are allocated, shared and released as entities and components come and go. Readers are not
///     confined to it - a publish lane resolving the payload behind a component handle reads here too - so a write
///     publishes a new immutable view of the table and a read takes one volatile read of it, instead of every reader
///     taking the writer's lock.
/// </summary>
public class ColdPayloadStore<T> where T : class
{
	private readonly object _writeLock = new object();
	private readonly Stack<int> _freeHandles = new Stack<int>();
	private readonly Dictionary<string, int> _handlesByContentKey = new Dictionary<string, int>(StringComparer.Ordinal);
	private readonly Dictionary<int, string> _contentKeyByHandle = new Dictionary<int, string>();
	private readonly Dictionary<int, int> _referenceCounts = new Dictionary<int, int>();

	private T?[] _published = new T?[1];
	private int _nextHandle = 1;

	/// <summary>Stores a payload and answers the handle that points at it, so a component carries an integer.</summary>
	/// <param name="payload">The payload to store.</param>
	/// <returns>The handle, or zero when there was nothing to store.</returns>
	public int Register(T? payload)
	{
		if (payload == null) return 0;

		lock (_writeLock)
		{
			return Allocate(payload);
		}
	}

	/// <summary>
	///     Stores a payload under a content key, so two components whose content is the same point at one payload and one copy
	///     is released only after the last of them lets go.
	/// </summary>
	/// <param name="payload">The payload to store.</param>
	/// <param name="contentKey">The key that identifies the content, or empty for a payload nobody shares.</param>
	/// <returns>The handle, or zero when there was nothing to store.</returns>
	public int Share(T? payload, string contentKey)
	{
		if (payload == null) return 0;
		if (string.IsNullOrEmpty(contentKey)) return Register(payload);

		lock (_writeLock)
		{
			if (_handlesByContentKey.TryGetValue(contentKey, out int existingHandle))
			{
				_referenceCounts[existingHandle] = (_referenceCounts.TryGetValue(existingHandle, out int count) ? count : 1) + 1;
				return existingHandle;
			}

			int handle = Allocate(payload);
			_handlesByContentKey[contentKey] = handle;
			_contentKeyByHandle[handle] = contentKey;
			_referenceCounts[handle] = 1;
			return handle;
		}
	}

	/// <summary>
	///     Reports whether a handle is shared between payloads. Unlike <see cref="Get" /> this is answered from the
	///     writer's own bookkeeping, so it waits for the simulation thread; it exists for diagnostics and for the payload
	///     verifier, and no description lane calls it.
	/// </summary>
	public bool IsShared(int handle)
	{
		if (handle <= 0) return false;
		lock (_writeLock)
		{
			return _referenceCounts.ContainsKey(handle);
		}
	}

	/// <summary>
	///     Reports how many payloads share a handle. Read from the writer's bookkeeping for the same reason as
	///     <see cref="IsShared" />: a lane that called it would wait behind the simulation thread.
	/// </summary>
	public int GetReferenceCount(int handle)
	{
		if (handle <= 0) return 0;
		lock (_writeLock)
		{
			return _referenceCounts.TryGetValue(handle, out int count) ? count : 0;
		}
	}

	/// <summary>
	///     Drops one reference to a handle and frees the payload when it was the last, so a payload stays readable while any
	///     component still carries its handle.
	/// </summary>
	/// <param name="handle">The handle to release.</param>
	public void Free(int handle)
	{
		if (handle <= 0) return;
		lock (_writeLock)
		{
			if (_referenceCounts.TryGetValue(handle, out int count))
			{
				if (count > 1)
				{
					_referenceCounts[handle] = count - 1;
					return;
				}

				_referenceCounts.Remove(handle);
				if (_contentKeyByHandle.TryGetValue(handle, out string? contentKey))
				{
					_contentKeyByHandle.Remove(handle);
					_handlesByContentKey.Remove(contentKey);
				}
			}

			T?[] published = Volatile.Read(ref _published);
			if ((uint)handle >= (uint)published.Length || published[handle] == null) return;

			Publish(handle, null);
			_freeHandles.Push(handle);
		}
	}

	/// <summary>Reads the payload behind a handle without taking the writer's lock, or null when the handle holds nothing.</summary>
	/// <param name="handle">The handle to resolve.</param>
	/// <returns>The payload, or null.</returns>
	public T? Get(int handle)
	{
		if (handle <= 0) return null;

		T?[] published = Volatile.Read(ref _published);
		return (uint)handle < (uint)published.Length ? published[handle] : null;
	}

	/// <summary>
	///     Replaces the payload behind a handle, which publishes a new table so a reader that already resolved the handle keeps
	///     the payload it read and no reader waits for the writer.
	/// </summary>
	/// <param name="handle">The handle to write.</param>
	/// <param name="payload">The payload to store.</param>
	public void Set(int handle, T payload)
	{
		if (handle <= 0) return;
		lock (_writeLock)
		{
			Publish(handle, payload);
		}
	}

	/// <summary>Frees every payload and forgets every content key, which the world runs when it is disposed.</summary>
	public void Reset()
	{
		lock (_writeLock)
		{
			Volatile.Write(ref _published, new T?[1]);
			_nextHandle = 1;
			_freeHandles.Clear();
			_handlesByContentKey.Clear();
			_contentKeyByHandle.Clear();
			_referenceCounts.Clear();
		}
	}

	private int Allocate(T payload)
	{
		int handle = _freeHandles.Count > 0 ? _freeHandles.Pop() : _nextHandle++;
		Publish(handle, payload);
		return handle;
	}

	private void Publish(int handle, T? payload)
	{
		T?[] current = Volatile.Read(ref _published);
		T?[] next;
		if (handle >= current.Length)
		{
			next = new T?[Math.Max(handle + 1, current.Length * 2)];
			Array.Copy(current, next, current.Length);
		}
		else
		{
			next = (T?[])current.Clone();
		}

		next[handle] = payload;
		Volatile.Write(ref _published, next);
	}
}

/// <summary>
///     The shroud grids a world owns, addressed by handle. The simulation thread is the only writer, and the grid behind
///     a handle is created and released with the entity that carries it, so the store needs no coordination of its own.
/// </summary>
public class ShroudGridStore
{
	private readonly List<ShroudGridData?> _store = new List<ShroudGridData?> { null };
	private readonly Queue<int> _freeHandles = new Queue<int>();

	/// <summary>Creates a grid and answers its handle, reusing a released handle before it grows the store.</summary>
	/// <returns>The handle that now holds a fresh grid.</returns>
	public int Create()
	{
		var grid = new ShroudGridData();

		if (_freeHandles.Count > 0)
		{
			int reusedHandle = _freeHandles.Dequeue();
			_store[reusedHandle] = grid;
			return reusedHandle;
		}

		int handle = _store.Count;
		_store.Add(grid);
		return handle;
	}

	/// <summary>Reads the grid behind a handle, or null when the handle holds no grid.</summary>
	/// <param name="handle">The handle to resolve.</param>
	/// <returns>The grid, or null.</returns>
	public ShroudGridData? Get(int handle)
	{
		if (handle <= 0 || handle >= _store.Count) return null;
		return _store[handle];
	}

	/// <summary>Releases the grid behind a handle and returns the handle to the free list, so the grid's memory is freed.</summary>
	/// <param name="handle">The handle to release.</param>
	public void Release(int handle)
	{
		if (handle <= 0 || handle >= _store.Count) return;

		ShroudGridData? grid = _store[handle];
		if (grid == null) return;

		grid.Release();
		_store[handle] = null;
		_freeHandles.Enqueue(handle);
	}

	/// <summary>Releases every grid the store holds, which the world runs when it is disposed.</summary>
	public void Reset()
	{
		for (int handle = 1; handle < _store.Count; handle++)
		{
			ShroudGridData? grid = _store[handle];
			if (grid == null) continue;
			grid.Release();
			_store[handle] = null;
		}

		_store.RemoveRange(1, _store.Count - 1);
		_freeHandles.Clear();
	}
}

/// <summary>
///     The set of payload stores one world owns. Constructing a store for a type is the only thing that happens lazily,
///     and it happens on the thread that resolved the handle, so the type map takes a lock; the stores it hands out are
///     then read without one.
/// </summary>
public class WorldPayloadStores
{
	private readonly Dictionary<Type, object> _coldPayloadStoresByType = new Dictionary<Type, object>();
	private readonly List<Action> _resetActions = new List<Action>();
	private readonly object _lock = new object();

	/// <summary>The shroud grids this world owns, which the world entity points at through its shroud state.</summary>
	public ShroudGridStore ShroudGrids { get; }

	/// <summary>Creates the stores a world owns, with the shroud grid store ready for the first grid.</summary>
	public WorldPayloadStores()
	{
		ShroudGrids = new ShroudGridStore();
		_resetActions.Add(ShroudGrids.Reset);
	}

	/// <summary>
	///     Returns the store for one payload type, creating it the first time that type is used, so a world only holds the stores
	///     the components it actually has ask for.
	/// </summary>
	/// <typeparam name="T">The payload type.</typeparam>
	/// <returns>The store for that payload type.</returns>
	public ColdPayloadStore<T> GetOrCreateColdPayloadStore<T>() where T : class
	{
		lock (_lock)
		{
			if (_coldPayloadStoresByType.TryGetValue(typeof(T), out object? existing))
			{
				return (ColdPayloadStore<T>)existing;
			}

			var store = new ColdPayloadStore<T>();
			_coldPayloadStoresByType[typeof(T)] = store;
			_resetActions.Add(store.Reset);
			return store;
		}
	}

	/// <summary>Clears every store, so no payload or grid of the disposed world stays reachable.</summary>
	public void Reset()
	{
		Action[] actions;
		lock (_lock)
		{
			actions = _resetActions.ToArray();
		}

		for (int index = 0; index < actions.Length; index++)
		{
			actions[index]();
		}
	}
}
