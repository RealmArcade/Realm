using System;

namespace Realm.Shared.Network;

public interface IServerTransportSink
{
	void OnPeerConnected(int peerId);

	void OnFrameReceived(int peerId, NetworkFrameKind kind, ReadOnlySpan<byte> payload);

	void OnPeerDisconnected(int peerId, string reason);
}

public readonly record struct PeerLinkStatistics(int RoundTripMilliseconds, int JitterMilliseconds, float PacketLossPercent)
{
	public const float UnknownSteamQuality = -1f;

	public static bool TryReadSteamPacketLossPercent(float localQuality, float remoteQuality, out float packetLossPercent)
	{
		packetLossPercent = 0f;

		float quality = localQuality >= 0f ? localQuality : remoteQuality;
		if (quality < 0f) return false;

		packetLossPercent = Math.Clamp((1f - Math.Clamp(quality, 0f, 1f)) * 100f, 0f, 100f);
		return true;
	}
}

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
