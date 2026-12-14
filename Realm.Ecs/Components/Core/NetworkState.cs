using System.Runtime.InteropServices;
namespace Realm.Ecs.Components.Core
{
	/// <summary>
	///     Holds network synchronization, snapshot sequences, command sequencing, and latency tracking state.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public struct NetworkState
	{
		/// <summary>The identifier the next command this peer sends takes, counted up so no order reuses an id.</summary>
		public int NextCommandId;

		/// <summary>How long since this peer last sent its commands, so they go out on a steady cadence.</summary>
		public float CommandSendTimer;

		/// <summary>When this peer last received a snapshot, as the host's clock, which is what the lag estimate is measured from.</summary>
		public ulong LastSnapshotReceivedTime;

		/// <summary>The sequence of the snapshot this peer last applied, which refuses one that arrives late or twice.</summary>
		public int LastAppliedSnapshotSequence;

		/// <summary>The sequence of the last baseline this peer received, which a delta after it relies on.</summary>
		public int LastReceivedBaselineSeq;

		/// <summary>Whether the first baseline arrived, stored as a byte so the component stays blittable.</summary>
		public byte HasReceivedInitialBaselineByte;

		/// <summary>
		///     Whether the first baseline arrived. Until it has, the peer holds nothing to describe and draws no match.
		/// </summary>
		public bool HasReceivedInitialBaseline
		{
			get => HasReceivedInitialBaselineByte != 0;
			set => HasReceivedInitialBaselineByte = value ? (byte)1 : (byte)0;
		}

		/// <summary>The sequence number the next snapshot this peer sends carries.</summary>
		public int SnapshotSequence;

		/// <summary>This peer's own id in the match, which names it in every frame it sends.</summary>
		public int LocalPeerId;

		/// <summary>States the connection's position in the snapshot and command streams.</summary>
		/// <param name="nextCommandId">The identifier the next command takes.</param>
		/// <param name="commandSendTimer">How long since the peer last sent its commands.</param>
		/// <param name="lastSnapshotReceivedTime">When the peer last received a snapshot, as the host's clock.</param>
		/// <param name="lastAppliedSnapshotSequence">The sequence of the last snapshot applied.</param>
		/// <param name="lastReceivedBaselineSeq">The sequence of the last baseline received.</param>
		/// <param name="hasReceivedInitialBaseline">Whether the first baseline has arrived.</param>
		/// <param name="snapshotSequence">The sequence number the next snapshot carries.</param>
		/// <param name="localPeerId">This peer's own id in the match.</param>
		public NetworkState(
			int nextCommandId,
			float commandSendTimer,
			ulong lastSnapshotReceivedTime,
			int lastAppliedSnapshotSequence,
			int lastReceivedBaselineSeq,
			bool hasReceivedInitialBaseline,
			int snapshotSequence,
			int localPeerId)
		{
			NextCommandId = nextCommandId;
			CommandSendTimer = commandSendTimer;
			LastSnapshotReceivedTime = lastSnapshotReceivedTime;
			LastAppliedSnapshotSequence = lastAppliedSnapshotSequence;
			LastReceivedBaselineSeq = lastReceivedBaselineSeq;
			HasReceivedInitialBaselineByte = hasReceivedInitialBaseline ? (byte)1 : (byte)0;
			SnapshotSequence = snapshotSequence;
			LocalPeerId = localPeerId;
		}
	}
}