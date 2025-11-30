using System;
using Godot;
using Realm.Client.Network;
using Realm.Client.UI;
using Steamworks;

namespace Realm.Client.Services;

public enum SteamPresenceState
{
	Menus,
	Lobby,
	Match
}

public partial class SteamService
{
	private const string DisplayTokenKey = "steam_display";

	private const string MenuDisplayToken = "#Realm_Menu";

	private const string LobbyDisplayToken = "#Realm_Lobby";

	private const string MatchDisplayToken = "#Realm_Match";

	private const string StatusKey = "status";
	private const string MapKey = "map";
	private const string ModeKey = "mode";
	private const string PlayersKey = "players";
	private const string SeatsKey = "seats";

	private const string ConnectKey = "connect";

	private string _appliedPresence = string.Empty;

	public bool IsOverlayEnabled
	{
		get
		{
			if (!_initialized) return false;

			try
			{
				return SteamUtils.IsOverlayEnabled();
			}
			catch (Exception exception)
			{
				GameLog.LogError($"[Steam] the overlay state could not be read: {exception.Message}");
				return false;
			}
		}
	}

	public void RefreshPresence()
	{
		if (!_initialized) return;

		LobbyManager? lobby = GameContext.Lobby;
		UIManager? userInterface = GameContext.UserInterface;

		SteamPresenceState state = SteamPresenceState.Menus;
		string mapName = string.Empty;
		string mode = string.Empty;
		int members = 0;
		int seats = 0;
		ulong lobbyId = 0;

		bool inLobby = lobby != null && GodotObject.IsInstanceValid(lobby) && lobby.HasLobbyState;
		if (inLobby)
		{
			state = SteamPresenceState.Lobby;
			mapName = lobby!.ActiveMapName ?? string.Empty;
			mode = "Melee";
			members = lobby.PlayingPlayerCount;
			seats = lobby.MaxPlayers;
			lobbyId = lobby.SteamLobbyId;
		}

		if (userInterface != null && GodotObject.IsInstanceValid(userInterface) && userInterface.CurrentScreen is GameScreen.InGameHUD or GameScreen.GameOver)
		{
			state = SteamPresenceState.Match;
		}

		string signature = $"{state}|{mapName}|{mode}|{members}|{seats}|{lobbyId}";
		if (string.Equals(signature, _appliedPresence, StringComparison.Ordinal)) return;

		_appliedPresence = signature;

		try
		{
			switch (state)
			{
				case SteamPresenceState.Match:
					SteamFriends.SetRichPresence(DisplayTokenKey, MatchDisplayToken);
					SteamFriends.SetRichPresence(StatusKey, TranslationServer.Translate("In Match"));
					SteamFriends.SetRichPresence(MapKey, mapName);
					SteamFriends.SetRichPresence(ModeKey, mode);
					ClearConnectString();
					break;

				case SteamPresenceState.Lobby:
					SteamFriends.SetRichPresence(DisplayTokenKey, LobbyDisplayToken);
					SteamFriends.SetRichPresence(StatusKey, TranslationServer.Translate("In Lobby"));
					SteamFriends.SetRichPresence(MapKey, mapName);
					SteamFriends.SetRichPresence(PlayersKey, members.ToString(System.Globalization.CultureInfo.InvariantCulture));
					SteamFriends.SetRichPresence(SeatsKey, seats.ToString(System.Globalization.CultureInfo.InvariantCulture));
					SetConnectString(lobbyId);
					break;

				default:
					SteamFriends.SetRichPresence(DisplayTokenKey, MenuDisplayToken);
					SteamFriends.SetRichPresence(StatusKey, TranslationServer.Translate("In the menus"));
					ClearConnectString();
					break;
			}
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] the player's status could not be written: {exception.Message}");
		}
	}

	public void ClearPresence()
	{
		if (!_initialized) return;

		_appliedPresence = string.Empty;

		try
		{
			SteamFriends.ClearRichPresence();
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] the player's status could not be cleared: {exception.Message}");
		}
	}

	private void SetConnectString(ulong lobbyId)
	{
		if (lobbyId == 0)
		{
			ClearConnectString();
			return;
		}

		SteamFriends.SetRichPresence(ConnectKey, $"+connect_lobby {lobbyId}");
	}

	private void ClearConnectString()
	{
		SteamFriends.SetRichPresence(ConnectKey, null);
	}
}
