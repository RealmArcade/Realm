using System;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Services;
using Realm.Shared.Network;

namespace Realm.Client.Network;

public partial class LobbyManager
{
	public void Disconnect()
	{
		GameLog.LogToConsole("[LobbyManager] Disconnecting...");

		ClientServerSession? session = _lobbySession;
		bool hostedHere = IsHost;
		_lobbySession = null;

		if (SteamLobbyId != 0)
		{
			DetachSteamLobbyEvents();
			SteamLobbyDirectory.Leave(SteamLobbyId);
			SteamLobbyId = 0;
		}

		ActiveLobbyId = null;

		if (session != null)
		{
			DetachLobbySession(session);
			if (ReferenceEquals(GameContext.ServerSession, session)) GameContext.DetachServerSession();

			if (!hostedHere) session.SendLobbyCommand(new LobbyCommand { Kind = LobbyCommandKind.Leave });
			if (hostedHere) session.Dispose();
			else Callable.From(session.Dispose).CallDeferred();
		}

		ResetLobbyState();
	}

	private void ResetLobbyState()
	{
		_preparation.Cancel();

		bool hadPreparedWorld = _worldPrepared || GameContext.Host?.IsBuildingMatchWorld == true;
		_worldPrepared = false;
		_worldPreparedMapName = null;
		_loadReadyReported = false;
		_matchPresentationOpen = false;
		_isConnectedToHost = false;
		IsUnlisted = false;
		IsHost = false;
		IsGameStarted = false;
		_countdownActive = false;
		_countdownRemaining = 0;
		_countdownMapName = null;
		_matchStarted = false;
		JoinCodeRequired = false;
		JoinCodeSeatHeld = false;
		PlaytestVoteRequested = false;
		_lobbyRevision = 0;
		_matchColorRevision = 0;
		_downloadingMapName = null;
		ActiveMapWorkshopId = 0;
		ActiveMapSessionDirectory = string.Empty;
		PlayerList.Clear();
		PlayerListUpdated?.Invoke();

		GameContext.Host?.DiscardPreparedMatchWorld();
		if (hadPreparedWorld) GameContext.Host?.EndMatchAndClearWorld();
	}

	private bool _matchStarted;

	private void TeardownHostedLobby(ClientServerSession? launchedSession = null)
	{
		ClientServerSession? session = _lobbySession ?? launchedSession;
		_lobbySession = null;
		if (session != null)
		{
			DetachLobbySession(session);
			if (ReferenceEquals(GameContext.ServerSession, session)) GameContext.DetachServerSession();
			session.Dispose();
		}

		if (SteamLobbyId != 0)
		{
			DetachSteamLobbyEvents();
			SteamLobbyDirectory.Leave(SteamLobbyId);
			SteamLobbyId = 0;
		}

		ActiveLobbyId = null;
		ResetLobbyState();
	}
}
