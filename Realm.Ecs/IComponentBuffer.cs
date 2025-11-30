using System;

namespace Realm.Ecs;

/// <summary>
///     The part of a component buffer a caller that does not know the component type can use: which component it stores,
///     how to clear one, and how to point it at memory another process owns.
/// </summary>
public interface IComponentBuffer
{
	/// <summary>The identifier of the component type this buffer stores.</summary>
	int ComponentId { get; }

	/// <summary>Clears one component back to its default value.</summary>
	/// <param name="entityId">The entity whose component is cleared.</param>
	void Clear(int entityId);

	/// <summary>Points the buffer at memory another process owns, taking its capacity from the length it is told.</summary>
	/// <param name="pointer">The address of the first element.</param>
	/// <param name="lengthInBytes">How many bytes the memory holds.</param>
	void BindExternalMemory(IntPtr pointer, int lengthInBytes);

	/// <summary>Points the buffer at memory another process owns and states how many elements it addresses.</summary>
	/// <param name="pointer">The address of the first element.</param>
	/// <param name="lengthInBytes">How many bytes the memory holds.</param>
	/// <param name="capacity">The element count to use.</param>
	void BindExternalMemory(IntPtr pointer, int lengthInBytes, int capacity);
}
