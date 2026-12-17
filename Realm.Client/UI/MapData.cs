using System;
using System.Collections.Generic;
using Realm.Client.Services;
using Realm.Client.Services.Steam;
using Realm.Shared;

namespace Realm.Client.UI;

public class MapData
{
	public string MapId { get; set; } = null!;

	public ulong WorkshopId { get; set; }

	public string Title { get; set; } = null!;

	public string Version { get; set; } = "1.0.0";

	public bool IsTestVersion { get; set; }

	public string ManifestHash { get; set; } = string.Empty;

	public List<MapData> AvailableVersions { get; set; } = new();

	public string Creator { get; set; } = null!;

	public ulong CreatorSteamId { get; set; }

	public string ThumbnailPath { get; set; } = string.Empty;

	public string Description { get; set; } = null!;

	public string[] PreviewImages { get; set; } = Array.Empty<string>();

	public uint VotesUp { get; set; }

	public uint VotesDown { get; set; }

	public int PositivePercent { get; set; }

	public DateTimeOffset? UpdatedOn { get; set; }

	public MapTrustState Trust { get; set; } = MapTrustState.Trusted;

	public bool IsLocalMap { get; set; }

	public string FileSize { get; set; } = null!;

	public string EngineVersion { get; set; } = null!;

	public string MaxPlayers { get; set; } = null!;

	public string Genre { get; set; } = null!;

	public List<string> Attribution_SourceMap { get; set; } = new();

	public static MapData FromWorkshop(WorkshopMapEntry entry)
	{
		string version = string.IsNullOrWhiteSpace(entry.Identity.Version) ? "1.0.0" : entry.Identity.Version.Trim();
		string title = string.IsNullOrWhiteSpace(entry.Identity.MapName) ? entry.Title : entry.Identity.MapName;
		long totalVotes = entry.VotesUp + entry.VotesDown;

		var mapData = new MapData
		{
			MapId = entry.PublishedFileId.ToString(),
			WorkshopId = entry.PublishedFileId,
			Title = title,
			Version = version,
			IsTestVersion = false,
			ManifestHash = entry.Identity.ContentHash,
			Creator = GameContext.Steam.GetPersonaName(entry.AuthorSteamId),
			CreatorSteamId = entry.AuthorSteamId,
			ThumbnailPath = entry.PreviewUrl ?? string.Empty,
			Description = string.IsNullOrWhiteSpace(entry.Description) ? string.Empty : entry.Description,
			PreviewImages = string.IsNullOrEmpty(entry.PreviewUrl) ? Array.Empty<string>() : new[] { entry.PreviewUrl },
			VotesUp = entry.VotesUp,
			VotesDown = entry.VotesDown,
			PositivePercent = totalVotes > 0 ? (int)(entry.VotesUp * 100 / totalVotes) : 0,
			UpdatedOn = entry.TimeUpdated > 0 ? DateTimeOffset.FromUnixTimeSeconds(entry.TimeUpdated) : null,
			Trust = MapTrustPolicy.Evaluate(entry.PublishedFileId, entry.AcceptedForUse, entry.VotesUp, entry.VotesDown, entry.TimeUpdated),
			IsLocalMap = false,
			FileSize = $"{entry.FileSizeBytes / (1024.0 * 1024.0):F1} MB",
			EngineVersion = entry.Identity.GameBuildNumber,
			MaxPlayers = string.Empty,
			Genre = "Custom Map",
			Attribution_SourceMap = new List<string>()
		};

		mapData.AvailableVersions = new List<MapData> { mapData };
		return mapData;
	}

	public static MapData FromLocal(string title, string version, ulong authorSteamId)
	{
		return new MapData
		{
			MapId = title,
			WorkshopId = 0,
			Title = title,
			Version = string.IsNullOrWhiteSpace(version) ? "1.0.0" : version,
			IsTestVersion = false,
			Creator = authorSteamId == 0 ? string.Empty : GameContext.Steam.GetPersonaName(authorSteamId),
			CreatorSteamId = authorSteamId,
			ThumbnailPath = string.Empty,
			Description = string.Empty,
			PreviewImages = Array.Empty<string>(),
			Trust = MapTrustPolicy.EvaluateUnpublished(),
			IsLocalMap = true,
			FileSize = string.Empty,
			EngineVersion = RealmVersion.GameBuildNumber,
			MaxPlayers = string.Empty,
			Genre = "Local Map",
			Attribution_SourceMap = new List<string>()
		};
	}
}
