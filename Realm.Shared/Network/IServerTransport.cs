using System;

namespace Realm.Shared.Network;

public interface IServerTransportSink
{
	void OnPeerConnected(int peerId);

	void OnFrameReceived(int peerId, NetworkFrameKind kind, ReadOnlySpan<byte> payload);

	void OnPeerDisconnected(int peerId, string reason);
}

public readonly record struct PeerLinkStatistics(int RoundTripMilliseconds, int JitterMilliseconds, float PacketLossPercent);

public interface IServerTransport : IDisposable
{
	int Port { get; }

	int RequestedPort { get; }

	bool IsListeningOnAnotherPort { get; }

	void Poll()
	{
	}

	bool TryGetPeerSteamId(int peerId, out ulong steamId)
	{
		steamId = 0;
		return false;
	}

	bool TryGetPeerPathType(int peerId, out string pathType)
	{
		pathType = string.Empty;
		return false;
	}

	bool TryStart(int maximumPeers, bool loopbackOnly, IServerTransportSink sink, out string failure);

	void Send(int peerId, NetworkFrameKind kind, byte[] payload, FrameDelivery delivery = FrameDelivery.Reliable);

	void Disconnect(int peerId);

	bool TryReadPeerLink(int peerId, out PeerLinkStatistics statistics);

	void Stop();
}
