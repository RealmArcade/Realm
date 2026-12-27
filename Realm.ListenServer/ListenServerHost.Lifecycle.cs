using System.Buffers;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using MemoryPack;
using Realm.Ecs;
using Realm.Ecs.Replication;
using Realm.Ecs.Services;
using Realm.Shared;
using Realm.Shared.Diagnostics;
using Realm.Shared.Maps;
using Realm.Shared.Metadata;
using Realm.Shared.Network;
using Realm.Shared.Simulation;

namespace Realm.ListenServer;

public partial class ListenServerHost
	{
	public ListenServerHost(ServerArguments arguments, ServerLog log, IServerTransport transport)
	{
		_arguments = arguments;
		_log = log;
		_transport = transport;
	}

	public bool IsRunning { get; private set; }

	public bool ShutdownRequested { get; private set; }

	public int Port => _transport.Port;

	public string MapHash => _mapHash;

	public ServerLog Log => _log;

	public void Start()
	{
		if (IsRunning) return;
		if (!Directory.Exists(_arguments.MapPath))
		{
			throw new DirectoryNotFoundException($"The map folder '{_arguments.MapPath}' does not exist.");
		}

		_startClock.Restart();

		if (_arguments.Lobby)
		{
			StartLobby();
			return;
		}

		_scriptLogSink = _log.Write;
		WasmScriptHost.OnWasmLog += _scriptLogSink;
		LagProbe.TryEnableFromEnvironment("authority");

		MatchRosterSeat[] roster = ReadRoster(out MatchShroudMode rosterShroudMode, out LobbySettingSet rosterSettings);
		var paths = ServerMatchPaths.From(_arguments);
		LoadedMap map = MapWorldLoader.LoadShell(_arguments.MapPath);
		MapStringTable.Install(map.Metadata.Strings);
		MarkStartStage("map loaded");
		ServerLobbyScript? lobbyScript = null;
		WasmScriptHost? preparedScript = null;
		try
		{
			roster = ApplyMapLobbyRules(map, paths, roster, out lobbyScript);
			MapWorldLoader.Seat(map, roster);
			preparedScript = lobbyScript?.DetachHost();
			MatchShroudMode shroudMode = rosterShroudMode != MatchShroudMode.FromMap ? rosterShroudMode : _mapLobbyRoster?.ShroudMode ?? MatchShroudMode.FromMap;
			_simulation = new ServerSimulation(map, paths, _log, _arguments.Seed, _arguments.Cheats, _arguments.WasmDebug, _arguments.WorkspacePath, roster, _arguments.Cheats ? 1 : 0, preparedScript, scriptPathOverride: string.IsNullOrWhiteSpace(_arguments.ScriptPathOverride) ? null : _arguments.ScriptPathOverride, shroudMode: shroudMode, lobbySettings: rosterSettings, teamSpawnCoordinates: _mapLobbyRoster?.CopyTeamSpawnCoordinates());
			preparedScript = null;
			lobbyScript = null;
			MarkStartStage("simulation built");
			WarmSnapshotFraming();
			_simulation.PeerDropped += DisconnectPeer;
			_log.Write($"map '{paths.MapName}' keeps its saved data under '{_simulation.MapSavedDataDirectory()}'");
			_log.Write(_simulation.Describe());
			for (int index = 0; index < map.Warnings.Count; index++)
			{
				_log.Write($"map warning: {map.Warnings[index]}");
			}

			if (_arguments.Cheats)
			{
				_log.Write("cheats are enabled: this match is reachable on the loopback address only and seats the one player it was started for");
			}

			if (_arguments.WasmDebug)
			{
				_log.Write($"map script debug mode is on: pid={Environment.ProcessId} workspace='{_arguments.WorkspacePath}'");
			}

			if (!_transport.TryStart(EcsWorld.MAX_PLAYERS, _arguments.Cheats, this, out string failure))
			{
				throw new IOException($"the match could not listen for peers: {failure}");
			}

			MarkStartStage("listening");

			if (_arguments.RecordAuthorityPath.Length > 0)
			{
				_syncRecorder = new AuthoritySyncRecorder(map, _arguments.RecordAuthorityPath, out string syncRecordPath);
				_log.Write($"this match records the world it publishes into '{syncRecordPath}'");
				_trafficRecorder = new SnapshotTrafficRecorder();
				_reportWriter = new ServerReportWriter();
			}

			IsRunning = true;
			ResetPauseAllowances();
			_mapHash = MapContentHash.Compute(_arguments.MapPath, _arguments.LogPath);
			MarkStartStage("ready to be joined");
			AnnounceReady();
		}
		catch
		{
			preparedScript?.Dispose();
			lobbyScript?.Dispose();
			_simulation?.Dispose();
			_simulation = null;
			throw;
		}
	}

	private MatchRosterSeat[] ApplyMapLobbyRules(LoadedMap world, ServerMatchPaths paths, MatchRosterSeat[] roster, out ServerLobbyScript? lobbyScript)
	{
		lobbyScript = null;
		_mapLobbyRoster = null;
		_mapSeatTable = null;
		if (roster.Length == 0) return roster;

		var seats = new MatchRosterSeatTable(roster, _log);
		seats.StateDescribed = BroadcastMapSeatState;
		_mapSeatTable = seats;
		var publishedRoster = new ServerLobbyRoster(seats, _log, roster.Length);
		publishedRoster.BindBoardCoordinates(world.SaveData.Coordinates);
		lobbyScript = ServerLobbyScript.Start(world, paths, _log, publishedRoster, _arguments.WasmDebug, _arguments.WorkspacePath);
		_mapLobbyRoster = publishedRoster;

		return seats.ToMatchRosterSeats(roster).ToArray();
	}

	private void StartLobby()
	{
		if (!_transport.TryStart(EcsWorld.MAX_PLAYERS, loopbackOnly: _arguments.LoopbackOnly, this, out string failure))
		{
			throw new IOException($"the lobby could not listen for peers: {failure}");
		}

		_mapShares = new ServerMapShares(_arguments.MapPath, _log);
		_lobby = new ServerLobby(
			_arguments,
			_log,
			(peerId, kind, payload, delivery) => _transport.Send(peerId, kind, payload, delivery),
			peerId => _transport.Disconnect(peerId),
			StartMatchFromLobby,
			Stop,
			peerId => _transport.TryReadPeerLink(peerId, out PeerLinkStatistics statistics) ? statistics : null,
			DescribeLobbyStartWarning);

		var roster = new ServerLobbyRoster(_lobby, _log);
		_lobby.Roster = roster;

		IsRunning = true;
		_mapHash = MapContentHash.Compute(_arguments.MapPath, _arguments.LogPath);
		MarkStartStage("lobby listening");
		_log.Write($"lobby opened for map '{_lobby.MapName}' version {_lobby.MapVersion} with {_lobby.OpenSlotCount} open player slot(s)");
		if (_transport.IsListeningOnAnotherPort) _log.Write($"port {_transport.RequestedPort} was already held on this machine, so the lobby listens on port {_transport.Port} instead; every address this lobby publishes states that port");
		if (_arguments.LoopbackOnly) _log.Write("this lobby listens on the loopback address only: nothing outside this screen can reach it");
		AnnounceReady();
	}
}
