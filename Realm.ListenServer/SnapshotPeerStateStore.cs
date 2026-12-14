using System;
using System.Threading;
using Realm.Shared.Network;

namespace Realm.ListenServer;

public class SnapshotPeerStateStore
{
	private readonly object _creationLock = new();

	private Dictionary<int, SnapshotPeerState> _statesByPeerId = new();

	public int Count => Volatile.Read(ref _statesByPeerId).Count;

	public SnapshotPeerState Get(int peerId)
	{
		Dictionary<int, SnapshotPeerState> published = Volatile.Read(ref _statesByPeerId);
		if (published.TryGetValue(peerId, out SnapshotPeerState? state)) return state;

		return Ensure(peerId);
	}

	public SnapshotPeerState Ensure(int peerId)
	{
		Dictionary<int, SnapshotPeerState> published = Volatile.Read(ref _statesByPeerId);
		if (published.TryGetValue(peerId, out SnapshotPeerState? existing)) return existing;

		lock (_creationLock)
		{
			published = Volatile.Read(ref _statesByPeerId);
			if (published.TryGetValue(peerId, out existing)) return existing;

			var state = new SnapshotPeerState();
			var expanded = new Dictionary<int, SnapshotPeerState>(published) { [peerId] = state };
			Volatile.Write(ref _statesByPeerId, expanded);
			return state;
		}
	}

	public void Forget(int peerId)
	{
		Dictionary<int, SnapshotPeerState> published = Volatile.Read(ref _statesByPeerId);
		if (!published.ContainsKey(peerId)) return;

		lock (_creationLock)
		{
			published = Volatile.Read(ref _statesByPeerId);
			if (!published.ContainsKey(peerId)) return;

			var reduced = new Dictionary<int, SnapshotPeerState>(published);
			reduced.Remove(peerId);
			Volatile.Write(ref _statesByPeerId, reduced);
		}
	}
}

public class SnapshotPeerState
{
	private int _describingThreadId;

	public void EnterDescription()
	{
		int current = Environment.CurrentManagedThreadId;
		int owner = Interlocked.CompareExchange(ref _describingThreadId, current, 0);
		if (owner == 0 || owner == current) return;

		throw new InvalidOperationException($"this peer is already being described by thread {owner}; thread {current} cannot describe it at the same time");
	}

	public void ExitDescription() => Volatile.Write(ref _describingThreadId, 0);

	public Dictionary<(byte Scope, int Key, int TypeId), byte[]> SentComponents { get; } = new();

	public Dictionary<int, UnitDescriptionState> SentUnits { get; } = new();

	public HashSet<int> DescribedEntityIds { get; } = new();

	public Dictionary<int, ulong> UnseenUnitComponents { get; } = new();

	public int LastBaselineSequence { get; set; } = -1;

	public int StringTableCursor { get; set; }

	public HashSet<int> SentContentIds { get; } = new();

	public List<PendingComponentRemoval> PendingRemovals { get; } = new();

	public uint SentLootSignature { get; set; }

	public bool HasSentLoot { get; set; }

	public void ResetForDescription()
	{
		SentComponents.Clear();
		SentUnits.Clear();
		DescribedEntityIds.Clear();
		UnseenUnitComponents.Clear();
		HasSentLoot = false;

		SentContentIds.Clear();
	}
}

public readonly record struct PendingComponentRemoval(byte Scope, int Key, int TypeId, int DescribedAtSequence);

public class UnitDescriptionState
{
	public UnitDescriptionState(int codecCount)
	{
		SentPayloads = new byte[]?[codecCount];
	}

	public UnitSnapshot SentRecord;

	public string? ToldDefinition;

	public ulong ToldCodecMask;

	public byte[]?[] SentPayloads;

	public void ForgetToldPayloadBytes()
	{
		Array.Clear(SentPayloads, 0, SentPayloads.Length);
	}
}
