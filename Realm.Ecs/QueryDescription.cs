using System.Runtime.InteropServices;

namespace Realm.Ecs;

/// <summary>
/// Description of a query filter containing required and excluded component masks.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly struct QueryDescription
{
	/// <summary>The components an entity must carry to match.</summary>
	public readonly ComponentMask All;
	/// <summary>The components an entity must lack to match.</summary>
	public readonly ComponentMask None;

	/// <summary>Builds a filter from the masks it requires and the masks it excludes.</summary>
	/// <param name="all">The components an entity must carry.</param>
	/// <param name="none">The components an entity must lack.</param>
	public QueryDescription(ComponentMask all, ComponentMask none = default)
	{
		All = all;
		None = none;
	}

	/// <summary>Requires one more component.</summary>
	/// <typeparam name="T">The component an entity must carry.</typeparam>
	/// <returns>The filter that adds that requirement.</returns>
	public QueryDescription WithAll<T>() where T : unmanaged => new QueryDescription(All | ComponentMasks.Of<T>(), None);
	/// <summary>Requires two more components.</summary>
	/// <typeparam name="T1">The first component an entity must carry.</typeparam>
	/// <typeparam name="T2">The second component an entity must carry.</typeparam>
	/// <returns>The filter that adds those requirements.</returns>
	public QueryDescription WithAll<T1, T2>() where T1 : unmanaged where T2 : unmanaged => new QueryDescription(All | ComponentMasks.Of<T1, T2>(), None);
	/// <summary>Requires three more components.</summary>
	/// <typeparam name="T1">The first component an entity must carry.</typeparam>
	/// <typeparam name="T2">The second component an entity must carry.</typeparam>
	/// <typeparam name="T3">The third component an entity must carry.</typeparam>
	/// <returns>The filter that adds those requirements.</returns>
	public QueryDescription WithAll<T1, T2, T3>() where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged => new QueryDescription(All | ComponentMasks.Of<T1, T2, T3>(), None);
	/// <summary>Requires four more components.</summary>
	/// <typeparam name="T1">The first component an entity must carry.</typeparam>
	/// <typeparam name="T2">The second component an entity must carry.</typeparam>
	/// <typeparam name="T3">The third component an entity must carry.</typeparam>
	/// <typeparam name="T4">The fourth component an entity must carry.</typeparam>
	/// <returns>The filter that adds those requirements.</returns>
	public QueryDescription WithAll<T1, T2, T3, T4>() where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged => new QueryDescription(All | ComponentMasks.Of<T1, T2, T3, T4>(), None);

	/// <summary>Excludes one more component.</summary>
	/// <typeparam name="T">The component an entity must lack.</typeparam>
	/// <returns>The filter that adds that exclusion.</returns>
	public QueryDescription WithNone<T>() where T : unmanaged => new QueryDescription(All, None | ComponentMasks.Of<T>());
	/// <summary>Excludes two more components.</summary>
	/// <typeparam name="T1">The first component an entity must lack.</typeparam>
	/// <typeparam name="T2">The second component an entity must lack.</typeparam>
	/// <returns>The filter that adds those exclusions.</returns>
	public QueryDescription WithNone<T1, T2>() where T1 : unmanaged where T2 : unmanaged => new QueryDescription(All, None | ComponentMasks.Of<T1, T2>());
	/// <summary>Excludes three more components.</summary>
	/// <typeparam name="T1">The first component an entity must lack.</typeparam>
	/// <typeparam name="T2">The second component an entity must lack.</typeparam>
	/// <typeparam name="T3">The third component an entity must lack.</typeparam>
	/// <returns>The filter that adds those exclusions.</returns>
	public QueryDescription WithNone<T1, T2, T3>() where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged => new QueryDescription(All, None | ComponentMasks.Of<T1, T2, T3>());
	/// <summary>Excludes four more components.</summary>
	/// <typeparam name="T1">The first component an entity must lack.</typeparam>
	/// <typeparam name="T2">The second component an entity must lack.</typeparam>
	/// <typeparam name="T3">The third component an entity must lack.</typeparam>
	/// <typeparam name="T4">The fourth component an entity must lack.</typeparam>
	/// <returns>The filter that adds those exclusions.</returns>
	public QueryDescription WithNone<T1, T2, T3, T4>() where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged => new QueryDescription(All, None | ComponentMasks.Of<T1, T2, T3, T4>());
	/// <summary>Excludes five more components.</summary>
	/// <typeparam name="T1">The first component an entity must lack.</typeparam>
	/// <typeparam name="T2">The second component an entity must lack.</typeparam>
	/// <typeparam name="T3">The third component an entity must lack.</typeparam>
	/// <typeparam name="T4">The fourth component an entity must lack.</typeparam>
	/// <typeparam name="T5">The fifth component an entity must lack.</typeparam>
	/// <returns>The filter that adds those exclusions.</returns>
	public QueryDescription WithNone<T1, T2, T3, T4, T5>() where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged where T5 : unmanaged => new QueryDescription(All, None | ComponentMasks.Of<T1, T2, T3, T4>() | ComponentMasks.Of<T5>());
	/// <summary>Excludes six more components.</summary>
	/// <typeparam name="T1">The first component an entity must lack.</typeparam>
	/// <typeparam name="T2">The second component an entity must lack.</typeparam>
	/// <typeparam name="T3">The third component an entity must lack.</typeparam>
	/// <typeparam name="T4">The fourth component an entity must lack.</typeparam>
	/// <typeparam name="T5">The fifth component an entity must lack.</typeparam>
	/// <typeparam name="T6">The sixth component an entity must lack.</typeparam>
	/// <returns>The filter that adds those exclusions.</returns>
	public QueryDescription WithNone<T1, T2, T3, T4, T5, T6>() where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged where T5 : unmanaged where T6 : unmanaged => new QueryDescription(All, None | ComponentMasks.Of<T1, T2, T3, T4>() | ComponentMasks.Of<T5, T6>());
	/// <summary>Excludes seven more components.</summary>
	/// <typeparam name="T1">The first component an entity must lack.</typeparam>
	/// <typeparam name="T2">The second component an entity must lack.</typeparam>
	/// <typeparam name="T3">The third component an entity must lack.</typeparam>
	/// <typeparam name="T4">The fourth component an entity must lack.</typeparam>
	/// <typeparam name="T5">The fifth component an entity must lack.</typeparam>
	/// <typeparam name="T6">The sixth component an entity must lack.</typeparam>
	/// <typeparam name="T7">The seventh component an entity must lack.</typeparam>
	/// <returns>The filter that adds those exclusions.</returns>
	public QueryDescription WithNone<T1, T2, T3, T4, T5, T6, T7>() where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged where T5 : unmanaged where T6 : unmanaged where T7 : unmanaged => new QueryDescription(All, None | ComponentMasks.Of<T1, T2, T3, T4>() | ComponentMasks.Of<T5, T6, T7>());
	/// <summary>Excludes eight more components, which is the widest exclusion the filter offers in one call.</summary>
	/// <typeparam name="T1">The first component an entity must lack.</typeparam>
	/// <typeparam name="T2">The second component an entity must lack.</typeparam>
	/// <typeparam name="T3">The third component an entity must lack.</typeparam>
	/// <typeparam name="T4">The fourth component an entity must lack.</typeparam>
	/// <typeparam name="T5">The fifth component an entity must lack.</typeparam>
	/// <typeparam name="T6">The sixth component an entity must lack.</typeparam>
	/// <typeparam name="T7">The seventh component an entity must lack.</typeparam>
	/// <typeparam name="T8">The eighth component an entity must lack.</typeparam>
	/// <returns>The filter that adds those exclusions.</returns>
	public QueryDescription WithNone<T1, T2, T3, T4, T5, T6, T7, T8>() where T1 : unmanaged where T2 : unmanaged where T3 : unmanaged where T4 : unmanaged where T5 : unmanaged where T6 : unmanaged where T7 : unmanaged where T8 : unmanaged => new QueryDescription(All, None | ComponentMasks.Of<T1, T2, T3, T4>() | ComponentMasks.Of<T5, T6, T7>() | ComponentMasks.Of<T8>());

	/// <summary>Reads a mask as a filter that requires it, so a query can be written with one mask.</summary>
	/// <param name="mask">The components an entity must carry.</param>
	/// <returns>The filter over that mask.</returns>
	public static implicit operator QueryDescription(ComponentMask mask) => new QueryDescription(mask);
}
