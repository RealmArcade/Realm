namespace Realm.Ecs.Components.Terrain;

/// <summary>
///     Resolves a shroud grid handle in the ambient world's own store. Only one world is alive per process at a time,
///     so a component can name its grid without holding a world reference, and a second world constructed in the same
///     process never aliases or frees the first world's grids. The world and the store resolved from it are published
///     together as one binding, because a reader that paired a new ambient world with a store cached beside the
///     previous one would resolve another world's handles.
/// </summary>
public static class ShroudGridRegistry
{
	private class StoreBinding
	{
		/// <summary>Pairs a world with the store its handles resolve in, so both are read and published together.</summary>
		/// <param name="world">The world the store belongs to, or null for the store used when no world is ambient.</param>
		/// <param name="store">The store that world holds its shroud grids in.</param>
		public StoreBinding(EcsWorld? world, ShroudGridStore store)
		{
			World = world;
			Store = store;
		}

		/// <summary>The world the binding was resolved from, or null when no world was ambient.</summary>
		public EcsWorld? World { get; }

		/// <summary>The store that world holds its shroud grids in.</summary>
		public ShroudGridStore Store { get; }
	}

	private static StoreBinding? _cachedBinding;
	private static ShroudGridStore? _worldlessStore;

	private static ShroudGridStore Store
	{
		get
		{
			EcsWorld? ambient = EcsWorld.Ambient;
			StoreBinding? cached = Volatile.Read(ref _cachedBinding);
			if (cached != null && ReferenceEquals(cached.World, ambient)) return cached.Store;

			return Resolve(ambient);
		}
	}

	private static ShroudGridStore Resolve(EcsWorld? ambient)
	{
		if (ambient == null) return _worldlessStore ??= new ShroudGridStore();

		ShroudGridStore store = ambient.PayloadStores.ShroudGrids;
		Volatile.Write(ref _cachedBinding, new StoreBinding(ambient, store));
		return store;
	}

	/// <summary>Creates a shroud grid in the ambient world's store.</summary>
	/// <returns>The handle the grid is held under.</returns>
	public static int Create() => Store.Create();

	/// <summary>Reads the grid a handle names.</summary>
	/// <param name="handle">The handle to resolve.</param>
	/// <returns>The grid, or null for a handle that holds nothing.</returns>
	public static ShroudGridData? Get(int handle) => Store.Get(handle);

	/// <summary>Releases a handle, freeing the grid it named.</summary>
	/// <param name="handle">The handle to release.</param>
	public static void Release(int handle) => Store.Release(handle);
}
