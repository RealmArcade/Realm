using MemoryPack;

namespace Realm.Shared.Network;

public enum SnapshotRepairReason
{
	WireLoss,

	Silence
}

[MemoryPackable]
public partial struct SnapshotRepairRequest
{
	public int FirstSequence;

	public int Count;

	public SnapshotRepairReason Reason;
}
