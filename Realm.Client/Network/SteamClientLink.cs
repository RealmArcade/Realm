using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;
using Realm.Client.Services;
using Realm.Shared.Network;
using Steamworks;

namespace Realm.Client.Network;

public class SteamClientLink : IDisposable
{
	private const int MaximumMessagesPerPoll = 64;

	private const int LinkQualitySamples = 16;

	private readonly Queue<int> _recentRoundTrips = new(LinkQualitySamples);

	private readonly Callback<SteamNetConnectionStatusChangedCallback_t> _connectionStatusCallback;

	private byte[] _payloadBuffer = new byte[64 * 1024];

	private readonly IntPtr[] _messagePointers = new IntPtr[MaximumMessagesPerPoll];

	private HSteamNetConnection _connection = HSteamNetConnection.Invalid;

	private ESteamNetworkingConnectionState _state = ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_None;

	private bool _disposed;

	private bool _reportedConnected;

	private ulong _hostSteamId;

	public event Action? Connected;

	public event Action<NetworkFrameKind, byte[]>? FrameArrived;

	public event Action<string>? Closed;

	public SteamClientLink()
	{
		_connectionStatusCallback = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(OnConnectionStatusChanged);
	}

	public bool IsConnected => _state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected;

	public bool IsConnecting => _state is ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting
		or ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_FindingRoute;

	public bool Connect(ulong hostSteamId, out string failure)
	{
		failure = string.Empty;

		if (_disposed)
		{
			failure = "the Steam connection has already been closed";
			return false;
		}

		if (!GameContext.Steam.IsAvailable)
		{
			failure = GameContext.Steam.UnavailableExplanation;
			return false;
		}

		if (hostSteamId == 0)
		{
			failure = "this lobby names no host Steam identity";
			return false;
		}

		if (GameContext.Steam.SteamId != 0 && GameContext.Steam.SteamId == hostSteamId)
		{
			failure = "this screen is the host, so its own seat uses the loopback connection";
			return false;
		}

		try
		{
			var identity = new SteamNetworkingIdentity();
			identity.SetSteamID64(hostSteamId);

			ApplyConnectionDefaults();

			_connection = SteamNetworkingSockets.ConnectP2P(ref identity, 0, 0, Array.Empty<SteamNetworkingConfigValue_t>());
			if (_connection == HSteamNetConnection.Invalid)
			{
				failure = "Steam could not start a connection to the host";
				return false;
			}
		}
		catch (Exception exception)
		{
			failure = $"Steam could not reach the host: {exception.Message}";
			return false;
		}

		_hostSteamId = hostSteamId;
		_state = ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting;
		GameLog.LogToConsole($"[SteamNetwork] connecting to host {hostSteamId}");
		return true;
	}

	private void ApplyConnectionDefaults()
	{
		ApplyConnectionDefault(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SendRateMin, LobbyLimits.ConnectionSendRateMinimumBytesPerSecond);
		ApplyConnectionDefault(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SendRateMax, LobbyLimits.ConnectionSendRateMaximumBytesPerSecond);
		ApplyConnectionDefault(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_RecvBufferSize, LobbyLimits.ConnectionReceiveBufferBytes);
	}

	private static void ApplyConnectionDefault(ESteamNetworkingConfigValue value, int bytes)
	{
		ESteamNetworkingConfigDataType dataType;
		try
		{
			SteamNetworkingUtils.GetConfigValueInfo(value, out dataType, out _);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamNetwork] Steam would not say what type {value} holds, so it is left at Steam's own value: {exception.Message}");
			return;
		}

		bool isInt32 = dataType == ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32;
		bool isFloat = dataType == ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Float;
		if (!isInt32 && !isFloat)
		{
			GameLog.LogError($"[SteamNetwork] Steam states {value} as {dataType}, which this screen cannot state, so it is left at Steam's own value");
			return;
		}

		IntPtr stated = Marshal.AllocHGlobal(sizeof(int));
		try
		{
			if (isInt32) Marshal.WriteInt32(stated, 0, bytes);
			else Marshal.StructureToPtr((float)bytes, stated, false);

			bool applied = SteamNetworkingUtils.SetConfigValue(value, ESteamNetworkingConfigScope.k_ESteamNetworkingConfig_Global, IntPtr.Zero, dataType, stated);
			if (!applied) GameLog.LogError($"[SteamNetwork] Steam refused to state {value} as {bytes}, so the connection keeps its own value");
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamNetwork] {value} could not be stated for this screen's connection: {exception.Message}");
		}
		finally
		{
			Marshal.FreeHGlobal(stated);
		}
	}

	public void Poll()
	{
		if (_disposed || _connection == HSteamNetConnection.Invalid) return;

		if (!IsConnected && !IsConnecting) return;

		DrainConnectionState();

		if (IsConnected && !_reportedConnected)
		{
			_reportedConnected = true;
			Connected?.Invoke();
		}

		if (!IsConnected) return;

		int received;

		try
		{
			received = SteamNetworkingSockets.ReceiveMessagesOnConnection(_connection, _messagePointers, MaximumMessagesPerPoll);
		}
		catch (Exception exception)
		{
			Close($"Steam could not read the host's messages: {exception.Message}");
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

				if (!SteamFrameCodec.TryRead(new ReadOnlySpan<byte>(_payloadBuffer, 0, size), out NetworkFrameKind kind, out ReadOnlySpan<byte> payload)) continue;

				FrameArrived?.Invoke(kind, payload.ToArray());
			}
			catch (Exception exception)
			{
				GameLog.LogError($"[SteamNetwork] a frame from the host could not be read: {exception.Message}");
			}
			finally
			{
				SteamNetworkingMessage_t.Release(pointer);
			}
		}
	}

	private void DrainConnectionState()
	{
		try
		{
			if (SteamNetworkingSockets.GetConnectionInfo(_connection, out SteamNetConnectionInfo_t info)) _state = info.m_eState;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamNetwork] the connection state could not be read: {exception.Message}");
		}
	}

	private void OnConnectionStatusChanged(SteamNetConnectionStatusChangedCallback_t status)
	{
		if (_connection == HSteamNetConnection.Invalid) return;
		if (status.m_hConn.m_HSteamNetConnection != _connection.m_HSteamNetConnection) return;

		_state = status.m_info.m_eState;

		switch (_state)
		{
			case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected:
				if (_reportedConnected) return;
				_reportedConnected = true;
				GameLog.LogToConsole($"[SteamNetwork] connected to host {_hostSteamId} over {(status.m_info.m_idPOPRelay.m_SteamNetworkingPOPID != 0 ? "Steam relay" : "Steam direct")}");
				Connected?.Invoke();
				break;

			case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer:
			case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
				string reason = string.IsNullOrWhiteSpace(status.m_info.m_szEndDebug)
					? (_state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer
						? "The host closed the lobby."
						: "Steam could not keep the connection to the host.")
					: status.m_info.m_szEndDebug;
				Close(reason);
				break;
		}
	}

	public void Send(NetworkFrameKind kind, byte[] payload, bool unreliable)
	{
		if (!IsConnected) return;

		byte[] frame = payload ?? Array.Empty<byte>();
		byte[] buffer = new byte[SteamFrameCodec.HeaderBytes + frame.Length];
		int written = SteamFrameCodec.TryWrite(buffer, kind, frame);
		if (written <= 0) return;

		int flags = unreliable
			? Constants.k_nSteamNetworkingSend_UnreliableNoDelay
			: Constants.k_nSteamNetworkingSend_Reliable;

		try
		{
			GCHandle pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
			try
			{
				EResult result = SteamNetworkingSockets.SendMessageToConnection(_connection, pinned.AddrOfPinnedObject(), (uint)written, flags, out _);
				if (result != EResult.k_EResultOK) GameLog.LogError($"[SteamNetwork] a {written}-byte {kind} frame could not be sent to the host: {result}");
			}
			finally
			{
				pinned.Free();
			}
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamNetwork] a frame could not be sent to the host: {exception.Message}");
		}
	}

	public bool TryReadLink(out PeerLinkStatistics statistics)
	{
		statistics = default;
		if (!IsConnected) return false;			try
			{
				var status = new SteamNetConnectionRealTimeStatus_t();
				var lanes = new SteamNetConnectionRealTimeLaneStatus_t();
				EResult result = SteamNetworkingSockets.GetConnectionRealTimeStatus(_connection, ref status, 0, ref lanes);
				if (result != EResult.k_EResultOK) return false;

			int roundTrip = Math.Clamp(status.m_nPing, 0, int.MaxValue);
			if (_recentRoundTrips.Count == LinkQualitySamples) _recentRoundTrips.Dequeue();
			_recentRoundTrips.Enqueue(roundTrip);

			double mean = 0;
			foreach (int sample in _recentRoundTrips) mean += sample;
			mean /= _recentRoundTrips.Count;

			double variance = 0;
			foreach (int sample in _recentRoundTrips) variance += (sample - mean) * (sample - mean);
			variance /= _recentRoundTrips.Count;

			if (!PeerLinkStatistics.TryReadSteamPacketLossPercent(status.m_flConnectionQualityLocal, status.m_flConnectionQualityRemote, out float packetLossPercent)) return false;

			statistics = new PeerLinkStatistics(roundTrip, (int)Math.Round(Math.Sqrt(variance)), packetLossPercent);
			return true;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamNetwork] the connection's quality could not be read: {exception.Message}");
			return false;
		}
	}

	public void Close(string reason)
	{
		if (_disposed) return;

		HSteamNetConnection connection = _connection;
		_connection = HSteamNetConnection.Invalid;
		_state = ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_None;

		if (connection != HSteamNetConnection.Invalid && GameContext.Steam.IsAvailable)
		{
			try
			{
				SteamNetworkingSockets.CloseConnection(connection, 0, "realm closed the connection", false);
			}
			catch (Exception exception)
			{
				GameLog.LogError($"[SteamNetwork] the connection could not be closed: {exception.Message}");
			}
		}

		Closed?.Invoke(reason);
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;

		Close("the connection was given up");
		if (GameContext.Steam.IsAvailable) _connectionStatusCallback.Dispose();
	}
}
