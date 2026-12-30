using System;
using System.IO;
using Godot;
using Realm.Client.Services;
using Realm.Client.Utils;
using Realm.Shared.Distribution;

namespace Realm.Client.UI.MapEditor;

public static class AlternateAssetButtonFactory
{
	public static Button CreateGenerateAlternateButton(string name, MapEditorHUD? hud, Func<(string FilePath, string? Blake3, string? Category)?> getAsset)
	{
		var button = new Button { Name = name };
		MapEditorStyle.IconButton(button, UnicodeIcons.ROTATE, TranslationServer.Translate("Generate alternate version of asset"), hud?.GetFontAwesomeFont());
		button.CustomMinimumSize = new Vector2(30, 28);
		button.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
		button.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
		button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
		button.Pressed += () =>
		{
			(string FilePath, string? Blake3, string? Category)? asset = getAsset();
			if (asset == null) return;
			OpenAlternateAssetWorkflow(hud, asset.Value.FilePath, asset.Value.Blake3, asset.Value.Category);
		};
		return button;
	}

	public static void OpenAlternateAssetWorkflow(MapEditorHUD? hud, string assetFilePath, string? blake3, string? category)
	{
		if (hud == null || string.IsNullOrWhiteSpace(assetFilePath) || !File.Exists(assetFilePath)) return;
		string resolvedCategory = string.IsNullOrWhiteSpace(category)
			? AssetAlternateGenerationService.InferCategoryFromPath(assetFilePath)
			: category!;
		if (!AssetAlternateGenerationService.TryResolveWorkflowForAsset(resolvedCategory, assetFilePath, out string workflowKind, out string referenceKindName, out _))
		{
			hud.ShowFeedback(TranslationServer.Translate("No alternate generation workflow supports this asset type."));
			return;
		}

		string normalizedBlake3 = string.IsNullOrWhiteSpace(blake3)
			? AssetAlternateGenerationService.ComputeBlake3ForFile(assetFilePath)
			: ContentAddressableStorage.NormalizeBlake3Hash(blake3!);
		if (normalizedBlake3.Length != 64)
		{
			normalizedBlake3 = AssetAlternateGenerationService.ComputeBlake3ForFile(assetFilePath);
		}

		hud.OpenAiAssetWorkflowDialogWithContext(workflowKind, assetFilePath, null, normalizedBlake3, referenceKindName);
	}
}
