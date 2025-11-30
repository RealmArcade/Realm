namespace Realm.Client.Services.Steam;

public static class SteamCommunityLinks
{
	public static string Profile(ulong steamId)
	{
		if (steamId == 0) return string.Empty;
		return $"https://steamcommunity.com/profiles/{steamId}";
	}

	public static string CreatorWorkshop(ulong steamId, uint appId)
	{
		if (steamId == 0 || appId == 0) return string.Empty;
		return $"https://steamcommunity.com/profiles/{steamId}/myworkshopfiles/?appid={appId}";
	}

	public static string MapPage(ulong publishedFileId)
	{
		if (publishedFileId == 0) return string.Empty;
		return $"https://steamcommunity.com/sharedfiles/filedetails/?id={publishedFileId}";
	}
}
