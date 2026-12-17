using System;
using System.Collections.Generic;
using System.IO;
using GodotFileAccess = Godot.FileAccess;
using System.Text.Json;
using Godot;
using Realm.Client.Services.Steam;

namespace Realm.Client.Services;

public enum MapTrustLevel
{
	Verified,

	Trusted,

	Untrusted
}

public enum MapTrustReason
{
	None,
	NotPublished,
	TooNew,
	PoorlyRated,
	Unmaintained
}

public readonly record struct MapTrustState(MapTrustLevel Level, MapTrustReason Reason)
{
	public static MapTrustState Trusted => new(MapTrustLevel.Trusted, MapTrustReason.None);

	public static MapTrustState Untrusted(MapTrustReason reason) => new(MapTrustLevel.Untrusted, reason);

	public bool IsTrusted => Level != MapTrustLevel.Untrusted;
}

public static class MapTrustPolicy
{
	public const int MinimumVotes = 5;

	public const int MinimumPositivePercent = 70;

	public static readonly TimeSpan UnmaintainedAfter = TimeSpan.FromDays(730);

	public const string FeaturedItemListPath = "res://config/featured_workshop_items.json";

	private static HashSet<ulong>? _featuredItemIds;

	public static bool IsFeatured(ulong publishedFileId)
	{
		return publishedFileId != 0 && FeaturedItemIds.Contains(publishedFileId);
	}

	public static MapTrustState Evaluate(ulong publishedFileId, bool acceptedForUse, uint votesUp, uint votesDown, uint timeUpdatedUnixSeconds)
	{
		if (publishedFileId == 0) return MapTrustState.Untrusted(MapTrustReason.NotPublished);

		if (acceptedForUse || IsFeatured(publishedFileId)) return new MapTrustState(MapTrustLevel.Verified, MapTrustReason.None);

		return EvaluateVotesAndAge(votesUp, votesDown, timeUpdatedUnixSeconds);
	}

	public static MapTrustState EvaluateUnpublished() => MapTrustState.Untrusted(MapTrustReason.NotPublished);

	private static MapTrustState EvaluateVotesAndAge(uint votesUp, uint votesDown, uint timeUpdatedUnixSeconds)
	{
		long totalVotes = votesUp + votesDown;
		if (totalVotes < MinimumVotes) return MapTrustState.Untrusted(MapTrustReason.TooNew);

		int positivePercent = (int)(votesUp * 100 / Math.Max(1, totalVotes));
		if (positivePercent < MinimumPositivePercent) return MapTrustState.Untrusted(MapTrustReason.PoorlyRated);

		if (timeUpdatedUnixSeconds > 0)
		{
			var updated = DateTimeOffset.FromUnixTimeSeconds(timeUpdatedUnixSeconds);
			if (DateTimeOffset.UtcNow - updated > UnmaintainedAfter) return MapTrustState.Untrusted(MapTrustReason.Unmaintained);
		}

		return MapTrustState.Trusted;
	}

	private static HashSet<ulong> FeaturedItemIds => _featuredItemIds ??= LoadFeaturedItemIds();

	private static HashSet<ulong> LoadFeaturedItemIds()
	{
		var ids = new HashSet<ulong>();

		try
		{
			if (!GodotFileAccess.FileExists(FeaturedItemListPath)) return ids;

			using GodotFileAccess? file = GodotFileAccess.Open(FeaturedItemListPath, GodotFileAccess.ModeFlags.Read);
			if (file == null) return ids;

			string json = file.GetAsText();
			ulong[]? parsed = JsonSerializer.Deserialize<ulong[]>(json);
			if (parsed == null) return ids;

			foreach (ulong id in parsed)
			{
				if (id != 0) ids.Add(id);
			}
		}
		catch (Exception exception) when (exception is IOException or JsonException or InvalidOperationException)
		{
			GameLog.LogToConsole($"[Workshop] the featured item list could not be read, so no map is featured by it: {exception.Message}");
		}

		return ids;
	}

	public static string DescribeReason(MapTrustReason reason)
	{
		return reason switch
		{
			MapTrustReason.NotPublished => TranslationServer.Translate("This map is not published on the Steam Workshop, so other players cannot download it."),
			MapTrustReason.TooNew => TranslationServer.Translate("This map is too new to have collected votes yet."),
			MapTrustReason.PoorlyRated => TranslationServer.Translate("This map is rated below the trusted threshold by Steam Workshop votes."),
			MapTrustReason.Unmaintained => TranslationServer.Translate("This map has not been updated in a long time."),
			_ => string.Empty
		};
	}

	public static string DescribeTooltip(MapTrustState trust)
	{
		if (trust.Level == MapTrustLevel.Verified)
		{
			return TranslationServer.Translate("Vouched for by the developer. It says the map is curated, not that its script is safe: the script runs in the sandbox either way.");
		}

		return DescribeReason(trust.Reason);
	}

	public static string DescribeBadge(MapTrustState trust)
	{
		return trust.Level switch
		{
			MapTrustLevel.Verified => TranslationServer.Translate("Verified"),
			MapTrustLevel.Untrusted => TranslationServer.Translate("Untrusted"),
			_ => string.Empty
		};
	}
}
