using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Network;
using Realm.Client.Services.Steam;
using Realm.Client.UI;
using FileAccess = Godot.FileAccess;

namespace Realm.Client.Services;

public static class MapProvisioningService
{
	public static bool IsInstalled(string mapName)
	{
		if (SteamWorkshopService.FindInstalledMapFolder(mapName) != null) return true;
		if (!string.IsNullOrEmpty(GetInstalledVersion(mapName))) return true;

		string normalizedMapName = NormalizeMapName(mapName);
		return GameContext.MapStorageService.GetMapsAvailableForImport()
			.Any(map => MatchesMapName(normalizedMapName, map.Title));
	}

	public static string? GetInstalledVersion(string mapName)
	{
		string normalizedMapName = NormalizeMapName(mapName);
		IReadOnlyList<IndexedMapPackage> packages = GameContext.AssetIndexService?.GetDownloadedMapPackages() ?? Array.Empty<IndexedMapPackage>();
		return packages
			.Where(package => MatchesMapName(normalizedMapName, package.MapName))
			.OrderByDescending(package => package.MapVersion, Comparer<string>.Create(AssetIndexService.CompareVersions))
			.Select(package => package.MapVersion)
			.FirstOrDefault();
	}

	public static Task<WorkshopMapEntry?> FindLatestPublishedAsync(string mapName)
	{
		return SteamWorkshopService.FindByMapNameAsync(mapName, CancellationToken.None);
	}

	public static async Task<bool> DownloadLatestAsync(string mapName, Action<float>? progressCallback = null, ulong publishedFileId = 0)
	{
		if (!MapAssetManager.Storage.CheckFreeDiskSpaceAcceptingDownloads())
		{
			return false;
		}

		WorkshopMapEntry? latestPublishedMap = publishedFileId != 0
			? await SteamWorkshopService.GetItemAsync(publishedFileId, CancellationToken.None)
			: await FindLatestPublishedAsync(mapName);
		if (latestPublishedMap == null)
		{
			return false;
		}

		bool downloaded = await SteamWorkshopService.InstallAsync(latestPublishedMap.Value.PublishedFileId, progressCallback, CancellationToken.None);
		if (!downloaded)
		{
			return false;
		}

		GameContext.AssetIndexService?.RescanAllDirectories();
		return true;
	}

	public static bool IsLocalCopyPresent(MapData map)
	{
		if (map == null) return false;

		string version = !string.IsNullOrWhiteSpace(map.Version) ? map.Version.Trim() : "1.0.0";

		if (IsInstalledWorkshopCopy(map, version)) return true;
		if (HasLocalManifestFile(map, version)) return true;
		if (IsDownloadedViaAssetManager(map, version)) return true;

		return false;
	}

	private static bool IsInstalledWorkshopCopy(MapData map, string version)
	{
		if (map.WorkshopId != 0 && SteamWorkshopService.IsSubscribed(map.WorkshopId))
		{
			string? folder = SteamWorkshopService.GetInstalledFolder(map.WorkshopId);
			if (!string.IsNullOrWhiteSpace(folder) && File.Exists(Path.Combine(folder, "manifest.json"))) return true;
		}

		return !string.IsNullOrWhiteSpace(map.Title) && SteamWorkshopService.FindInstalledMapFolder(map.Title, version) != null;
	}

	private static bool HasLocalManifestFile(MapData map, string version)
	{
		if (FileAccess.FileExists($"res://Maps/{map.Title}/{version}/manifest.json")) return true;
		if (FileAccess.FileExists($"res://Maps/{map.MapId}/manifest.json")) return true;

		return FileAccess.FileExists($"res://Maps/{map.Title}/manifest.json") && CheckManifestByTitle(map.Title, version);
	}

	private static bool IsDownloadedViaAssetManager(MapData map, string version)
	{
		if (!string.IsNullOrWhiteSpace(map.MapId) && MapAssetManager.IsMapDownloaded(map.MapId)) return true;
		return !string.IsNullOrWhiteSpace(map.Title) && MapAssetManager.IsMapDownloaded(map.Title, version);
	}

	private static bool CheckManifestByTitle(string title, string version)
	{
		try
		{
			var manifest = MapManifest.LoadFromJson(FileAccess.GetFileAsString($"res://Maps/{title}/manifest.json"));
			return manifest != null && (string.Equals(manifest.Version, version, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(manifest.Version));
		}
		catch
		{
			return false;
		}
	}

	private static bool MatchesMapName(string normalizedMapName, string? mapName)
	{
		if (string.IsNullOrWhiteSpace(mapName)) return false;

		return string.Equals(NormalizeMapName(mapName), normalizedMapName, StringComparison.OrdinalIgnoreCase);
	}

	public static string NormalizeMapName(string mapName)
	{
		return new string(mapName.Where(character => !char.IsWhiteSpace(character) && character != '_').ToArray());
	}
}
