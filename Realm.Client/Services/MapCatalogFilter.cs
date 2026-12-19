using System;
using System.Collections.Generic;
using System.Linq;
using Realm.Client.UI;

namespace Realm.Client.Services;

public static class MapCatalogFilter
{
	private const string AllCategory = "All";
	private const string FeaturedCategory = "Featured";
	private const int FeaturedMinimumVotes = 10;

	public static IEnumerable<MapData> ByCategory(IEnumerable<MapData> maps, string selectedCategory)
	{
		if (selectedCategory == AllCategory) return maps;

		if (selectedCategory == FeaturedCategory)
		{
			return maps.Where(m => m.VotesUp + m.VotesDown >= FeaturedMinimumVotes);
		}

		return maps.Where(m => m.Genre.Contains(selectedCategory) || m.MapId.Contains(selectedCategory));
	}

	public static IEnumerable<MapData> ByTags(IEnumerable<MapData> maps, IEnumerable<string>? selectedTags)
	{
		if (selectedTags == null) return maps;

		var requiredTags = selectedTags.Where(tag => !string.IsNullOrWhiteSpace(tag)).ToList();
		if (requiredTags.Count == 0) return maps;

		return maps.Where(m => MapTagCatalog.MatchesAnyTag(m.Tags, requiredTags));
	}

	public static IEnumerable<MapData> BySearchQuery(IEnumerable<MapData> maps, string? searchQuery)
	{
		if (string.IsNullOrEmpty(searchQuery)) return maps;

		return maps.Where(m => m.Title.Contains(searchQuery, StringComparison.OrdinalIgnoreCase) ||
		                       m.Creator.Contains(searchQuery, StringComparison.OrdinalIgnoreCase) ||
		                       m.Description.Contains(searchQuery, StringComparison.OrdinalIgnoreCase) ||
		                       m.Tags.Any(tag => tag.Contains(searchQuery, StringComparison.OrdinalIgnoreCase)));
	}
}
