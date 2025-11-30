using System.Collections.Generic;
using Realm.Shared.Network;

namespace Realm.Client.Services;

public class PendingUnitSpawnQueue
{
	private readonly Dictionary<int, UnitSnapshot> _pending = new();

	public int Count => _pending.Count;

	public bool Contains(int serverEntityId) => _pending.ContainsKey(serverEntityId);

	public void Clear() => _pending.Clear();

	public void Remove(int serverEntityId) => _pending.Remove(serverEntityId);

	public void Queue(UnitSnapshot snap)
	{
		if (snap.UnitId.Length == 0 && _pending.TryGetValue(snap.EntityId, out UnitSnapshot queued)) snap.UnitId = queued.UnitId;

		_pending[snap.EntityId] = snap;
	}

	public bool TryTakeAny(out UnitSnapshot snapshot)
	{
		snapshot = default;
		if (_pending.Count == 0) return false;

		int serverEntityId = 0;
		foreach (int candidate in _pending.Keys)
		{
			serverEntityId = candidate;
			break;
		}

		return _pending.Remove(serverEntityId, out snapshot);
	}
}
