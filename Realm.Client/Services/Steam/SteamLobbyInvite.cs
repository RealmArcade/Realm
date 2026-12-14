namespace Realm.Client.Services;

public readonly struct SteamLobbyInvite
{
	public SteamLobbyInvite(string gameLobbyId, string inviterName)
	{
		GameLobbyId = gameLobbyId;
		InviterName = inviterName;
	}

	public string GameLobbyId { get; }

	public string InviterName { get; }
}
