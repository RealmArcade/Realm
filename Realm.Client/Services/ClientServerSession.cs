using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Godot;
using MemoryPack;
using Realm.Client.Network;
using Realm.Client.Testing;
using Realm.Ecs.Replication;
using Realm.Shared;
using Realm.Shared.Diagnostics;
using Realm.Shared.Maps;
using Realm.Shared.Network;
using Realm.Shared.Simulation;

namespace Realm.Client.Services;

public record ServerMatchStart(string MapFolderPath, string MapName, int Seed, string LogDirectory, string DataFolderPath, string Language, bool Cheats = false, bool OpenToOthers = false, bool WasmDebug = false, IReadOnlyList<MatchRosterSeat>? Roster = null, string? AuthorityRecordDirectory = null, bool LoopbackOnly = false, Realm.Ecs.MatchShroudMode ShroudMode = Realm.Ecs.MatchShroudMode.FromMap, LobbySettingSet? Settings = null);

public record ServerLobbyStart(string MapFolderPath, string MapName, int MaxPlayers, string LogDirectory, string DataFolderPath, string Language, bool WasmDebug = false, bool Cheats = false, bool LoopbackOnly = false, string JoinCode = "");

public readonly record struct MatchStartResult(bool Started, string Failure, string LogPath, string ConsoleLogPath)
{
	public static MatchStartResult Success(string logPath, string consoleLogPath) => new(true, string.Empty, logPath, consoleLogPath);

	public static MatchStartResult Failed(string failure, string logPath) => new(false, failure, logPath, logPath.Length == 0 ? string.Empty : ServerConsoleCapture.ResolvePath(logPath));
}

public class ClientServerSession : IDisposable
{
	private readonly ClientNetworkChannel _channel;

	private readonly SnapshotReassembler _snapshotReassembler = new();

	private readonly SnapshotDecompressor _snapshotDecompressor = new();

	private byte[] _snapshotBuffer = new byte[SnapshotWireFormat.FrameHeaderBytes];

	private readonly SessionFrameQueue _frames = new();

	private readonly struct QueuedFrame
	{
		public QueuedFrame(NetworkFrameKind kind, byte[] payload, ulong arrivalMilliseconds)
		{
			Kind = kind;
			Payload = payload;
			ArrivalMilliseconds = arrivalMilliseconds;
		}

		public NetworkFrameKind Kind { get; }
		public byte[] Payload { get; }

		public ulong ArrivalMilliseconds { get; }
	}

	private bool _local;
	private int _localPort;
	private string _localWireTableHash = string.Empty;

	private string _language = string.Empty;
	private string _token = string.Empty;

	private string _adminToken = string.Empty;

	private string _playerName = string.Empty;



	private ulong _steamId;

	private string _mapHash = string.Empty;
	private bool _helloSent;
	private bool _started;

	private string _challenge = string.Empty;
	private bool _joined;
	private int _joinedPort;
	private int _joinedLocalPort;
	private string _address = string.Empty;
	private int _port;
	private bool _connectedBefore;
	private int _reconnectAttempts;
	private long _lastReconnectAttemptMilliseconds;
	private long _reconnectStartedMilliseconds;
	private bool _disposed;

	public string? TerminationReport { get; private set; }

	private const int ReconnectIntervalMilliseconds = 1500;
	private const int MaximumReconnectAttempts = 240;

	private const int ReconnectWindowMilliseconds = 15_000;

	private const int DebugHoldStartMilliseconds = 500;

	private const int HeldReconnectIntervalMilliseconds = 2000;

	private long _lastAuthorityFrameMilliseconds;
	private long _lastHeldReconnectAttemptMilliseconds;
	private bool _longSilenceAllowed;

	private const int MaximumSnapshotsAppliedPerPump = 3;

	public bool IsRunning => TerminationReport == null && (_local ? GameContext.LocalAuthority.IsRunning : _joined);

	public bool IsDebugSession { get; private set; }

	public bool IsAuthorityHeldForDebug { get; private set; }

	public int LocalPeerId { get; private set; }

	public int LocalPlayerSlot { get; private set; } = -1;

	public bool IsAdmin { get; private set; }

	public bool InLobby { get; private set; }

	public int LocalTeam { get; private set; }

	public string LogPath { get; private set; } = string.Empty;

	public string ConsoleLogPath { get; private set; } = string.Empty;

	public int Port => _local ? _localPort : _joinedPort;

	public int AuthorityProcessId => _local ? GameContext.LocalAuthority.ProcessId : 0;

	public bool IsLocalAuthority => _local;

	public bool ConnectedOverLoopback => System.Net.IPAddress.TryParse(_address, out System.Net.IPAddress? connectedAddress) && System.Net.IPAddress.IsLoopback(connectedAddress);

	public string WireTableHash => _local ? _localWireTableHash : string.Empty;

	public string MapHash => _mapHash;

	public ulong SteamLobbyId { get; set; }

	public event Action<PeerRosterAssignment>? Seated;

	public event Action<WorldSnapshot>? SnapshotReceived;

	public event Action<PresentationMessage>? PresentationReceived;

	public event Action<NavMeshObstacleVolumes>? NavMeshObstaclesReceived;

	public NavMeshObstacleVolumes? LatestNavMeshObstacles { get; private set; }

	public event Action<MatchPauseState>? PauseStateReceived;

	public event Action<MatchPauseAllowance>? PauseAllowanceReceived;

	public MatchPauseState? LatestPauseState { get; private set; }

	public MatchPauseAllowance? LatestPauseAllowance { get; private set; }

	public event Action<ChatLine>? ChatReceived;

	public event Action<CommandOutcome>? CommandAnswered;

	public event Action<int, ulong>? LatencyProbeAnswered;

	public event Action<string>? ServerLost;

	public event Action<ServerHello>? HelloAnswered;

	public event Action<LobbyStateMessage>? LobbyStateReceived;

	public event Action<LobbyChatMessage>? LobbyChatReceived;

	public event Action<LobbyMatchStartedMessage>? LobbyMatchStartedEvent;

	public event Action<LobbyKickedMessage>? LobbyKickedEvent;

	public event Action<LobbyStartWarningMessage>? LobbyStartWarningReceived;

	public event Action<bool>? JoinCodeAnswered;

	public event Action<MapTransferReply>? MapTransferReplied;

	public event Action<PlaytestVoteAnswerMessage>? PlaytestVoteAnswered;

	public event Action<PlaytestVoteRecordMessage>? PlaytestVoteRecorded;

	public ClientServerSession(ClientNetworkChannel channel)
	{
		_channel = channel;
		_channel.FrameArrived += Enqueue;
		_channel.ConnectionFailed += OnChannelConnectionFailed;
		_channel.ServerDisconnected += OnChannelServerDisconnected;
	}

	private void OnChannelConnectionFailed()
	{
		if (!_connectedBefore) ReportLost("ENet connection failed: host unreachable or connection refused");
	}

	private void OnChannelServerDisconnected()
	{
		_helloSent = false;
		_challenge = string.Empty;
	}

	private const int FailedLaunchDetailLineCount = 8;

	private static MatchStartResult FailedLaunch(string failure, string logPath)
	{
		string detail = ServerConsoleCapture.ReadLastLines(logPath, FailedLaunchDetailLineCount);
		return MatchStartResult.Failed(detail.Length == 0 ? failure : $"{failure}\n\n{detail}", logPath);
	}

	public async Task<MatchStartResult> TryStartAsync(ServerMatchStart start, int authorityPort = 0, int connectPort = 0)
	{
		IsDebugSession = start.WasmDebug;
		if (!ListenServerTarget.TryResolve(out ServerLaunchTarget? target, out string failure) || target == null) return MatchStartResult.Failed(failure, string.Empty);

		string logName = Path.GetFileName(Path.TrimEndingDirectorySeparator(start.MapFolderPath));
		if (string.IsNullOrEmpty(logName)) logName = "map";
		string authorityLogPath = Path.Combine(start.LogDirectory, LocalAuthority.LogFileName);
		try
		{
			Directory.CreateDirectory(start.LogDirectory);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return MatchStartResult.Failed($"the match log folder '{start.LogDirectory}' could not be created: {exception.Message}", authorityLogPath);
		}

		_token = start.OpenToOthers ? string.Empty : RealmProtocol.CreateToken();
		string? rosterPath = null;
		if (start.Roster is { Count: > 0 })
		{
			rosterPath = Path.Combine(start.LogDirectory, $"{logName}{MatchRosterFile.FileSuffix}");
			MatchRosterFile.Write(rosterPath, start.Roster, start.ShroudMode, start.Settings);
		}

		var command = new ServerControlCommand
		{
			Kind = ServerControlKind.StartMatch,
			MapFolderPath = start.MapFolderPath,
			Port = authorityPort,
			Seed = start.Seed,
			Token = _token,
			Cheats = start.Cheats,
			WasmDebug = start.WasmDebug,
			MapWorkspacePath = start.WasmDebug ? start.MapFolderPath : string.Empty,
			RosterPath = rosterPath ?? string.Empty,
			AuthorityRecordFolderPath = start.AuthorityRecordDirectory ?? string.Empty,
			LoopbackOnly = start.LoopbackOnly
		};

		return await StartOnLocalAuthorityAsync(target, command, start.LogDirectory, start.DataFolderPath, start.Language, connectPort);
	}

	public bool TryJoin(string address, int port, string language, string? mapFolder, out string failure)
	{
		failure = string.Empty;
		IsDebugSession = false;

		if (!string.IsNullOrEmpty(mapFolder) && Directory.Exists(mapFolder))
		{
			_mapHash = MapContentHash.Compute(mapFolder);
		}

		if (!_channel.TryConnect(address, port, out failure)) return false;

		_language = language;
		_joined = true;
		_started = true;
		_joinedPort = port;
		_joinedLocalPort = 0;
		_address = address;
		_port = port;
		_lastAuthorityFrameMilliseconds = System.Environment.TickCount64;
		return true;
	}

	public void ConfigureLobbyIdentity(string playerName, ulong steamId)
	{
		_playerName = playerName ?? string.Empty;
		_steamId = steamId;
	}

	public async Task<MatchStartResult> TryStartLobbyAsync(ServerLobbyStart start, int lobbyPort = 0)
	{
		IsDebugSession = start.WasmDebug;
		if (!ListenServerTarget.TryResolve(out ServerLaunchTarget? target, out string failure) || target == null) return MatchStartResult.Failed(failure, string.Empty);

		string authorityLogPath = Path.Combine(start.LogDirectory, LocalAuthority.LogFileName);
		try
		{
			Directory.CreateDirectory(start.LogDirectory);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return MatchStartResult.Failed($"the lobby log folder '{start.LogDirectory}' could not be created: {exception.Message}", authorityLogPath);
		}

		_token = string.Empty;
		_adminToken = RealmProtocol.CreateToken();

		var command = new ServerControlCommand
		{
			Kind = ServerControlKind.StartMatch,
			MapFolderPath = start.MapFolderPath,
			Port = lobbyPort,
			WasmDebug = start.WasmDebug,
			MapWorkspacePath = start.WasmDebug ? start.MapFolderPath : string.Empty,
			Cheats = start.Cheats,
			Lobby = true,
			LoopbackOnly = start.LoopbackOnly,
			AdminToken = _adminToken,
			MapName = start.MapName,
			MaxPlayers = start.MaxPlayers,

			SteamLobbyId = start.LoopbackOnly ? 0 : SteamLobbyId,

			JoinCode = start.JoinCode
		};

		return await StartOnLocalAuthorityAsync(target, command, start.LogDirectory, start.DataFolderPath, start.Language);
	}

	private async Task<MatchStartResult> StartOnLocalAuthorityAsync(ServerLaunchTarget target, ServerControlCommand command, string logDirectory, string dataFolderPath, string language, int connectPort = 0)
	{
		LocalAuthority authority = GameContext.LocalAuthority;
		authority.Configure(target, logDirectory, dataFolderPath);

		LocalAuthorityReply started = await authority.StartMatchAsync(command);
		if (!started.Started) return FailedLaunch(started.Failure, started.LogPath);

		int portToConnect = connectPort > 0 ? connectPort : started.Port;
		if (!_channel.TryConnect("127.0.0.1", portToConnect, IsDebugSession, out string failure))
		{
			authority.Pause();
			return MatchStartResult.Failed(failure, started.LogPath);
		}

		_local = true;
		_localPort = started.Port;
		_localWireTableHash = started.WireTableHash;
		_started = true;
		_language = language;
		_mapHash = started.MapHash;
		_address = "127.0.0.1";
		_port = started.Port;
		_lastAuthorityFrameMilliseconds = System.Environment.TickCount64;
		LogPath = started.LogPath;
		ConsoleLogPath = started.ConsoleLogPath;
		return MatchStartResult.Success(LogPath, ConsoleLogPath);
	}

	public bool TryJoinLobby(string address, int port, string language, int localPort, out string failure)
	{
		failure = string.Empty;
		IsDebugSession = false;

		_mapHash = string.Empty;
		if (!_channel.TryConnect(address, port, localPort, out failure)) return false;

		_language = language;
		_joined = true;
		_started = true;
		_joinedPort = port;
		_joinedLocalPort = localPort;
		_address = address;
		_port = port;
		_lastAuthorityFrameMilliseconds = System.Environment.TickCount64;
		return true;
	}

	public bool TryJoinSteamLobby(ulong hostSteamId, string language, out string failure)
	{
		failure = string.Empty;
		IsDebugSession = false;

		_mapHash = string.Empty;
		if (!_channel.TryConnectToSteamHost(hostSteamId, out failure)) return false;

		_language = language;
		_joined = true;
		_started = true;
		_joinedPort = 0;
		_joinedLocalPort = 0;
		_address = hostSteamId.ToString(CultureInfo.InvariantCulture);
		_port = 0;
		_lastAuthorityFrameMilliseconds = System.Environment.TickCount64;
		return true;
	}

	public bool SendLobbyCommand(LobbyCommand command)
	{
		if (!IsRunning) return false;

		_channel.Send(NetworkFrameKind.LobbyCommand, MemoryPackSerializer.Serialize(command));
		return true;
	}

	public bool RequestMapTransfer(MapTransferRequest request)
	{
		if (!IsRunning) return false;

		_channel.Send(NetworkFrameKind.MapTransferRequest, MemoryPackSerializer.Serialize(request));
		return true;
	}

	public bool Submit(byte[] payload)
	{
		if (!IsRunning || payload.Length == 0) return false;

		_channel.Send(NetworkFrameKind.Command, payload);
		return true;
	}

	public bool RequestBaseline()
	{
		if (!IsRunning) return false;

		_channel.Send(NetworkFrameKind.BaselineRequest, Array.Empty<byte>());
		return true;
	}

	public bool RequestDescriptionRepeat()
	{
		if (!IsRunning) return false;

		_channel.Send(NetworkFrameKind.SnapshotDescriptionRepeat, Array.Empty<byte>());
		return true;
	}

	public bool RequestSnapshotRepair(int firstSequence, int count, SnapshotRepairReason reason)
	{
		if (!IsRunning || firstSequence <= 0 || count <= 0) return false;

		var request = new SnapshotRepairRequest
		{
			FirstSequence = firstSequence,
			Count = count,
			Reason = reason
		};
		_channel.Send(NetworkFrameKind.SnapshotRepairRequest, MemoryPackSerializer.Serialize(request));
		return true;
	}

	public bool SendLatencyProbe(int sequence)
	{
		if (!IsRunning) return false;

		_channel.SendUnreliable(NetworkFrameKind.LatencyProbe, MemoryPackSerializer.Serialize(new LatencyProbe(sequence)));
		return true;
	}

	public bool RequestPause(bool paused)
	{
		if (!IsRunning) return false;

		_channel.Send(NetworkFrameKind.PauseRequest, MemoryPackSerializer.Serialize(new MatchPauseState { Paused = paused, RequestedByPlayer = -1 }));
		return true;
	}

	public bool SendChat(string message, bool alliesOnly)
	{
		if (!IsRunning) return false;
		if (!ChatLineLimits.IsAcceptable(message)) return false;

		var line = new ChatLine
		{
			Sender = string.Empty,
			Message = message.Trim(),
			AlliesOnly = alliesOnly,
			TimestampUtcTicks = DateTime.UtcNow.Ticks
		};

		_channel.Send(NetworkFrameKind.ChatLine, MemoryPackSerializer.Serialize(line));
		return true;
	}

	public bool SendPlaytestVote(Realm.Shared.Steam.PlaytestVote vote)
	{
		if (!IsRunning) return false;

		var message = new PlaytestVoteMessage { Vote = (int)vote };
		_channel.Send(NetworkFrameKind.PlaytestVote, MemoryPackSerializer.Serialize(message));
		return true;
	}

	public bool SubmitConsoleCommand(string command, int selectedUnitEntityId)
	{
		if (!IsRunning) return false;
		if (!ScriptConsoleCommandLimits.IsAcceptable(command)) return false;

		var payload = new ScriptConsoleCommand
		{
			Command = command.Trim(),
			SelectedUnitEntityId = selectedUnitEntityId > 0 ? selectedUnitEntityId : 0
		};

		_channel.Send(NetworkFrameKind.ConsoleCommand, MemoryPackSerializer.Serialize(payload));
		return true;
	}

	public void SendSteamCloudUpload(in SteamCloudUpload upload)
	{
		if (!IsRunning) return;

		_channel.Send(NetworkFrameKind.SteamCloudUpload, MemoryPackSerializer.Serialize(upload));
	}

	public bool Acknowledge(int sequence, ulong appliedMask, int roundTripMilliseconds)
	{
		if (sequence <= 0) return false;

		var ack = new SnapshotAck
		{
			Sequence = sequence,
			AppliedMask = appliedMask,
			RoundTripMilliseconds = roundTripMilliseconds > 0 ? roundTripMilliseconds : 0
		};

		_channel.SendUnreliable(NetworkFrameKind.SnapshotAck, MemoryPackSerializer.Serialize(ack));
		return true;
	}

	public bool Pump()
	{
		long pumpStarted = LagProbe.IsEnabled ? LagProbe.Timestamp() : 0L;
		bool pumped = PumpCore();
		if (pumpStarted != 0L) LagProbe.Add(LagStage.ClientNetworkPumpMilliseconds, LagProbe.ElapsedMilliseconds(pumpStarted));
		return pumped;
	}

	private bool PumpCore()
	{
		if (!IsRunning)
		{
			if (_started) ReportLost(DescribeStop());
			return false;
		}

		if (!_local && !_joined) return false;

		if (IsDebugSession && !_longSilenceAllowed && _channel.IsConnected && _channel.AllowLongAuthoritySilence()) _longSilenceAllowed = true;

		UpdateDebugHold();
		if (IsAuthorityHeldForDebug)
		{
			ReconnectWhileHeld();
			return false;
		}

		bool handed = false;

		_frames.DiscardSuperseded();

		if (_helloSent && _connectedBefore && !_channel.IsConnected)
		{
			_helloSent = false;
			_challenge = string.Empty;
		}

		if (!_helloSent && _channel.IsConnected)
		{
			if (_challenge.Length > 0)
			{
				SendHello();
				_helloSent = true;
				_connectedBefore = true;
				_reconnectAttempts = 0;
				_reconnectStartedMilliseconds = 0;
			}
		}
		else if (!_helloSent && _connectedBefore && !_channel.IsConnecting && !TryReconnect())
		{
			return false;
		}

		int reliableToDrain = _frames.ReliableCount;
		while (reliableToDrain-- > 0 && _frames.TryDequeueReliable(out SessionFrameQueue.QueuedFrame reliable))
		{
			DispatchFrame(reliable);
			handed = true;
		}

		int snapshotsApplied = 0;
		while (_frames.TryPeekDescription(out SessionFrameQueue.QueuedFrame frame))
		{
			if (frame.Kind == NetworkFrameKind.Snapshot && snapshotsApplied >= MaximumSnapshotsAppliedPerPump) break;

			_frames.PopDescription();
			if (frame.Kind == NetworkFrameKind.Snapshot) snapshotsApplied++;

			DispatchFrame(frame);
			handed = true;
		}

		if (_frames.TakeDroppedDescriptionMark() && !InLobby)
		{
			LagProbe.Count(LagEvent.ClientDescriptionsDiscardedByQueue);
			GameContext.SnapshotApply.RequestBaseline();
		}

		return handed;
	}

	public void DropConnectionForHarness()
	{
		if (_address.Length == 0) return;

		_channel.Disconnect();
		_helloSent = false;
		_challenge = string.Empty;
	}

	private void UpdateDebugHold()
	{
		// The hold waits on an answer the authority already owes this screen. Before the hello is sent the authority
		// owes nothing: it is waiting for this screen, so a long map load that kept the screen from pumping would
		// otherwise hold the session forever with the challenge still in the queue and the hello never sent.
		bool held = IsDebugSession
		            && _started
		            && _helloSent
		            && System.Environment.TickCount64 - _lastAuthorityFrameMilliseconds >= DebugHoldStartMilliseconds;

		if (held && !IsAuthorityHeldForDebug) GameContext.SnapshotTimeline.NoteDebuggerHold();
		IsAuthorityHeldForDebug = held;
	}

	private void ReconnectWhileHeld()
	{
		if (_channel.IsConnected) return;
		if (_address.Length == 0 || _port <= 0) return;

		long now = System.Environment.TickCount64;
		if (_lastHeldReconnectAttemptMilliseconds != 0 && now - _lastHeldReconnectAttemptMilliseconds < HeldReconnectIntervalMilliseconds) return;

		_lastHeldReconnectAttemptMilliseconds = now;
		_helloSent = false;
		_challenge = string.Empty;
		_longSilenceAllowed = false;
		_channel.TryConnect(_address, _port, IsDebugSession, out _);
	}

	private bool TryReconnect()
	{
		if (_address.Length == 0 || _port <= 0) return true;
		if (_channel.IsConnecting) return true;

		long now = System.Environment.TickCount64;
		if (_lastReconnectAttemptMilliseconds != 0 && now - _lastReconnectAttemptMilliseconds < ReconnectIntervalMilliseconds) return true;

		_lastReconnectAttemptMilliseconds = now;
		_reconnectAttempts++;
		if (_reconnectAttempts == 1) _reconnectStartedMilliseconds = now;
		if (_reconnectAttempts > MaximumReconnectAttempts || now - _reconnectStartedMilliseconds >= ReconnectWindowMilliseconds)
		{
			ReportLost("the connection to the match could not be re-established");
			return false;
		}

		_channel.TryConnect(_address, _port, _joinedLocalPort, IsDebugSession, out _);
		_longSilenceAllowed = false;
		return true;
	}

	public string DescribeStop()
	{
		if (_local)
		{
			return GameContext.LocalAuthority.IsRunning
				? "the connection to the match ended"
				: $"the local authority this match ran on ended; see '{LogPath}' and '{ConsoleLogPath}'";
		}

		return _joined ? "the connection to the match ended" : "the match was never started";
	}

	private void SendHello()
	{
		var hello = new ClientHello
		{
			Build = RealmVersion.GameBuildNumber,
			TokenProof = _token.Length > 0 && _challenge.Length > 0 ? RealmProtocol.ProveToken(_token, _challenge) : string.Empty,
			AdminProof = _adminToken.Length > 0 && _challenge.Length > 0 ? RealmProtocol.ProveToken(_adminToken, _challenge) : string.Empty,
			WireTableHash = _local ? _localWireTableHash : ReplicatedComponents.ComputeWireTableHash(),
			MapHash = _mapHash,
			Language = _language,
			PlayerName = _playerName,
			SteamId = _steamId
		};

		_channel.Send(NetworkFrameKind.ClientHello, MemoryPackSerializer.Serialize(hello));
	}

	private void Enqueue(NetworkFrameKind kind, byte[] payload)
	{
		_lastAuthorityFrameMilliseconds = System.Environment.TickCount64;
		IsAuthorityHeldForDebug = false;
		GameContext.NetworkService?.NoteAuthorityAlive();
		_frames.Enqueue(kind, payload);
	}

	private void DispatchFrame(SessionFrameQueue.QueuedFrame frame)
	{
		try
		{
			Dispatch(frame.Kind, frame.Payload, frame.ArrivalMilliseconds);
		}
		catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or MemoryPackSerializationException)
		{
			GD.PushWarning($"[Network] A {frame.Kind} frame could not be read and was dropped: {exception.GetType().Name}: {exception.Message}\n{FirstFramesOf(exception)}");

			if (frame.Kind != NetworkFrameKind.Snapshot)
			{
				if (!InLobby) GameContext.SnapshotApply.RequestBaseline();
				return;
			}

			_unreadableDescriptions++;
			if (_unreadableDescriptions == 1) RequestDescriptionRepeat();
			else if (!InLobby) GameContext.SnapshotApply.RequestBaseline();
		}
	}

	private static string FirstFramesOf(Exception exception)
	{
		string? stack = exception.StackTrace;
		if (string.IsNullOrEmpty(stack)) return "no stack";

		string[] lines = stack.Split('\n');
		int shown = Math.Min(4, lines.Length);
		var text = new System.Text.StringBuilder();
		for (int index = 0; index < shown; index++) text.Append(lines[index].Trim()).Append("\n");
		return text.ToString();
	}

	private void Dispatch(NetworkFrameKind kind, byte[] payload, ulong arrivalMilliseconds)
	{
		switch (kind)
		{
			case NetworkFrameKind.HandshakeChallenge:
				_challenge = MemoryPackSerializer.Deserialize<HandshakeChallenge>(payload).Nonce ?? string.Empty;
				break;

			case NetworkFrameKind.ServerHello:
				ApplyHello(payload);
				break;

			case NetworkFrameKind.Roster:
				ApplyRoster(payload);
				break;

			case NetworkFrameKind.Snapshot:
				ApplySnapshot(payload);
				break;

			case NetworkFrameKind.Presentation:
				ApplyPresentationBatch(payload);
				break;

			case NetworkFrameKind.CommandOutcome:
				CommandAnswered?.Invoke(MemoryPackSerializer.Deserialize<CommandOutcome>(payload));
				break;

			case NetworkFrameKind.PlaytestVoteAnswer:
				PlaytestVoteAnswered?.Invoke(MemoryPackSerializer.Deserialize<PlaytestVoteAnswerMessage>(payload));
				break;

			case NetworkFrameKind.PlaytestVoteRecord:
				PlaytestVoteRecorded?.Invoke(MemoryPackSerializer.Deserialize<PlaytestVoteRecordMessage>(payload));
				break;

			case NetworkFrameKind.LatencyProbeEcho:
				LatencyProbeAnswered?.Invoke(MemoryPackSerializer.Deserialize<LatencyProbe>(payload).Sequence, arrivalMilliseconds);
				break;

			case NetworkFrameKind.ChatLine:
				ChatReceived?.Invoke(MemoryPackSerializer.Deserialize<ChatLine>(payload));
				break;

			case NetworkFrameKind.NavMeshObstacles:
			{
				NavMeshObstacleVolumes volumes = MemoryPackSerializer.Deserialize<NavMeshObstacleVolumes>(payload);
				LatestNavMeshObstacles = volumes;
				NavMeshObstaclesReceived?.Invoke(volumes);
				break;
			}

			case NetworkFrameKind.MatchPaused:
			{
				MatchPauseState state = MemoryPackSerializer.Deserialize<MatchPauseState>(payload);
				LatestPauseState = state;
				PauseStateReceived?.Invoke(state);
				break;
			}

			case NetworkFrameKind.PauseAllowance:
			{
				MatchPauseAllowance allowance = MemoryPackSerializer.Deserialize<MatchPauseAllowance>(payload);
				LatestPauseAllowance = allowance;
				PauseAllowanceReceived?.Invoke(allowance);
				break;
			}

			case NetworkFrameKind.LobbyState:
				LobbyStateReceived?.Invoke(MemoryPackSerializer.Deserialize<LobbyStateMessage>(payload));
				break;

			case NetworkFrameKind.LobbyChat:
				LobbyChatReceived?.Invoke(MemoryPackSerializer.Deserialize<LobbyChatMessage>(payload));
				break;

			case NetworkFrameKind.LobbyMatchStarted:
			{
				LobbyMatchStartedMessage started = MemoryPackSerializer.Deserialize<LobbyMatchStartedMessage>(payload);
				InLobby = false;
				LobbyMatchStartedEvent?.Invoke(started);
				break;
			}

			case NetworkFrameKind.LobbyKicked:
				LobbyKickedEvent?.Invoke(MemoryPackSerializer.Deserialize<LobbyKickedMessage>(payload));
				break;

			case NetworkFrameKind.LobbyStartWarning:
				LobbyStartWarningReceived?.Invoke(MemoryPackSerializer.Deserialize<LobbyStartWarningMessage>(payload));
				break;

			case NetworkFrameKind.LobbyJoinCodeAnswer:
				JoinCodeAnswered?.Invoke(MemoryPackSerializer.Deserialize<LobbyJoinCodeAnswerMessage>(payload).Accepted);
				break;

			case NetworkFrameKind.MapTransferReply:
				MapTransferReplied?.Invoke(MemoryPackSerializer.Deserialize<MapTransferReply>(payload));
				break;

			case NetworkFrameKind.Shutdown:
				ReportLost("the authority ended the match");
				break;
		}
	}

	private void ApplyPresentationBatch(byte[] payload)
	{
		PresentationBatch batch = MemoryPackSerializer.Deserialize<PresentationBatch>(payload);
		PresentationMessage[] messages = batch.Messages;
		if (messages == null) return;

		for (int index = 0; index < messages.Length; index++) PresentationReceived?.Invoke(messages[index]);
	}

	private void ApplyHello(byte[] payload)
	{
		ServerHello response = MemoryPackSerializer.Deserialize<ServerHello>(payload);
		if (response.PeerId > 0) LocalPeerId = response.PeerId;
		IsAdmin = response.IsAdmin;
		InLobby = response.InLobby;
		HelloAnswered?.Invoke(response);

		if (!response.Accepted)
		{
			ReportLost($"the authority refused the connection: {response.Rejection}");
			return;
		}

		if (_mapHash.Length > 0 && response.MapHash.Length > 0 && !string.Equals(_mapHash, response.MapHash, StringComparison.Ordinal))
		{
			ReportLost("the authority is running a different build of this map");
		}
	}

	private void ApplyRoster(byte[] payload)
	{
		PeerRosterAssignment assignment = MemoryPackSerializer.Deserialize<PeerRosterAssignment>(payload);
		LocalPeerId = assignment.PeerId;
		LocalPlayerSlot = assignment.PlayerSlot;
		LocalTeam = assignment.Team;
		Seated?.Invoke(assignment);
	}

	private int _unreadableDescriptions;

	private void ApplySnapshot(byte[] payload)
	{
		if (!_snapshotReassembler.TryTake(payload, out byte[]? frame)) return;

		long deserializeStarted = LagProbe.IsEnabled ? LagProbe.Timestamp() : 0L;
		ReadOnlySpan<byte> serialized = _snapshotDecompressor.Decode(frame, ref _snapshotBuffer);
		WorldSnapshot snapshot = MemoryPackSerializer.Deserialize<WorldSnapshot>(serialized);
		if (deserializeStarted != 0L) LagProbe.Add(LagStage.ClientDeserializeMilliseconds, LagProbe.ElapsedMilliseconds(deserializeStarted));
		LagProbe.NoteDescriptionArrival(snapshot.Sequence, LagProbe.NowSeconds());

		if (MultiplayerBandwidthMeter.IsRecording) MultiplayerBandwidthMeter.RecordReceivedSnapshot(frame.Length, snapshot.IsBaseline);

		SnapshotReceived?.Invoke(snapshot);

		_unreadableDescriptions = 0;
	}

	private void ReportLost(string report)
	{
		if (TerminationReport != null) return;

		TerminationReport = report;
		ServerLost?.Invoke(report);
	}

	public void Stop()
	{
		if (!_local && !_joined) return;

		bool heldHere = _local;
		_local = false;
		_joined = false;
		_localPort = 0;
		_joinedLocalPort = 0;
		_localWireTableHash = string.Empty;
		_mapHash = string.Empty;
		_address = string.Empty;
		_port = 0;
		_channel.FrameArrived -= Enqueue;
		_channel.ConnectionFailed -= OnChannelConnectionFailed;
		_channel.ServerDisconnected -= OnChannelServerDisconnected;

		_frames.Clear();
		IsAuthorityHeldForDebug = false;
		_longSilenceAllowed = false;
		_lastReconnectAttemptMilliseconds = 0;
		_lastHeldReconnectAttemptMilliseconds = 0;
		_reconnectAttempts = 0;

		if (heldHere) GameContext.LocalAuthority.Pause();
		_channel.Disconnect();
	}

	public void Dispose()
	{
		Stop();

		if (_disposed) return;
		_disposed = true;

		_snapshotDecompressor.Dispose();
	}
}
