using System;
using System.Runtime.InteropServices;
using Steamworks;

namespace Realm.Client.Services;

public class SteamP2PMessages : IDisposable
{
	private const int MaximumMessagesPerPoll = 64;

	private const int ReliableSendFlags = Constants.k_nSteamNetworkingSend_Reliable;

	private const int UnreliableSendFlags = Constants.k_nSteamNetworkingSend_UnreliableNoDelay;

	private readonly int _channel;

	private readonly Callback<SteamNetworkingMessagesSessionRequest_t> _sessionRequestCallback;

	private readonly IntPtr[] _messagePointers = new IntPtr[MaximumMessagesPerPoll];

	private byte[] _payloadBuffer = new byte[64 * 1024];

	private bool _disposed;

	public SteamP2PMessages(int channel, bool acceptSessions)
	{
		_channel = channel;
		AcceptSessions = acceptSessions;
		_sessionRequestCallback = Callback<SteamNetworkingMessagesSessionRequest_t>.Create(OnSessionRequest);
	}

	public bool AcceptSessions { get; set; }

	public void Send(ulong steamId, byte[] data, int offset, int count, bool reliable)
	{
		if (_disposed || steamId == 0 || data == null || count <= 0) return;
		if (!GameContext.Steam.IsAvailable) return;

		try
		{
			var identity = new SteamNetworkingIdentity();
			identity.SetSteamID64(steamId);

			GCHandle pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
			try
			{
				IntPtr address = IntPtr.Add(pinned.AddrOfPinnedObject(), offset);
				int flags = reliable ? ReliableSendFlags : UnreliableSendFlags;
				EResult result = SteamNetworkingMessages.SendMessageToUser(ref identity, address, (uint)count, flags, _channel);
				if (result != EResult.k_EResultOK && result != EResult.k_EResultIgnored)
				{
					GameLog.LogError($"[SteamNetwork] a {count}-byte message could not be sent to {steamId}: {result}");
				}
			}
			finally
			{
				pinned.Free();
			}
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamNetwork] a message could not be sent to {steamId}: {exception.Message}");
		}
	}

	public void Poll(Action<ulong, byte[]> onMessage)
	{
		if (_disposed || onMessage == null) return;
		if (!GameContext.Steam.IsAvailable) return;

		int received;
		try
		{
			received = SteamNetworkingMessages.ReceiveMessagesOnChannel(_channel, _messagePointers, _messagePointers.Length);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamNetwork] messages on channel {_channel} could not be read: {exception.Message}");
			return;
		}

		for (int index = 0; index < received; index++)
		{
			IntPtr pointer = _messagePointers[index];
			try
			{
				SteamNetworkingMessage_t message = SteamNetworkingMessage_t.FromIntPtr(pointer);
				int size = message.m_cbSize;
				if (size <= 0) continue;

				if (_payloadBuffer.Length < size) _payloadBuffer = new byte[size];
				Marshal.Copy(message.m_pData, _payloadBuffer, 0, size);

				byte[] payload = new byte[size];
				Buffer.BlockCopy(_payloadBuffer, 0, payload, 0, size);

				ulong senderId = message.m_identityPeer.GetSteamID64();
				if (senderId == 0) continue;

				onMessage(senderId, payload);
			}
			catch (Exception exception)
			{
				GameLog.LogError($"[SteamNetwork] a message on channel {_channel} could not be read: {exception.Message}");
			}
			finally
			{
				SteamNetworkingMessage_t.Release(pointer);
			}
		}
	}

	private void OnSessionRequest(SteamNetworkingMessagesSessionRequest_t request)
	{
		if (_disposed || !AcceptSessions) return;

		try
		{
			SteamNetworkingIdentity identity = request.m_identityRemote;
			ulong remoteId = identity.GetSteamID64();
			if (remoteId == 0) return;

			SteamNetworkingMessages.AcceptSessionWithUser(ref identity);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamNetwork] a session request on channel {_channel} could not be accepted: {exception.Message}");
		}
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		AcceptSessions = false;

		try
		{
			_sessionRequestCallback.Dispose();
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamNetwork] a session callback could not be released: {exception.Message}");
		}
	}
}
