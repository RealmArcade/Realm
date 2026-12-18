using Realm.Client.Services;

namespace Realm.Client.UI;

public struct LobbyData
{
	public string LobbyId;

	public string Map;

	public string MapVersion;

	public string MapHash;

	public ulong MapWorkshopId;

	public string Mode;

	public string HostName;

	public string HostSteamId;

	public string Players;

	public string GameVersion;

	public bool RequiresCode;

	public bool IsCompatible;

	public string IncompatibleReason;

	public MapTrustState Trust;
}

