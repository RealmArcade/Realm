namespace Realm.Ecs;

/// <summary>
///     Resolves a cold payload handle in the ambient world's own store. Only one world is alive per process at a time,
///     so a component can name its payload without holding a world reference, and a second world constructed in the
///     same process never aliases or frees the first world's payloads. The world and the store resolved from it are
///     published together as one binding, because a reader that paired a new ambient world with a store cached beside
///     the previous one would resolve another world's handles.
/// </summary>
public static class ColdPayloadRegistry<T> where T : class
{
	private class StoreBinding
	{
		/// <summary>Pairs a world with the store its handles resolve in, so both are read and published together.</summary>
		/// <param name="world">The world the store belongs to, or null for the store used when no world is ambient.</param>
		/// <param name="store">The store that world hands out for this payload type.</param>
		public StoreBinding(EcsWorld? world, ColdPayloadStore<T> store)
		{
			World = world;
			Store = store;
		}

		/// <summary>The world the binding was resolved from, or null when no world was ambient.</summary>
		public EcsWorld? World { get; }

		/// <summary>The store that world holds for this payload type.</summary>
		public ColdPayloadStore<T> Store { get; }
	}

	private static StoreBinding? _cachedBinding;
	private static ColdPayloadStore<T>? _worldlessStore;

	private static ColdPayloadStore<T> Store
	{
		get
		{
			EcsWorld? ambient = EcsWorld.Ambient;
			StoreBinding? cached = Volatile.Read(ref _cachedBinding);
			if (cached != null && ReferenceEquals(cached.World, ambient)) return cached.Store;

			return Resolve(ambient);
		}
	}

	private static ColdPayloadStore<T> Resolve(EcsWorld? ambient)
	{
		if (ambient == null) return _worldlessStore ??= new ColdPayloadStore<T>();

		ColdPayloadStore<T> store = ambient.PayloadStores.GetOrCreateColdPayloadStore<T>();
		Volatile.Write(ref _cachedBinding, new StoreBinding(ambient, store));
		return store;
	}

	/// <summary>Stores a payload under a new handle in the ambient world's store.</summary>
	/// <param name="payload">The payload to store, or null for a handle that resolves to nothing.</param>
	/// <returns>The handle the payload is held under.</returns>
	public static int Register(T? payload) => Store.Register(payload);

	/// <summary>
	///     Stores a payload under a handle that is shared with every other payload of the same content, so two units that
	///     carry the same content cost one copy.
	/// </summary>
	/// <param name="payload">The payload to store.</param>
	/// <param name="contentKey">The content the payload carries, which decides what it can be shared with.</param>
	/// <returns>The handle the payload is held under.</returns>
	public static int Share(T? payload, string contentKey) => Store.Share(payload, contentKey);

	/// <summary>Reports whether a handle is held by more than one reference.</summary>
	/// <param name="handle">The handle to check.</param>
	/// <returns>Whether the handle is shared.</returns>
	public static bool IsShared(int handle) => Store.IsShared(handle);

	/// <summary>Reports how many references a handle carries.</summary>
	/// <param name="handle">The handle to check.</param>
	/// <returns>The reference count, or zero for a handle that holds nothing.</returns>
	public static int GetReferenceCount(int handle) => Store.GetReferenceCount(handle);

	/// <summary>Releases one reference to a handle, freeing the payload when it was the last.</summary>
	/// <param name="handle">The handle to release.</param>
	public static void Free(int handle) => Store.Free(handle);

	/// <summary>Reads the payload a handle names.</summary>
	/// <param name="handle">The handle to resolve.</param>
	/// <returns>The payload, or null for a handle that holds nothing.</returns>
	public static T? Get(int handle) => Store.Get(handle);

	/// <summary>Writes a payload into an existing handle, which is how an in-place change keeps the handles that name it.</summary>
	/// <param name="handle">The handle to write into.</param>
	/// <param name="payload">The payload to store.</param>
	public static void Set(int handle, T payload) => Store.Set(handle, payload);
}
