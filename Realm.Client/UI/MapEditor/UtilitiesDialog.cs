using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Services;
using Realm.Client.Utils;
using Realm.Shared.Generation.Workflows;

namespace Realm.Client.UI.MapEditor;

[GlobalClass]
public partial class UtilitiesDialog : FloatingDialogBase
{
	public UtilitiesDialog() { }

	public interface IUtilityOperation
	{
		string Name { get; }
		string Title { get; }
		string Description { get; }
		string Icon { get; }
		bool ReloadMapAfterExecution { get; }
		Control? CreateConfigurationControl();
		Task ExecuteAsync(IProgress<(double Progress, string Status)> progress);
	}

	public class AutoFillAssetsUtilityOperation : IUtilityOperation
	{
		public string Name => "Auto-Fill Missing Assets";
		public string Title => TranslationServer.Translate("Auto-Fill Missing Assets");
		public string Description => TranslationServer.Translate("Scans the active map's metadata templates and queries the local Content Addressable Storage (CAS) asset index to randomly assign matching models, textures, animations, and audio clips to templates with missing asset references.");
		public string Icon => UnicodeIcons.DICE;
		public bool ReloadMapAfterExecution => false;

		private CheckBox _chkOnlyFillEmpty = null!;

		public Control CreateConfigurationControl()
		{
			var container = new VBoxContainer();
			container.Name = "Container_VBoxContainer";
			container.AddThemeConstantOverride("separation", 8);

			var lblConfigHeader = new Label();
			lblConfigHeader.Name = "LblConfigHeader_Label";
			lblConfigHeader.Text = TranslationServer.Translate("CONFIGURATION");
			lblConfigHeader.AddThemeColorOverride("font_color", UIStyle.ColorGold);
			lblConfigHeader.AddThemeFontSizeOverride("font_size", 12);
			container.AddChild(lblConfigHeader);

			_chkOnlyFillEmpty = new CheckBox();
			_chkOnlyFillEmpty.Name = "ChkOnlyFillEmpty_CheckBox";
			_chkOnlyFillEmpty.Text = TranslationServer.Translate("Only fill empty fields (preserve existing assignments)");
			_chkOnlyFillEmpty.ButtonPressed = true;
			_chkOnlyFillEmpty.AddThemeFontSizeOverride("font_size", 11);
			_chkOnlyFillEmpty.TooltipText = TranslationServer.Translate("When checked, templates that already have valid asset assignments will not be changed. When unchecked, existing assignments are re-rolled.");
			container.AddChild(_chkOnlyFillEmpty);

			return container;
		}

		public async Task ExecuteAsync(IProgress<(double Progress, string Status)> progress)
		{
			bool overwriteExisting = _chkOnlyFillEmpty != null && !_chkOnlyFillEmpty.ButtonPressed;
			await Task.Run(() =>
			{
				GameContext.EditorService.AssignRandomAssetsToTemplates(overwriteExisting, (current, total, slug) =>
				{
					double pct = total > 0 ? (double)current / total * 100.0 : 0.0;
					string status = !string.IsNullOrEmpty(slug)
						? $"{TranslationServer.Translate("Processing")}: {slug} ({current}/{total})"
						: $"{TranslationServer.Translate("Completed")}: {total}/{total}";
					progress?.Report((pct, status));
				});
			});
		}
	}

	public class PruneUnusedAssetsUtilityOperation : IUtilityOperation
	{
		public string Name => "Prune Unused Assets";
		public string Title => TranslationServer.Translate("Prune Unused Assets");
		public string Description => TranslationServer.Translate("Removes manifest.json entries for asset files that no longer exist and for assets that are not referenced by any template in metadata.json.");
		public string Icon => UnicodeIcons.TRASH;
		public bool ReloadMapAfterExecution => true;

		public Control? CreateConfigurationControl()
		{
			return null;
		}

		public Task ExecuteAsync(IProgress<(double Progress, string Status)> progress)
		{
			progress?.Report((10.0, TranslationServer.Translate("Removing non-existent and unreferenced assets...")));

			string workspacePath = GetWorkspacePath();
			MapAssetHelper.PruneNonExistentAssetsFromManifest(workspacePath);
			MapAssetHelper.PruneUnusedAssetsFromManifest(workspacePath);

			progress?.Report((100.0, TranslationServer.Translate("Pruned non-existent and unreferenced assets.")));
			return Task.CompletedTask;
		}
	}

	public class CleanTerrainHiddenDataUtilityOperation : IUtilityOperation
	{
		public string Name => "Clean Terrain Hidden Data";
		public string Title => TranslationServer.Translate("Clean Terrain Hidden Data");
		public string Description => TranslationServer.Translate("Resets hidden terrain data to canonical defaults without changing the visible terrain: cliff textures hidden under flat ground, ground textures hidden beneath cliff faces, unused splat slots, water profile and height data on dry cells, water heights that fall back to the default depth, clamped height or fractional encoded values, and unused image channels. Unsaved changes are saved before cleaning.");
		public string Icon => UnicodeIcons.BRUSH_ALT;
		public bool ReloadMapAfterExecution => true;

		public Control? CreateConfigurationControl()
		{
			return null;
		}

		public async Task ExecuteAsync(IProgress<(double Progress, string Status)> progress)
		{
			string workspacePath = GetWorkspacePath();
			if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath))
			{
				throw new InvalidOperationException("The editor has no map folder to clean up.");
			}

			if (GameContext.Host == null)
			{
				throw new InvalidOperationException("The editor has no map open to clean up.");
			}

			if (GameContext.Host.EditorHasUnsavedChanges)
			{
				progress?.Report((2.0, TranslationServer.Translate("Saving current map...")));
				GameContext.Host.SaveMapToFile(Path.Combine(workspacePath, "terrain.json"), performReload: false);
				GameContext.Host.EditorHasUnsavedChanges = false;
			}

			await Task.Run(() => TerrainHiddenDataCleaner.CleanFolder(workspacePath, progress));
		}
	}

	public class MassGenerateAlternateAssetsUtilityOperation : IUtilityOperation
	{
		public string Name => "Mass Generate Alternate Assets";
		public string Title => TranslationServer.Translate("Mass Generate Alternate Assets");
		public string Description => TranslationServer.Translate("Builds a prompt from every template in the map that references an existing asset and queues alternate asset generations for it. Each alternate is stored in the local generated asset library without importing it into the map, so it can be reviewed in Asset Variations.");
		public string Icon => UnicodeIcons.ROTATE;
		public bool ReloadMapAfterExecution => false;

		private SpinBox _spinVersionCount = null!;

		public Control CreateConfigurationControl()
		{
			var container = new VBoxContainer();
			container.Name = "Container_VBoxContainer";
			container.AddThemeConstantOverride("separation", 8);

			var lblConfigHeader = new Label();
			lblConfigHeader.Name = "LblConfigHeader_Label";
			lblConfigHeader.Text = TranslationServer.Translate("CONFIGURATION");
			lblConfigHeader.AddThemeColorOverride("font_color", UIStyle.ColorGold);
			lblConfigHeader.AddThemeFontSizeOverride("font_size", 12);
			container.AddChild(lblConfigHeader);

			var lblCount = new Label();
			lblCount.Name = "LblVersionCount_Label";
			lblCount.Text = TranslationServer.Translate("Number of separate versions to generate per asset:");
			lblCount.AddThemeFontSizeOverride("font_size", 11);
			container.AddChild(lblCount);

			_spinVersionCount = new SpinBox();
			_spinVersionCount.Name = "SpinVersionCount_SpinBox";
			_spinVersionCount.MinValue = 1;
			_spinVersionCount.MaxValue = 20;
			_spinVersionCount.Step = 1;
			_spinVersionCount.Value = 1;
			_spinVersionCount.Rounded = true;
			_spinVersionCount.AllowGreater = false;
			_spinVersionCount.AllowLesser = false;
			_spinVersionCount.CustomMinimumSize = new Vector2(140, 28);
			_spinVersionCount.AddThemeFontSizeOverride("font_size", 11);
			container.AddChild(_spinVersionCount);

			return container;
		}

		public Task ExecuteAsync(IProgress<(double Progress, string Status)> progress)
		{
			string workspacePath = GetWorkspacePath();
			if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath))
			{
				throw new InvalidOperationException("The editor has no map folder to process.");
			}

			int versionCount = _spinVersionCount != null ? Math.Clamp((int)_spinVersionCount.Value, 1, 20) : 1;
			progress?.Report((2.0, TranslationServer.Translate("Collecting template asset references...")));
			IReadOnlyList<AlternateGenerationTarget> targets = AssetAlternateGenerationService.BuildMassGenerationTargets(workspacePath);
			if (targets.Count == 0)
			{
				progress?.Report((100.0, TranslationServer.Translate("No referenced assets with supported workflows were found.")));
				return Task.CompletedTask;
			}

			string mapName = AssetWorkflowService.ResolveMapName(workspacePath);
			int total = targets.Count * versionCount;
			int processed = 0;
			int queued = 0;
			foreach (AlternateGenerationTarget target in targets)
			{
				if (string.Equals(target.WorkflowKind, AssetWorkflowKinds.Animation, StringComparison.Ordinal))
				{
					processed += versionCount;
					continue;
				}

				string baseName = AssetFinalizeService.NormalizeAssetName(Path.GetFileNameWithoutExtension(target.ReferenceFileName), "asset");
				for (int version = 1; version <= versionCount; version++)
				{
					string assetName = $"{baseName}_alt_{version}";
					string itemId;
					if (string.Equals(target.WorkflowKind, AssetWorkflowKinds.Reference3D, StringComparison.Ordinal))
					{
						ReferenceAssetKind assetKind = target.ReferenceAssetKind;
						bool riggedHumanoid = assetKind == ReferenceAssetKind.Character;
						bool applyPlayerColor = assetKind is ReferenceAssetKind.Character or ReferenceAssetKind.Building;
						string rigMode = assetKind == ReferenceAssetKind.Character ? "Humanoid" : "None";
						itemId = AssetWorkflowService.QueueReference3DWorkflow(
							workspacePath,
							mapName,
							assetKind,
							null,
							target.Prompt,
							riggedHumanoid,
							applyPlayerColor,
							"#FF00FF",
							assetName,
							null,
							1024,
							1024,
							WorkflowJobPriority.Foreground,
							promptOptionSelections: null,
							rigMode: rigMode,
							regenerateReferenceAssetBlake3: target.ReferenceBlake3);
					}
					else
					{
						itemId = AssetWorkflowService.QueueGenericWorkflow(
							target.WorkflowKind,
							target.Prompt,
							target.Variant,
							workspacePath,
							mapName,
							WorkflowJobPriority.Foreground,
							existingItemId: null,
							assetName: assetName,
							regenerateReferenceAssetBlake3: target.ReferenceBlake3);
					}
					if (!string.IsNullOrEmpty(itemId)) queued++;
					processed++;
					progress?.Report((processed * 100.0 / total, string.Format(TranslationServer.Translate("Queued alternate generation {0}/{1}: {2}"), processed, total, assetName)));
				}
			}

			progress?.Report((100.0, string.Format(TranslationServer.Translate("Queued {0} alternate asset generations."), queued)));
			return Task.CompletedTask;
		}
	}

	private static string GetWorkspacePath()
	{
		if (!string.IsNullOrEmpty(GameContext.EditorService._editingDirectory))
		{
			return GameContext.EditorService._editingDirectory;
		}

		return MapWorkspaceService.GetActiveWorkspacePath();
	}

	private readonly List<IUtilityOperation> _operations = new();
	private IUtilityOperation _selectedOperation = null!;

	private VBoxContainer _sidebarVBox = null!;
	private Label _lblDetailTitle = null!;
	private Label _lblDetailDescription = null!;
	private VBoxContainer _configContainer = null!;
	private VBoxContainer _progressContainer = null!;
	private Label _lblProgressStatus = null!;
	private ProgressBar _progressBar = null!;
	private Button _btnAssetVariations = null!;
	private Button _btnRunUtility = null!;
	private Button _btnCloseFooter = null!;
	private readonly List<Button> _operationButtons = new();
	private bool _isRunning = false;

	public UtilitiesDialog(MapEditorHUD hud)
		: base(hud, TranslationServer.Translate("Map Utilities & Maintenance"), new Vector2(720, 560))
	{
		RegisterOperations();
		BuildControls();
	}

	private void RegisterOperations()
	{
		_operations.Add(new AutoFillAssetsUtilityOperation());
		_operations.Add(new PruneUnusedAssetsUtilityOperation());
		_operations.Add(new CleanTerrainHiddenDataUtilityOperation());
		_operations.Add(new MassGenerateAlternateAssetsUtilityOperation());
	}

	private void BuildControls()
	{
		ApplyButton.Visible = false;
		CancelButton.Visible = false;

		var splitHBox = new HBoxContainer();
		splitHBox.Name = "SplitHBox_HBoxContainer";
		splitHBox.AddThemeConstantOverride("separation", 12);
		splitHBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		splitHBox.SizeFlagsVertical = SizeFlags.ExpandFill;
		BodyContainer.AddChild(splitHBox);

		var leftPanel = new PanelContainer();
		leftPanel.Name = "LeftPanel_PanelContainer";
		leftPanel.CustomMinimumSize = new Vector2(210, 0);
		leftPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
		leftPanel.AddThemeStyleboxOverride("panel", UIStyle.CreateLightInnerPanel());
		splitHBox.AddChild(leftPanel);

		var leftVBox = new VBoxContainer();
		leftVBox.Name = "LeftVBox_VBoxContainer";
		leftVBox.AddThemeConstantOverride("separation", 8);
		leftPanel.AddChild(leftVBox);

		var lblSidebarTitle = new Label();
		lblSidebarTitle.Name = "LblSidebarTitle_Label";
		lblSidebarTitle.Text = TranslationServer.Translate("OPERATIONS");
		lblSidebarTitle.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		lblSidebarTitle.AddThemeFontSizeOverride("font_size", 12);
		leftVBox.AddChild(lblSidebarTitle);

		var scrollSidebar = new ScrollContainer();
		scrollSidebar.Name = "ScrollSidebar_ScrollContainer";
		scrollSidebar.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		scrollSidebar.SizeFlagsVertical = SizeFlags.ExpandFill;
		scrollSidebar.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
		leftVBox.AddChild(scrollSidebar);

		_sidebarVBox = new VBoxContainer();
		_sidebarVBox.Name = "SidebarVBox_VBoxContainer";
		_sidebarVBox.AddThemeConstantOverride("separation", 4);
		_sidebarVBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		scrollSidebar.AddChild(_sidebarVBox);

		var rightPanel = new PanelContainer();
		rightPanel.Name = "RightPanel_PanelContainer";
		rightPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		rightPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
		rightPanel.AddThemeStyleboxOverride("panel", UIStyle.CreateLightInnerPanel());
		splitHBox.AddChild(rightPanel);

		var rightScroll = new ScrollContainer();
		rightScroll.Name = "RightScroll_ScrollContainer";
		rightScroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		rightScroll.SizeFlagsVertical = SizeFlags.ExpandFill;
		rightScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
		rightPanel.AddChild(rightScroll);

		var rightVBox = new VBoxContainer();
		rightVBox.Name = "RightVBox_VBoxContainer";
		rightVBox.AddThemeConstantOverride("separation", 12);
		rightVBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		rightScroll.AddChild(rightVBox);

		_lblDetailTitle = new Label();
		_lblDetailTitle.Name = "LblDetailTitle_Label";
		_lblDetailTitle.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		_lblDetailTitle.AddThemeFontSizeOverride("font_size", 15);
		rightVBox.AddChild(_lblDetailTitle);

		_lblDetailDescription = new Label();
		_lblDetailDescription.Name = "LblDetailDescription_Label";
		_lblDetailDescription.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		_lblDetailDescription.AddThemeFontSizeOverride("font_size", 11);
		_lblDetailDescription.AutowrapMode = TextServer.AutowrapMode.Word;
		_lblDetailDescription.CustomMinimumSize = new Vector2(400, 0);
		_lblDetailDescription.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		rightVBox.AddChild(_lblDetailDescription);

		var disclaimerPanel = new PanelContainer();
		disclaimerPanel.Name = "DisclaimerPanel_PanelContainer";
		disclaimerPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		disclaimerPanel.AddThemeStyleboxOverride("panel", UIStyle.CreateCardPlate(
			new Color(0.28f, 0.16f, 0.08f, 0.85f), new Color(0.85f, 0.55f, 0.2f, 0.95f), 1, 4, 12, 12, 8, 8));

		var disclaimerHBox = new HBoxContainer();
		disclaimerHBox.Name = "DisclaimerHBox_HBoxContainer";
		disclaimerHBox.AddThemeConstantOverride("separation", 8);
		disclaimerPanel.AddChild(disclaimerHBox);

		var lblWarnIcon = new Label();
		lblWarnIcon.Name = "LblWarnIcon_Label";
		lblWarnIcon.Text = "⚠️";
		lblWarnIcon.AddThemeFontSizeOverride("font_size", 14);
		disclaimerHBox.AddChild(lblWarnIcon);

		var lblDisclaimer = new Label();
		lblDisclaimer.Name = "LblDisclaimer_Label";
		lblDisclaimer.Text = TranslationServer.Translate("Safety Notice: Bulk utility operations modify map files directly. Commit to Git or make a backup copy before executing bulk modifications.");
		lblDisclaimer.AddThemeFontSizeOverride("font_size", 10);
		lblDisclaimer.AddThemeColorOverride("font_color", new Color(0.95f, 0.85f, 0.65f));
		lblDisclaimer.AutowrapMode = TextServer.AutowrapMode.Word;
		lblDisclaimer.CustomMinimumSize = new Vector2(360, 0);
		lblDisclaimer.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		disclaimerHBox.AddChild(lblDisclaimer);

		rightVBox.AddChild(disclaimerPanel);

		_configContainer = new VBoxContainer();
		_configContainer.Name = "ConfigContainer_VBoxContainer";
		_configContainer.AddThemeConstantOverride("separation", 8);
		_configContainer.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		rightVBox.AddChild(_configContainer);

		_progressContainer = new VBoxContainer();
		_progressContainer.Name = "ProgressContainer_VBoxContainer";
		_progressContainer.AddThemeConstantOverride("separation", 6);
		_progressContainer.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_progressContainer.Visible = false;

		_lblProgressStatus = new Label();
		_lblProgressStatus.Name = "LblProgressStatus_Label";
		_lblProgressStatus.AddThemeFontSizeOverride("font_size", 11);
		_lblProgressStatus.AddThemeColorOverride("font_color", UIStyle.ColorCyanGlow);
		_progressContainer.AddChild(_lblProgressStatus);

		_progressBar = UIStyle.CreateProgressBar(0f, 22f);
		_progressBar.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_progressContainer.AddChild(_progressBar);

		rightVBox.AddChild(_progressContainer);

		var faFont = Hud?.GetFontAwesomeFont();
		_btnAssetVariations = new Button();
		_btnAssetVariations.Name = "BtnAssetVariations_Button";
		_btnAssetVariations.Set("icon_max_width", 0);
		_btnAssetVariations.Text = $"{UnicodeIcons.ROTATE} " + TranslationServer.Translate("Asset Variations");
		_btnAssetVariations.TooltipText = TranslationServer.Translate("Review generated alternate assets and replace the current map asset");
		_btnAssetVariations.CustomMinimumSize = new Vector2(160, 30);
		_btnAssetVariations.FocusMode = FocusModeEnum.None;
		if (faFont != null) _btnAssetVariations.AddThemeFontOverride("font", faFont);
		_btnAssetVariations.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		_btnAssetVariations.Pressed += () => Hud?.OpenAssetVariationsDialog();
		FooterHBox.AddChild(_btnAssetVariations);

		_btnRunUtility = new Button();
		_btnRunUtility.Name = "BtnRunUtility_Button";
		_btnRunUtility.Set("icon_max_width", 0);
		_btnRunUtility.Text = $"{UnicodeIcons.PLAY} " + TranslationServer.Translate("Run Utility");
		_btnRunUtility.CustomMinimumSize = new Vector2(130, 30);
		_btnRunUtility.FocusMode = FocusModeEnum.None;
		if (faFont != null) _btnRunUtility.AddThemeFontOverride("font", faFont);
		_btnRunUtility.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		_btnRunUtility.Pressed += OnRunUtilityPressed;
		FooterHBox.AddChild(_btnRunUtility);

		_btnCloseFooter = new Button();
		_btnCloseFooter.Name = "BtnCloseFooter_Button";
		_btnCloseFooter.Set("icon_max_width", 0);
		_btnCloseFooter.Text = TranslationServer.Translate("CLOSE");
		_btnCloseFooter.CustomMinimumSize = new Vector2(90, 30);
		_btnCloseFooter.FocusMode = FocusModeEnum.None;
		_btnCloseFooter.Pressed += OnClosePressed;
		FooterHBox.AddChild(_btnCloseFooter);

		PopulateSidebar();
		if (_operations.Count > 0)
		{
			SelectOperation(_operations[0]);
		}
	}

	private void PopulateSidebar()
	{
		_operationButtons.Clear();
		foreach (var child in _sidebarVBox.GetChildren())
		{
			child.QueueFree();
		}

		var faFont = Hud?.GetFontAwesomeFont();
		for (int i = 0; i < _operations.Count; i++)
		{
			var op = _operations[i];
			var btn = CreateDialogButton();
			btn.Text = $"{op.Icon} {op.Title}";
			btn.Alignment = HorizontalAlignment.Left;
			btn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			btn.CustomMinimumSize = new Vector2(0, 32);
			btn.FocusMode = FocusModeEnum.None;
			btn.AddThemeFontSizeOverride("font_size", 11);
			if (faFont != null) btn.AddThemeFontOverride("font", faFont);

			btn.Pressed += () => SelectOperation(op);
			_sidebarVBox.AddChild(btn);
			_operationButtons.Add(btn);
		}
	}

	private void SelectOperation(IUtilityOperation operation)
	{
		if (_isRunning) return;

		_selectedOperation = operation;

		for (int i = 0; i < _operations.Count; i++)
		{
			var btn = _operationButtons[i];
			bool isSelected = _operations[i] == operation;
			btn.AddThemeColorOverride("font_color", isSelected ? UIStyle.ColorGold : Colors.White);
		}

		_lblDetailTitle.Text = operation.Title;
		_lblDetailDescription.Text = operation.Description;

		foreach (var child in _configContainer.GetChildren())
		{
			child.QueueFree();
		}

		var configControl = operation.CreateConfigurationControl();
		if (configControl != null)
		{
			_configContainer.AddChild(configControl);
		}

		_progressContainer.Visible = false;
	}

	private void SetRunningState(bool running)
	{
		_isRunning = running;
		_btnRunUtility.Disabled = running;
		_btnAssetVariations.Disabled = running;
		_btnCloseFooter.Disabled = running;
		CloseButton.Disabled = running;
		foreach (var btn in _operationButtons)
		{
			btn.Disabled = running;
		}

		_progressContainer.Visible = running;
	}

	private void OnClosePressed()
	{
		if (_isRunning) return;
		CloseDialog();
	}

	public override void CancelAndClose()
	{
		if (_isRunning) return;
		base.CancelAndClose();
	}

	private async void OnRunUtilityPressed()
	{
		if (_selectedOperation == null || _isRunning) return;

		string opName = _selectedOperation.Name;
		bool reloadMapAfterExecution = _selectedOperation.ReloadMapAfterExecution;
		SetRunningState(true);

		_progressBar.Value = 0;
		_lblProgressStatus.Text = $"{TranslationServer.Translate("Starting")} {opName}...";

		var progressReporter = new Progress<(double Progress, string Status)>(update =>
		{
			if (GodotObject.IsInstanceValid(this) && GodotObject.IsInstanceValid(_progressBar) && GodotObject.IsInstanceValid(_lblProgressStatus))
			{
				_progressBar.Value = Mathf.Clamp(update.Progress, 0, 100);
				_lblProgressStatus.Text = update.Status;
			}
		});

		try
		{
			await _selectedOperation.ExecuteAsync(progressReporter);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[UtilitiesDialog] The '{opName}' utility failed: {exception}");
			return;
		}
		finally
		{
			SetRunningState(false);
		}

		CloseDialog();

		if (reloadMapAfterExecution && Hud != null)
		{
			bool reloaded = await Hud.ReloadMapAfterUtilityAsync();
			if (!reloaded) return;
		}

		Hud?.RefreshAllInspectors();
		Hud?.ShowFeedback(string.Format(TranslationServer.Translate("'{0}' Operation Completed"), opName));
	}
}
