using System.Runtime.CompilerServices;

namespace Realm.Ecs;

/// <summary>
///     Builds the component masks a query states. They are written as generic calls so a query names the component types
///     it wants rather than the numeric ids those types happen to have, and the compiler resolves each id once.
/// </summary>
public static class ComponentMasks
{
	/// <summary>The mask holding one component type.</summary>
	/// <typeparam name="T">The component type to include.</typeparam>
	/// <returns>A mask with that type's bit set.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static ComponentMask Of<T>() where T : unmanaged => ComponentMask.FromId(ComponentType<T>.Id);

	/// <summary>The mask holding two component types.</summary>
	/// <typeparam name="T1">The first component type to include.</typeparam>
	/// <typeparam name="T2">The second component type to include.</typeparam>
	/// <returns>A mask with both types' bits set.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static ComponentMask Of<T1, T2>() where T1 : unmanaged where T2 : unmanaged => Of<T1>() | Of<T2>();

	/// <summary>The mask holding three component types.</summary>
	/// <typeparam name="T1">The first component type to include.</typeparam>
	/// <typeparam name="T2">The second component type to include.</typeparam>
	/// <typeparam name="T3">The third component type to include.</typeparam>
	/// <returns>A mask with all three types' bits set.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static ComponentMask Of<T1, T2, T3>() where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged => Of<T1>() | Of<T2>() | Of<T3>();

	/// <summary>The mask holding four component types.</summary>
	/// <typeparam name="T1">The first component type to include.</typeparam>
	/// <typeparam name="T2">The second component type to include.</typeparam>
	/// <typeparam name="T3">The third component type to include.</typeparam>
	/// <typeparam name="T4">The fourth component type to include.</typeparam>
	/// <returns>A mask with all four types' bits set.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static ComponentMask Of<T1, T2, T3, T4>() where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged => Of<T1>() | Of<T2>() | Of<T3>() | Of<T4>();
}
