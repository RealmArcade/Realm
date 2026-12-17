using System;
using System.Collections.Generic;
using Godot;
using Realm.Client.Core;
using Realm.Ecs.Components.Terrain;
using Realm.EditorAPI;

namespace Realm.Client.Services;

public static class EditorMappingOperations
{

	public static TerrainGridInfo GetTerrainGridInfo()
	{
		if (GameContext.Host?.GroundTerrain == null)
		{
			return new TerrainGridInfo(0, 0, EditableTerrain.DefaultQuadSize, EditableTerrain.DefaultCellSize, TerrainCell.TIER_HEIGHT);
		}

		RuntimeTerrain terrain = GameContext.Host.GroundTerrain;
		return new TerrainGridInfo(terrain.Width, terrain.Depth, terrain.QuadSize, terrain.CellSize, TerrainCell.TIER_HEIGHT);
	}


	public static void RebuildTerrain()
	{
		RuntimeTerrain? terrain = GameContext.Host?.GroundTerrain;
		if (terrain == null)
		{
			return;
		}

		terrain.UpdateMeshAndPhysics(true, true);
		terrain.UpdatePathingTexture();
		GameContext.Host?.UpdatePathingOverlay();
	}


	public static void RefreshEditorAfterTerrainChange(bool regenerateMinimap)
	{
		GameHost? host = GameContext.Host;
		if (host == null)
		{
			return;
		}

		host.AlignAllEntitiesToTerrainExternal();
		host.RebuildCameraBoundsOverlay();
		GameContext.MapEditorHud?.UpdateCameraBoundsUI();
		host.UpdateGridOverlayVisibility();
		host.UpdatePathingOverlay();

		if (regenerateMinimap)
		{
			GameContext.MapEditorHud?.RegenerateMinimap();
		}
	}


	public static void MarkDocumentModified()
	{
		GameHost? host = GameContext.Host;
		if (host == null)
		{
			return;
		}

		host.EditorHasUnsavedChanges = true;
	}


	public static bool PlaceProp(string propId, float x, float y, float z, float rotationY, float scale)
	{
		if (string.IsNullOrWhiteSpace(propId) || GameContext.Host == null)
		{
			return false;
		}

		return GameContext.Host.SpawnPropExternalWithParams(propId, new Godot.Vector3(x, y, z), rotationY, scale) != null;
	}


	public static bool PlaceItem(string itemId, float x, float y, float z)
	{
		if (string.IsNullOrWhiteSpace(itemId) || GameContext.Host == null)
		{
			return false;
		}

		return GameContext.Host.SpawnItemExternal(itemId, new Godot.Vector3(x, y, z)) != null;
	}


	public static List<string> GetPropAssetIds()
	{
		var matches = new List<string>();
		CollectRegistryIds(GameHost.PropRegistry, matches);
		CollectRegistryIds(GameHost.ResourceRegistry, matches);
		matches.Sort(StringComparer.OrdinalIgnoreCase);
		return matches;
	}


	public static List<string> ResolvePropAssetIds(string[] keywords, bool includeResources)
	{
		var matches = new List<string>();
		if (keywords == null || keywords.Length == 0)
		{
			return matches;
		}

		CollectMatchingRegistryIds(GameHost.PropRegistry, keywords, matches);
		if (includeResources)
		{
			CollectMatchingRegistryIds(GameHost.ResourceRegistry, keywords, matches);
		}

		matches.Sort(StringComparer.OrdinalIgnoreCase);
		return matches;
	}


	public static void CollectRegistryIds<TMetadata>(PlaceableView<TMetadata> registry, List<string> matches) where TMetadata : Realm.Shared.Metadata.PlaceableMetadata
	{
		foreach (KeyValuePair<StringName, TMetadata> entry in registry)
		{
			string templateId = entry.Key.ToString();
			if (string.IsNullOrWhiteSpace(templateId) || entry.Value == null)
			{
				continue;
			}

			if (!matches.Exists(existingId => string.Equals(existingId, templateId, StringComparison.OrdinalIgnoreCase)))
			{
				matches.Add(templateId);
			}
		}
	}


	public static void CollectMatchingRegistryIds<TMetadata>(PlaceableView<TMetadata> registry, string[] keywords, List<string> matches) where TMetadata : Realm.Shared.Metadata.PlaceableMetadata
	{
		foreach (KeyValuePair<StringName, TMetadata> entry in registry)
		{
			string templateId = entry.Key.ToString();
			TMetadata metadata = entry.Value;
			if (metadata == null)
			{
				continue;
			}

			if (MatchesAnyKeyword(templateId, keywords) ||
			    MatchesAnyKeyword(metadata.Name, keywords) ||
			    MatchesAnyKeyword(metadata.ModelPath, keywords))
			{
				if (!matches.Exists(existingId => string.Equals(existingId, templateId, StringComparison.OrdinalIgnoreCase)))
				{
					matches.Add(templateId);
				}
			}
		}
	}


	private static bool MatchesAnyKeyword(string? value, string[] keywords)
	{
		if (string.IsNullOrWhiteSpace(value))
		{
			return false;
		}

		for (int keywordIndex = 0; keywordIndex < keywords.Length; keywordIndex++)
		{
			if (value.Contains(keywords[keywordIndex], StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}

		return false;
	}
}
