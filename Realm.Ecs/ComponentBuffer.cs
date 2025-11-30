using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Realm.Ecs;

/// <summary>
///     The storage of one component type: a contiguous array of the component indexed by entity identifier, either
///     allocated here as a pinned array or bound to memory another process owns. Writes go straight to that memory, so a
///     read and a write cost one index and never allocate.
/// </summary>
/// <typeparam name="T">The component type the buffer stores.</typeparam>
public unsafe class ComponentBuffer<T> : IComponentBuffer where T : unmanaged
{
	private T[]? _pinnedArray;
	private T* _pointer;
	private bool _isExternal;
	private int _capacity;

	/// <summary>The identifier of the component type this buffer stores.</summary>
	public int ComponentId { get; }

	/// <summary>Whether the buffer reads and writes memory owned by another process rather than its own pinned array.</summary>
	public bool IsExternal => _isExternal;

	/// <summary>How many elements the buffer can address.</summary>
	public int Capacity => _capacity;

	/// <summary>Allocates a pinned buffer of one element per entity, so a pointer into it never moves.</summary>
	/// <param name="capacity">How many elements to allocate.</param>
	public ComponentBuffer(int capacity = EcsWorld.MAX_ENTITIES)
	{
		_capacity = capacity;
		ComponentId = ComponentType<T>.Id;
		_pinnedArray = GC.AllocateArray<T>(capacity, pinned: true);
		_pointer = (T*)Unsafe.AsPointer(ref _pinnedArray[0]);
		_isExternal = false;
	}

	/// <summary>Binds the buffer to memory another process owns, taking its capacity from the length it is told.</summary>
	/// <param name="pointer">The address of the first element.</param>
	/// <param name="lengthInBytes">How many bytes the memory holds.</param>
	public void BindExternalMemory(IntPtr pointer, int lengthInBytes) => BindExternalMemory(pointer, lengthInBytes, -1);

	/// <summary>
	///     Binds the buffer to memory another process owns, carries the values already held into it, and shrinks the
	///     capacity when the memory is smaller than the buffer claims, so no write can leave the shared region.
	/// </summary>
	/// <param name="pointer">The address of the first element.</param>
	/// <param name="lengthInBytes">How many bytes the memory holds.</param>
	/// <param name="capacity">The element count to use, or -1 to keep the current one.</param>
	public void BindExternalMemory(IntPtr pointer, int lengthInBytes, int capacity = -1)
	{
		int oldCapacity = _capacity;
		T* oldPointer = _pointer;

		if (capacity > 0)
		{
			_capacity = capacity;
		}
		int requiredBytes = _capacity * sizeof(T);
		if (lengthInBytes < requiredBytes)
		{
			_capacity = lengthInBytes / sizeof(T);
			requiredBytes = _capacity * sizeof(T);
		}

		T* newPointer = (T*)pointer.ToPointer();
		if (oldPointer != null && newPointer != null && oldPointer != newPointer)
		{
			int copyCount = Math.Min(oldCapacity, _capacity);
			if (copyCount > 0)
			{
				new ReadOnlySpan<T>(oldPointer, copyCount).CopyTo(new Span<T>(newPointer, copyCount));
			}
		}

		_pinnedArray = null;
		_pointer = newPointer;
		_isExternal = true;
	}

	/// <summary>Reads one component by reference, so a caller can change it in place without a copy.</summary>
	/// <param name="entityId">The entity whose component is read.</param>
	/// <returns>The component stored for that entity.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public ref T Get(int entityId)
	{
		return ref _pointer[entityId];
	}

	/// <summary>Writes one component, replacing whatever the entity held.</summary>
	/// <param name="entityId">The entity whose component is written.</param>
	/// <param name="value">The component to store.</param>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void Set(int entityId, in T value)
	{
		_pointer[entityId] = value;
	}

	/// <summary>
	///     Runs after a component is cleared, which is where a component holding a handle frees what the handle named.
	///     A buffer without one clears to the default value and nothing else.
	/// </summary>
	public Action<int>? ClearHandler { get; set; }

	/// <summary>Clears one component back to its default value, after the clear handler ran.</summary>
	/// <param name="entityId">The entity whose component is cleared.</param>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void Clear(int entityId)
	{
		ClearHandler?.Invoke(entityId);
		_pointer[entityId] = default;
	}

	/// <summary>Views the whole buffer as a span, for the bulk operations that read or write every entity at once.</summary>
	/// <returns>A span over every element the buffer can address.</returns>
	public Span<T> AsSpan()
	{
		return new Span<T>(_pointer, _capacity);
	}
}
