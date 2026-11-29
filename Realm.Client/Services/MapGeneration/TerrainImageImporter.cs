using System;
using System.Collections.Generic;
using Godot;
using Realm.EditorAPI;
using Realm.MapGeneration;

namespace Realm.Client.Services.MapGeneration;

public class TerrainImageImportResult
{
	public bool Success { get; init; }

	public string Message { get; init; } = string.Empty;

	public string Warning { get; init; } = string.Empty;

	public int PropCount { get; init; }
}

public class TerrainImageImporter
{
	private const float LiquidDeepColourWeight = 0.4f;
	private const float PoorMatchWarningShare = 0.01f;

	private static readonly string[] TreeKeywords = { "tree", "palm", "conifer", "oak", "pine", "bush" };
	private static readonly string[] NatureKeywords = { "fern", "flower", "mushroom", "grass", "reed", "bamboo", "vine" };
	private static readonly string[] RockKeywords = { "rock", "boulder", "stone", "crystal", "ore", "rubble" };
	private static readonly string[] StructureKeywords = { "column", "pillar", "statue", "wall", "gate", "tower", "altar", "shrine", "ruin", "crate", "barrel", "fence" };

	public TerrainImageImportResult Import(IEditorAPI editorApi, string imagePath)
	{
		if (!TryLoadImage(imagePath, out MinimapImage? image, out string decodeError))
		{
			return new TerrainImageImportResult { Success = false, Message = decodeError };
		}

		MapGenerationPalette palette = BuildPalette(editorApi);
		if (palette.IsEmpty)
		{
			return new TerrainImageImportResult { Success = false, Message = TranslationServer.Translate("The workspace has no terrain textures to paint with.") };
		}

		editorApi.ResetMapToBlank();

		TerrainGridInfo gridInfo = editorApi.GetTerrainGridInfo();
		if (gridInfo.Width <= 0 || gridInfo.Depth <= 0)
		{
			return new TerrainImageImportResult { Success = false, Message = TranslationServer.Translate("The editor has no terrain grid to import into.") };
		}

		PropCatalog catalog = BuildCatalog(editorApi);
		var options = new TerrainReconstructionOptions
		{
			Width = gridInfo.Width,
			Depth = gridInfo.Depth,
			QuadSize = gridInfo.QuadSize,
			TierHeight = gridInfo.TierHeight,
			Seed = DeterministicSeed.HashText(imagePath)
		};

		ReconstructedTerrain terrain = MinimapTerrainReconstructor.Reconstruct(image, palette, catalog, options);
		if (!editorApi.ApplyReconstructedTerrain(
			    terrain.Width,
			    terrain.Depth,
			    terrain.VertexHeights,
			    terrain.SplatIndices,
			    terrain.CliffSplatIndices,
			    terrain.WaterModes,
			    terrain.WaterSurfaceHeights,
			    terrain.WaterProfileIndices))
		{
			return new TerrainImageImportResult { Success = false, Message = TranslationServer.Translate("The imported terrain did not match the editor grid.") };
		}

		int propCount = PlaceProps(editorApi, terrain);
		EditorOperationResult pathing = editorApi.ApplyAutomaticPathing();
		if (!pathing.Success)
		{
			return new TerrainImageImportResult { Success = false, Message = pathing.Error };
		}

		editorApi.ResetWorkspaceFileWatchTimestamps();
		editorApi.RefreshEditorAfterTerrainChange(true);
		editorApi.MarkDocumentModified();

		string warning = BuildMatchWarning(terrain);
		string successMessage = TranslationServer.Translate("Terrain imported from minimap image successfully!");
		return new TerrainImageImportResult
		{
			Success = true,
			Message = string.IsNullOrEmpty(warning) ? successMessage : successMessage + " " + warning,
			Warning = warning,
			PropCount = propCount
		};
	}

	private static string BuildMatchWarning(ReconstructedTerrain terrain)
	{
		if (terrain.MatchedCellCount <= 0 || terrain.PoorlyMatchedCellCount <= 0)
		{
			return string.Empty;
		}

		float share = terrain.PoorlyMatchedCellCount / (float)terrain.MatchedCellCount;
		if (share < PoorMatchWarningShare)
		{
			return string.Empty;
		}

		int percent = Math.Clamp((int)MathF.Round(share * 100f), 1, 100);
		return string.Format(
			TranslationServer.Translate("About {0}% of the imported area has no closely matching texture or liquid profile, so it was painted with the nearest colour available. Import more terrain textures or liquid profiles, then import the image again for a closer result."),
			percent);
	}

	private static int PlaceProps(IEditorAPI editorApi, ReconstructedTerrain terrain)
	{
		int placed = 0;
		for (int propIndex = 0; propIndex < terrain.Props.Count; propIndex++)
		{
			GeneratedProp prop = terrain.Props[propIndex];
			if (editorApi.PlaceProp(prop.TemplateId, prop.X, prop.Y, prop.Z, prop.RotationY, prop.Scale))
			{
				placed++;
			}
		}

		return placed;
	}

	private static MapGenerationPalette BuildPalette(IEditorAPI editorApi)
	{
		var palette = new MapGenerationPalette();
		var library = new MinimapTextureLibrary();
		TerrainTextureInfo[] textures = editorApi.GetTerrainTextureInfo();
		for (int textureIndex = 0; textureIndex < textures.Length; textureIndex++)
		{
			TerrainTextureInfo texture = textures[textureIndex];
			if (string.IsNullOrWhiteSpace(texture.TexturePath))
			{
				continue;
			}

			var source = new MapTextureSource(texture.SwatchIndex, texture.Name, texture.TexturePath, 4f, 1f, 1f, 1f, 1f, 0);
			MinimapTexture sampled = library.Get(source);
			palette.Add(texture.SwatchIndex, texture.Name, 0, sampled.AverageRed, sampled.AverageGreen, sampled.AverageBlue);
		}

		WaterProfileInfo[] profiles = editorApi.GetWaterProfiles();
		for (int profileIndex = 0; profileIndex < profiles.Length; profileIndex++)
		{
			WaterProfileInfo profile = profiles[profileIndex];
			(float shallowRed, float shallowGreen, float shallowBlue) = MapTextureSource.ParseTint(profile.ShallowColorHex);
			(float deepRed, float deepGreen, float deepBlue) = MapTextureSource.ParseTint(profile.DeepColorHex);
			palette.AddLiquid(
				profile.ProfileIndex,
				profile.Name,
				shallowRed * (1f - LiquidDeepColourWeight) + deepRed * LiquidDeepColourWeight,
				shallowGreen * (1f - LiquidDeepColourWeight) + deepGreen * LiquidDeepColourWeight,
				shallowBlue * (1f - LiquidDeepColourWeight) + deepBlue * LiquidDeepColourWeight);
		}

		return palette;
	}

	private static PropCatalog BuildCatalog(IEditorAPI editorApi)
	{
		var catalog = new PropCatalog();
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		AddIds(editorApi, catalog, seen, editorApi.ResolvePropAssetIds(TreeKeywords, true));
		AddIds(editorApi, catalog, seen, editorApi.ResolvePropAssetIds(NatureKeywords, false));
		AddIds(editorApi, catalog, seen, editorApi.ResolvePropAssetIds(RockKeywords, false));
		AddIds(editorApi, catalog, seen, editorApi.ResolvePropAssetIds(StructureKeywords, false));
		if (catalog.IsEmpty)
		{
			AddIds(editorApi, catalog, seen, editorApi.ResolvePropAssetIds(new[] { string.Empty }, false));
		}

		return catalog;
	}

	private static void AddIds(IEditorAPI editorApi, PropCatalog catalog, HashSet<string> seen, List<string> templateIds)
	{
		for (int templateIndex = 0; templateIndex < templateIds.Count; templateIndex++)
		{
			string templateId = templateIds[templateIndex];
			if (string.IsNullOrWhiteSpace(templateId) || !seen.Add(templateId))
			{
				continue;
			}

			catalog.Add(templateId, templateId, 1f, editorApi.GetPropModelPath(templateId));
		}
	}

	private static bool TryLoadImage(string imagePath, out MinimapImage? image, out string error)
	{
		image = null;
		error = string.Empty;

		if (string.IsNullOrWhiteSpace(imagePath) || !System.IO.File.Exists(imagePath))
		{
			error = TranslationServer.Translate("The selected image file could not be found.");
			return false;
		}

		try
		{
			image = MinimapImage.FromFile(imagePath);
			return true;
		}
		catch (Exception exception)
		{
			error = string.Format(TranslationServer.Translate("The selected image could not be decoded: {0}"), exception.Message);
			return false;
		}
	}
}
