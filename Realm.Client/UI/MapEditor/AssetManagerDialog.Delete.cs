using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Animation;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.EditorAPI;
using Realm.Shared.Audio;
using Realm.Shared.Metadata;
using Realm.Shared.Textures;
using Realm.Client.Utils;

namespace Realm.Client.UI.MapEditor;

public partial class AssetManagerDialog
{
	private void OnDeleteAssetClicked()
	{
		if (_selectedAsset == null) return;

		string wsPath = GetWorkspacePath();
		string assetFileName = _selectedAsset.FileName;
		string categoryKey = _selectedAsset.AssetType?.ToCanonicalString() ?? "Prop";

		var orphanedObjects = FindOrphanedObjectsInMetadata(wsPath, assetFileName);

		if (orphanedObjects.Count > 0)
		{
			string objectListStr = string.Join("\n • ", orphanedObjects.Take(8));
			if (orphanedObjects.Count > 8)
			{
				objectListStr += "\n • " + string.Format(TranslationServer.Translate("... and {0} more"), orphanedObjects.Count - 8);
			}

			string warningMessage = string.Format(
				TranslationServer.Translate("Warning: Asset '{0}' is referenced by {1} object(s) in metadata.json:\n\n • {2}\n\nDeleting this asset from manifest.json will orphan these objects. Are you sure you want to proceed?"),
				assetFileName, orphanedObjects.Count, objectListStr);

			Hud?.ShowConfirmationDialog(
				warningMessage,
				() => ExecuteDeleteAsset(wsPath, categoryKey, assetFileName),
				confirmText: TranslationServer.Translate("DELETE ANYWAY"),
				cancelText: TranslationServer.Translate("CANCEL")
			);
		}
		else
		{
			string confirmMessage = string.Format(TranslationServer.Translate("Are you sure you want to remove asset '{0}' from manifest.json?"), assetFileName);
			Hud?.ShowConfirmationDialog(
				confirmMessage,
				() => ExecuteDeleteAsset(wsPath, categoryKey, assetFileName),
				confirmText: TranslationServer.Translate("DELETE"),
				cancelText: TranslationServer.Translate("CANCEL")
			);
		}
	}

	private List<string> FindOrphanedObjectsInMetadata(string wsPath, string assetFileName)
	{
		var orphans = new List<string>();

		try
		{
			if (!GameContext.MetadataService.TryLoadMetadata(wsPath, out MapMetadata metadata)) return orphans;

			string cleanName = Path.GetFileName(assetFileName);
			string cleanNoExt = Path.GetFileNameWithoutExtension(assetFileName);

			CheckTemplatesForOrphans(metadata.Templates, cleanName, cleanNoExt, orphans);
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[AssetManagerDialog] FindOrphanedObjectsInMetadata error: {ex.Message}");
		}

		return orphans;
	}

	private static void CheckTemplatesForOrphans(TemplateContainer? templates, string cleanName, string cleanNoExt, List<string> orphans)
	{
		if (templates == null) return;

		CheckListForOrphans(templates.Units, "Unit", cleanName, cleanNoExt, orphans);
		CheckListForOrphans(templates.Buildings, "Building", cleanName, cleanNoExt, orphans);
		CheckListForOrphans(templates.Resources, "Resource", cleanName, cleanNoExt, orphans);
		CheckListForOrphans(templates.Props, "Prop", cleanName, cleanNoExt, orphans);
		CheckListForOrphans(templates.Attachments, "Attachment", cleanName, cleanNoExt, orphans);
		CheckListForOrphans(templates.Weapons, "Weapon", cleanName, cleanNoExt, orphans);
		CheckListForOrphans(templates.Abilities, "Ability", cleanName, cleanNoExt, orphans);
	}

	private static void CheckListForOrphans<T>(List<T>? items, string label, string cleanName, string cleanNoExt, List<string> orphans) where T : class
	{
		if (items == null) return;

		foreach (T item in items)
		{
			if (!IsObjectOrphaned(item, cleanName, cleanNoExt)) continue;

			orphans.Add($"{label}: {GetObjectName(item)}");
		}
	}

	private static string GetObjectName(object template)
	{
		string? templateId = TemplateObjectLocator.GetTemplateId(template);
		return string.IsNullOrWhiteSpace(templateId) ? "Unknown" : templateId;
	}

	private static bool IsObjectOrphaned(object template, string cleanName, string cleanNoExt)
	{
		foreach (PropertyInfo property in template.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
		{
			if (!property.CanRead || property.PropertyType != typeof(string)) continue;
			if (MatchString(property.GetValue(template) as string, cleanName, cleanNoExt)) return true;
		}

		return false;
	}

	private static bool MatchString(string? val, string cleanName, string cleanNoExt)
	{
		if (string.IsNullOrWhiteSpace(val)) return false;
		string v = val.Trim();
		return string.Equals(v, cleanName, StringComparison.OrdinalIgnoreCase) ||
		       string.Equals(v, cleanNoExt, StringComparison.OrdinalIgnoreCase) ||
		       string.Equals(Path.GetFileName(v), cleanName, StringComparison.OrdinalIgnoreCase) ||
		       string.Equals(Path.GetFileNameWithoutExtension(v), cleanNoExt, StringComparison.OrdinalIgnoreCase);
	}

	private void ExecuteDeleteAsset(string wsPath, string categoryKey, string assetFileName)
	{
		try
		{
			MapAssetHelper.RemoveManifestAsset(wsPath, categoryKey, assetFileName);

			string subFolder = GetAssetSubFolder(categoryKey, categoryKey.ToLowerInvariant());
			string fullPath = Path.Combine(wsPath, "Assets", subFolder, assetFileName);

			if (File.Exists(fullPath))
			{
				File.Delete(fullPath);
			}

			Hud?.ShowFeedback(string.Format(TranslationServer.Translate("Deleted asset '{0}' from manifest.json"), assetFileName));
			RefreshAssetList();
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[AssetManagerDialog] ExecuteDeleteAsset error: {ex.Message}");
			Hud?.ShowFeedback(string.Format(TranslationServer.Translate("Error deleting asset: {0}"), ex.Message));
		}
	}
}
