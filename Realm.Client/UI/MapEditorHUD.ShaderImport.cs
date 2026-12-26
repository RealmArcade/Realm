using System;
using Godot;
using Realm.Client.Services;
using Realm.Client.Utils;
using Realm.Shared.Metadata;
using Realm.Shared.Services;

namespace Realm.Client.UI;

public partial class MapEditorHUD
{
	public const string WorldScreenShaderSlot = "World";
	public const string HudScreenShaderSlot = "Hud";

	public void OpenImportWorldShaderDialog()
	{
		OpenImportScreenShaderDialog(WorldScreenShaderSlot);
	}

	public void OpenImportHudShaderDialog()
	{
		OpenImportScreenShaderDialog(HudScreenShaderSlot);
	}

	public void OpenImportScreenShaderDialog(string targetSlot)
	{
		string slotName = ScreenShaderSlotDisplayName(targetSlot);
		var error = DisplayServer.FileDialogShow(
			string.Format(TranslationServer.Translate("Select {0} Screen Shader File (.gdshader)"), slotName),
			PathUtils.GetProjectRoot(),
			string.Empty,
			false,
			DisplayServer.FileDialogMode.OpenFile,
			new[] { "*.gdshader,*.shader ; Godot Shader Files (*.gdshader, *.shader)" },
			Callable.From((bool status, string[] selectedPaths, int selectedFilterIndex) =>
			{
				if (!status || selectedPaths.Length == 0) return;
				ImportScreenShaderFromExtension(selectedPaths[0], targetSlot);
			}));

		if (error != Error.Ok)
		{
			ShowFeedback(TranslationServer.Translate("Failed to show file dialog"));
		}
	}

	public bool ImportScreenShaderFromExtension(string sourceFilePath, string targetSlot)
	{
		try
		{
			string wsPath = GameContext.EditorService._editingDirectory;
			if (string.IsNullOrWhiteSpace(wsPath))
			{
				wsPath = MapWorkspaceService.GetActiveWorkspacePath();
			}

			ScreenShaderSlot slot = string.Equals(targetSlot, HudScreenShaderSlot, StringComparison.OrdinalIgnoreCase)
				? ScreenShaderSlot.Hud
				: ScreenShaderSlot.World;

			ScreenShaderImportResult result = GameContext.MapScreenShaderImportService.ImportScreenShader(wsPath, sourceFilePath, slot);
			if (!result.Success)
			{
				GameLog.LogError($"[MapEditorHUD] Screen shader import failed: {result.ErrorMessage}");
				ShowFeedback(string.Format(TranslationServer.Translate("Failed to import shader: {0}"), result.ErrorMessage));
				return false;
			}

			InvalidateMetadataCache();
			_assetManagerDialog?.RefreshAssetListAndSelect(result.FileName);
			ShowFeedback(string.Format(TranslationServer.Translate("Imported {0} screen shader '{1}'."), ScreenShaderSlotDisplayName(targetSlot), result.RelativePath));
			return true;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[MapEditorHUD] ImportScreenShaderFromExtension error: {exception.Message}");
			ShowFeedback(string.Format(TranslationServer.Translate("Failed to import shader: {0}"), exception.Message));
			return false;
		}
	}

	public string GetWorldScreenShaderPath()
	{
		return ReadMapProperties()?.WorldShader ?? string.Empty;
	}

	public string GetHudScreenShaderPath()
	{
		return ReadMapProperties()?.HudShader ?? string.Empty;
	}

	private MapInfoMetadata? ReadMapProperties()
	{
		string wsPath = GameContext.EditorService._editingDirectory;
		if (string.IsNullOrWhiteSpace(wsPath))
		{
			wsPath = MapWorkspaceService.GetActiveWorkspacePath();
		}

		string metadataPath = System.IO.Path.Combine(wsPath, "metadata.json");
		if (!System.IO.File.Exists(metadataPath)) return null;
		return MapFileService.LoadMetadata(metadataPath).MapProperties;
	}

	private static string ScreenShaderSlotDisplayName(string targetSlot)
	{
		return string.Equals(targetSlot, HudScreenShaderSlot, StringComparison.OrdinalIgnoreCase)
			? TranslationServer.Translate("HUD")
			: TranslationServer.Translate("World");
	}
}
