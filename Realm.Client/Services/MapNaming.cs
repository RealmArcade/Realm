using System;

namespace Realm.Client.Services;

public static class MapNaming
{
	public const string UntitledMapNamePrefix = "Untitled Map";

	public static string CreateUntitledMapName()
	{
		return UntitledMapNamePrefix;
	}

	public static bool IsUntitledMapName(string? mapName)
	{
		return !string.IsNullOrWhiteSpace(mapName) && mapName.StartsWith(UntitledMapNamePrefix, StringComparison.OrdinalIgnoreCase);
	}
}
