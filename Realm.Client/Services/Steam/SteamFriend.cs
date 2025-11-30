namespace Realm.Client.Services;

public readonly struct SteamFriend
{
	public SteamFriend(ulong steamId, string personaName, bool isOnline, bool isPlayingRealm)
	{
		SteamId = steamId;
		PersonaName = personaName;
		IsOnline = isOnline;
		IsPlayingRealm = isPlayingRealm;
	}

	public ulong SteamId { get; }

	public string PersonaName { get; }

	public bool IsOnline { get; }

	public bool IsPlayingRealm { get; }
}
