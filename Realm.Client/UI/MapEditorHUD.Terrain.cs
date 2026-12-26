using System;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.Services.MapHistory;

namespace Realm.Client.UI
{
	public partial class MapEditorHUD
	{
		public int GetSelectedPathingMask()
		{
			int mask = 0;
			mask = ApplyPathingMask(mask, _chkGround, EditableTerrain.PATHING_GROUND);
			mask = ApplyPathingMask(mask, _chkFlying, EditableTerrain.PATHING_FLYING);
			mask = ApplyPathingMask(mask, _chkShallowWater, EditableTerrain.PATHING_SHALLOW_WATER);
			mask = ApplyPathingMask(mask, _chkDeepWater, EditableTerrain.PATHING_DEEP_WATER);
			mask = ApplyPathingMask(mask, _chkBuildable, EditableTerrain.PATHING_BUILDABLE);
			return mask;
		}

		private int ApplyPathingMask(int currentMask, CheckBox checkBox, int pathingFlag)
		{
			if (checkBox == null) return currentMask;
			if (!checkBox.ButtonPressed) return currentMask;
			return currentMask | pathingFlag;
		}

		public float GetSelectedWaterHeight()
		{
			if (_waterPanel?.HeightSlider == null) return 0.9f;
			return (float)_waterPanel.HeightSlider.Value;
		}

		public void SelectPaintSwatchByIndexView(int index)
		{
			var swatch = Swatches.GetButton(index);
			if (swatch == null) return;

			if (ChkApplyCliffTexture != null && ChkApplyCliffTexture.ButtonPressed && (ChkApplyGroundTexture == null || !ChkApplyGroundTexture.ButtonPressed))
			{
				SelectCliffTexture(index);
			}
			else
			{
				SelectTerrainTexture(index, swatch);
			}
		}

		/// <summary>Tutorial harness hook: selects a terrain texture swatch through the same path as a swatch click.</summary>
		public bool SelectTextureSwatchForHarness(int swatchIndex)
		{
			var swatch = Swatches.GetButton(swatchIndex);
			if (swatch == null) return false;
			SelectTerrainTexture(swatchIndex, swatch);
			GameContext.EditorService.Tools.PaintTextureIndex = swatchIndex;
			if (GameContext.Host != null && GameContext.Host.ActiveEditorTool != EditorTool.PaintTexture)
			{
				SelectToolFromHotkey(EditorTool.PaintTexture);
			}

			return true;
		}

		/// <summary>Tutorial harness hook: selects a texture swatch for block-mode height work without changing the tool.</summary>
		public bool SelectTextureSwatchKeepToolForHarness(int swatchIndex)
		{
			var swatch = Swatches.GetButton(swatchIndex);
			if (swatch == null) return false;
			GameContext.EditorService.Tools.PaintTextureIndex = swatchIndex;
			HighlightSwatch(swatch);
			UpdateTextureLabels();
			string name = TranslationServer.Translate(GameContext.EditorService.Swatches.DisplayNames[swatchIndex]);
			ShowFeedback(string.Format(TranslationServer.Translate("Selected Terrain: {0}"), name));
			return true;
		}

		public bool TryGetTextureSwatchRectForHarness(int swatchIndex, out Rect2 rect)
		{
			var swatch = Swatches.GetButton(swatchIndex);
			if (swatch != null && swatch.IsVisibleInTree())
			{
				rect = swatch.GetGlobalRect();
				return true;
			}

			rect = default;
			return false;
		}

		/// <summary>Tutorial harness hook: picks a prop in the entity palette and arms the place-prop tool.</summary>
		public bool SelectPropForHarness(string templateId)
		{
			if (_entityPaletteController == null || string.IsNullOrWhiteSpace(templateId)) return false;
			string category = templateId.StartsWith("resource/", StringComparison.OrdinalIgnoreCase) ? "Resources" : "Props";
			_entityPaletteController.SelectCategoryItemExternal(category, templateId);
			return GameContext.Host != null && GameContext.Host.ActiveEditorTool == EditorTool.PlaceProp && !string.IsNullOrWhiteSpace(GameContext.Host.ActivePlaceId);
		}

		public string GetCurrentPropCategoryForHarness() => _entityPaletteController?.CurrentCategory ?? "";

		public bool SelectPropCategoryForHarness(string category)
		{
			if (_entityPaletteController == null || string.IsNullOrWhiteSpace(category)) return false;
			_entityPaletteController.SelectCategory(category, triggerAddObject: false);
			return true;
		}

		public bool TryGetPropPaletteRectsForHarness(out Rect2 categoryRect, out Rect2 templateRect)
		{
			OptionButton? category = _entityPaletteController?.OptCategory;
			OptionButton? template = _entityPaletteController?.OptCategoryItems;
			if (category != null && template != null && category.IsVisibleInTree() && template.IsVisibleInTree())
			{
				categoryRect = category.GetGlobalRect();
				templateRect = template.GetGlobalRect();
				return true;
			}

			categoryRect = default;
			templateRect = default;
			return false;
		}

		public bool TryGetWaterControlsForHarness(out Rect2 modeRect, out Rect2 heightRect, out float minHeight, out float maxHeight)
		{
			OptionButton? mode = _waterPanel?.ModeOption;
			HSlider? slider = _waterPanel?.HeightSlider;
			if (mode != null && slider != null && mode.IsVisibleInTree() && slider.IsVisibleInTree())
			{
				modeRect = mode.GetGlobalRect();
				heightRect = slider.GetGlobalRect();
				minHeight = (float)slider.MinValue;
				maxHeight = (float)slider.MaxValue;
				return true;
			}

			modeRect = default;
			heightRect = default;
			minHeight = 0.1f;
			maxHeight = 15f;
			return false;
		}

		public bool SelectWaterProfileForHarness(byte profileIndex)
		{
			return ConfigureWaterForHarness(profileIndex, GetSelectedWaterHeight());
		}

		public bool SelectWaterHeightForHarness(float height)
		{
			return ConfigureWaterForHarness(GetSelectedWaterProfileIndex(), height);
		}

		/// <summary>Tutorial harness hook: sets the water panel's profile and height controls to the given values.</summary>
		public bool ConfigureWaterForHarness(byte profileIndex, float height)
		{
			if (_waterPanel?.ModeOption == null || _waterPanel.HeightSlider == null) return false;
			int selected = -1;
			for (int i = 0; i < _waterPanel.ModeOption.ItemCount; i++)
			{
				var meta = _waterPanel.ModeOption.GetItemMetadata(i);
				if (meta.VariantType != Variant.Type.Nil && (byte)(int)meta == profileIndex)
				{
					selected = i;
					break;
				}
			}

			if (selected < 0) selected = 0;
			_waterPanel.ModeOption.Select(selected);
			float clamped = Mathf.Clamp(Mathf.Round(height * 10f) / 10f, (float)_waterPanel.HeightSlider.MinValue, (float)_waterPanel.HeightSlider.MaxValue);
			_waterPanel.HeightSlider.Value = clamped;
			GameContext.EditorService.Tools.WaterHeight = clamped;
			GameContext.EditorService.Tools.IsWaterRemove = false;
			if (GameContext.Host != null)
			{
				GameContext.Host.ActiveWaterProfileIndex = profileIndex;
				GameContext.Host.EditorWaterMode = Realm.Ecs.Components.Terrain.WaterType.Shallow;
			}

			return true;
		}

		public void ResetToBlankMapView()
		{
			_ = CreateBlankMapAsync();
		}

		private void StartStartupMapIfPending()
		{
			if (!GameContext.SessionState.PendingNewMapOnEditorOpen) return;

			GameContext.SessionState.PendingNewMapOnEditorOpen = false;
			_ = OpenStartupMapAsync();
		}

		private async Task OpenStartupMapAsync()
		{
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

			string? previouslyOpenedFolder = GameSettings.LastOpenedFolder;

			string? folderToResume = GetMapFolderToResume();
			if (folderToResume != null && await LoadMapFolderAsync(folderToResume))
			{
				RestoreLastOpenedFolder(previouslyOpenedFolder);
				return;
			}

			string untitledDirectory = MapWorkspaceService.GetUntitledMapDirectory();
			bool untitledMapExists = File.Exists(Path.Combine(untitledDirectory, "terrain.json")) && File.Exists(Path.Combine(untitledDirectory, "metadata.json"));
			if (untitledMapExists && await LoadMapFolderAsync(untitledDirectory))
			{
				RestoreLastOpenedFolder(previouslyOpenedFolder);
				return;
			}

			await CreateBlankMapAsync();
		}

		private static string? GetMapFolderToResume()
		{
			string? folder = GameSettings.LastOpenedFolder;
			if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return null;
			if (IsSameDirectory(folder, MapWorkspaceService.GetUntitledMapDirectory())) return null;
			if (!GameContext.EditorService.IsValidMapFolder(folder)) return null;

			return folder;
		}

		private static void ClearLastOpenedFolder()
		{
			if (string.IsNullOrEmpty(GameSettings.LastOpenedFolder)) return;

			GameSettings.LastOpenedFolder = string.Empty;
			GameSettings.Save();
		}

		private static void RestoreLastOpenedFolder(string? previouslyOpenedFolder)
		{
			if (string.IsNullOrEmpty(previouslyOpenedFolder)) return;
			if (string.Equals(GameSettings.LastOpenedFolder, previouslyOpenedFolder, StringComparison.Ordinal)) return;

			GameSettings.LastOpenedFolder = previouslyOpenedFolder;
			GameSettings.Save();
		}

		private async Task CreateBlankMapAsync()
		{
			ShowFeedback(TranslationServer.Translate("Loading map..."));

			string untitledDirectory = MapWorkspaceService.GetUntitledMapDirectory();
			KeepUntitledMapInHistory(untitledDirectory);

			GameContext.EditorService.IsSyncing = true;
			try
			{
				if (!MapWorkspaceService.RebuildUntitledMapFolder(untitledDirectory, out string errorMessage))
				{
					ShowFeedback(string.Format(TranslationServer.Translate("Could not create a new map folder: {0}"), errorMessage));
					return;
				}

				ResetFolderLocations();

				bool opened = await LoadMapFolderAsync(untitledDirectory);
				ClearLastOpenedFolder();

				if (!opened)
				{
					string reason = !string.IsNullOrEmpty(_lastMapLoadFailure) ? _lastMapLoadFailure : TranslationServer.Translate("Unknown error.");
					ShowFeedback(string.Format(TranslationServer.Translate("The new map folder was created at {0} but could not be opened: {1}"), untitledDirectory, reason));
					return;
				}

				ShowFeedback(TranslationServer.Translate("Started a new untitled map. Give it a name when you save it somewhere of your own."));
			}
			finally
			{
				GameContext.EditorService.IsSyncing = false;
			}
		}

		private static void KeepUntitledMapInHistory(string untitledDirectory)
		{
			if (GameContext.Host == null) return;
			if (!File.Exists(Path.Combine(untitledDirectory, "metadata.json"))) return;

			if (IsSameDirectory(GameContext.EditorService._editingDirectory, untitledDirectory))
			{
				GameContext.Host.SaveMapToFile(Path.Combine(untitledDirectory, "terrain.json"), performReload: false);
				GameContext.Host.EditorHasUnsavedChanges = false;
			}
			else
			{
				GameContext.MapAutosaveService.FlushPendingWrites(TimeSpan.FromSeconds(3));
			}

			GameContext.MapHistoryService.CaptureVersionSynchronously(untitledDirectory, MapVersionKind.BeforeNewMap, TranslationServer.Translate("Before a new map"), untitledDirectory);
		}

		public void ViewLoadMapProperties()
		{
			GameContext.EditorService.LoadMapProperties();
			RefreshWaterSwatches();
			_mapSettingsDialog?.LoadMapProperties();
		}

		private void SelectTerrainTexture(int index, Button swatch)
		{
			if (GameContext.Host != null)
			{
				if (ChkApplyCliffTexture != null && ChkApplyCliffTexture.ButtonPressed && (ChkApplyGroundTexture == null || !ChkApplyGroundTexture.ButtonPressed))
				{
					SelectCliffTexture(index);
					return;
				}

				GameContext.EditorService.Tools.PaintTextureIndex = index;
				HighlightSwatch(swatch);

				if (!IsSwatchCompatibleTool(GameContext.Host.ActiveEditorTool))
				{
					TriggerToolSelection(EditorTool.PaintTexture, _toolPanel.TextureBrushButton);
				}

				UpdateTextureLabels();

				string name = TranslationServer.Translate(GameContext.EditorService.Swatches.DisplayNames[index]);
				ShowFeedback(string.Format(TranslationServer.Translate("Selected Terrain: {0}"), name));
			}
		}

		private void ApplyLiveLightingTuning()
		{
			if (GameContext.Terrain is EditableTerrain editableTerrain)
			{
				GameContext.EnvironmentService.ApplyLiveLightingTuning(editableTerrain);
			}
		}
	}
}