using System;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.Services.Collaboration;
using Realm.Client.Utils;

namespace Realm.Client.UI.MapEditor;

public sealed record TopToolbarHooks(
	Control Owner,
	HBoxContainer? TopLeftBox,
	Action<Button> StyleTopButton,
	Action<Button, int> StyleCompactTopButton,
	Action<OptionButton> StyleOptionPopup,
	Action<Button, string, Action?, int, string> SetupButton,
	Action<Button, string, Action?, int, string> SetupOptionButton,
	Action<Button, string, Action, string> SetupIconButton,
	Func<Font?> FontAwesomeFont,
	Action UpdateMapNameHeader,
	Action OpenMapSettings,
	Action BackToHub,
	Action ToggleHelpPanel,
	Action Undo,
	Action Redo,
	Action<EditorTool, Button?> SelectTool,
	Action<Realm.Client.UI.EditorModule> SwitchModule,
	Action OpenSettingsOverlay,
	Action TestMap,
	Action OpenTestSettingsDialog,
	Action ResetAllPanelPositions,
	Action ToggleVSCode,
	Action GenerateVSCodeFiles,
	Action OpenAssetManager,
	Action OpenTemplateManager,
	Action OpenInstanceManager,
	Action OpenImportFromMap,
	Action OpenCompositeMap,
	Action OpenUtilities,
	Action OpenAiAssetWorkflow,
	Action OpenCollaboration);

public sealed class TopToolbarPanel
{
	private const int FeedbackOverlayZIndex = 2000;

	private Control? _owner;

	public Button BackToHubButton { get; private set; } = null!;
	public PanelContainer MapNameHeaderPanel { get; private set; } = null!;
	public Label MapNameLabel { get; private set; } = null!;
	public Button UndoButton { get; private set; } = null!;
	public Button RedoButton { get; private set; } = null!;
	public Button EyedropperButton { get; private set; } = null!;
	public OptionButton ModuleOption { get; private set; } = null!;
	public Button? GameSettingsButton { get; private set; }
	public Button? TestMapButton { get; private set; }
	public OptionButton? TestSettingsOption { get; private set; }
	public Button? ResetLayoutButton { get; private set; }
	public Button EditorsButton { get; private set; } = null!;
	public PopupPanel EditorsPopup { get; private set; } = null!;
	public Button? VSCodeButton { get; private set; }
	public Button AssetsManagerButton { get; private set; } = null!;
	public Button TemplateManagerButton { get; private set; } = null!;
	public Button InstanceManagerButton { get; private set; } = null!;
	public Button ImportFromMapButton { get; private set; } = null!;
	public Button CompositeMapButton { get; private set; } = null!;
	public Button UtilitiesButton { get; private set; } = null!;
	public Button AiAssetWorkflowButton { get; private set; } = null!;
	public Label AiAssetWorkflowAlertIcon { get; private set; } = null!;
	public Button CollaborationButton { get; private set; } = null!;
	public Label CollaborationStatusIcon { get; private set; } = null!;
	public Label StatusLabel { get; private set; } = null!;
	public Label FeedbackLabel { get; private set; } = null!;

	public void Build(TopToolbarHooks hooks)
	{
		_owner = hooks.Owner;
		BuildTopLeftToolbar(hooks);
	}

	public void BuildWindowChrome()
	{
		if (_owner == null) return;

		StatusLabel = _owner.GetNode<Label>("BottomCenterBar/TopBar/HBox/StatusLabel");
		FeedbackLabel = _owner.GetNode<Label>("FeedbackLabel");
		FeedbackLabel.Modulate = new Color(1, 1, 1, 0);
		FeedbackLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
		FeedbackLabel.ZIndex = FeedbackOverlayZIndex;
	}

	private void BuildTopLeftToolbar(TopToolbarHooks hooks)
	{
		BackToHubButton = hooks.Owner.GetNode<Button>("TopLeftBox/BtnBack");
		hooks.SetupButton(BackToHubButton, $"{UnicodeIcons.SIGN_OUT} " + TranslationServer.Translate("BACK TO HUB"), () => hooks.BackToHub(), 13, "Exit editor and return to game lobby");
		hooks.StyleTopButton(BackToHubButton);

		MapNameHeaderPanel = new PanelContainer();
		MapNameHeaderPanel.Name = "MapNameHeaderPanel";
		MapNameHeaderPanel.AddThemeStyleboxOverride("panel", UIStyle.CreateLightInnerPanel());
		MapNameHeaderPanel.CustomMinimumSize = new Vector2(160, 32);
		MapNameHeaderPanel.MouseFilter = Control.MouseFilterEnum.Stop;
		MapNameHeaderPanel.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
		MapNameHeaderPanel.TooltipText = TranslationServer.Translate("Click to open Map Settings");
		MapNameHeaderPanel.GuiInput += (ev) =>
		{
			if (ev is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
			{
				hooks.OpenMapSettings();
			}
		};

		var mapNameHBox = new HBoxContainer();
		mapNameHBox.Name = "MapNameHBox_HBoxContainer";
		mapNameHBox.Alignment = BoxContainer.AlignmentMode.Center;
		mapNameHBox.AddThemeConstantOverride("separation", 6);
		MapNameHeaderPanel.AddChild(mapNameHBox);

		MapNameLabel = new Label();
		MapNameLabel.Name = "LblMapNameHeader";
		MapNameLabel.Text = "";
		MapNameLabel.AddThemeFontSizeOverride("font_size", 12);
		MapNameLabel.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		MapNameLabel.HorizontalAlignment = HorizontalAlignment.Center;
		MapNameLabel.VerticalAlignment = VerticalAlignment.Center;
		MapNameLabel.MouseFilter = Control.MouseFilterEnum.Pass;
		mapNameHBox.AddChild(MapNameLabel);

		if (hooks.TopLeftBox != null)
		{
			hooks.TopLeftBox.AddChild(MapNameHeaderPanel);
			int backIdx = BackToHubButton.GetIndex();
			hooks.TopLeftBox.MoveChild(MapNameHeaderPanel, backIdx + 1);
		}

		hooks.UpdateMapNameHeader();

		var btnHelp = hooks.Owner.GetNode<Button>("TopLeftBox/BtnHelp");
		hooks.SetupButton(btnHelp, $"{UnicodeIcons.HELP} " + TranslationServer.Translate("HELP"), () => hooks.ToggleHelpPanel(), 13, "Toggle the hotkeys and editor guide overlay (H)");
		hooks.StyleTopButton(btnHelp);

		BuildEditorsPopup(hooks);

		UndoButton = hooks.Owner.GetNode<Button>("TopLeftBox/BtnUndo");
		hooks.SetupButton(UndoButton, $"{UnicodeIcons.UNDO} " + TranslationServer.Translate("UNDO"), () => hooks.Undo(), 13, "Undo the last action (Ctrl+Z)");
		hooks.StyleTopButton(UndoButton);

		RedoButton = hooks.Owner.GetNode<Button>("TopLeftBox/BtnRedo");
		hooks.SetupButton(RedoButton, $"{UnicodeIcons.REDO} " + TranslationServer.Translate("REDO"), () => hooks.Redo(), 13, "Redo the last undone action (Ctrl+Y)");
		hooks.StyleTopButton(RedoButton);

		EyedropperButton = hooks.Owner.GetNode<Button>("TopLeftBox/BtnEyedropper");
		hooks.SetupButton(EyedropperButton, $"{UnicodeIcons.EYEDROPPER} " + TranslationServer.Translate("EYEDROPPER"), () => hooks.SelectTool(EditorTool.Eyedropper, EyedropperButton), 13, "Pick / sample entities, terrain height (Shift+Click), or vertex color under cursor (I)");
		hooks.StyleTopButton(EyedropperButton);

		ModuleOption = hooks.Owner.GetNode<OptionButton>("TopLeftBox/OptModule");
		hooks.StyleOptionPopup(ModuleOption);
		ModuleOption.AddItem($"{UnicodeIcons.MOUNTAIN} " + TranslationServer.Translate("TERRAIN") + " (F1)", (int)Realm.Client.UI.EditorModule.Terrain);
		ModuleOption.AddItem($"{UnicodeIcons.PAINT_BRUSH} " + TranslationServer.Translate("TEXTURE") + " (F2)", (int)Realm.Client.UI.EditorModule.TextureDeco);
		ModuleOption.AddItem($"{UnicodeIcons.VECTOR_SQUARE} " + TranslationServer.Translate("PATHING") + " (F3)", (int)Realm.Client.UI.EditorModule.Pathing);
		ModuleOption.AddItem($"{UnicodeIcons.CUBE} " + TranslationServer.Translate("OBJECTS") + " (F4)", (int)Realm.Client.UI.EditorModule.Objects);
		ModuleOption.AddItem($"{UnicodeIcons.DRAW_POLYGON} " + TranslationServer.Translate("COORDINATES") + " (F5)", (int)Realm.Client.UI.EditorModule.Coordinates);
		ModuleOption.AddItem($"{UnicodeIcons.PASTE} " + TranslationServer.Translate("CLIPBOARD") + " (F6)", (int)Realm.Client.UI.EditorModule.Clipboard);
		ModuleOption.ItemSelected += (index) => hooks.SwitchModule((Realm.Client.UI.EditorModule)index);
		hooks.StyleTopButton(ModuleOption);

		GameSettingsButton = hooks.Owner.GetNodeOrNull<Button>("TopLeftBox/BtnSettings");
		if (GameSettingsButton != null)
		{
			hooks.SetupIconButton(GameSettingsButton, "res://Assets/UI/gear_icon.webp", () => hooks.OpenSettingsOverlay(), "Game Settings");
			hooks.StyleTopButton(GameSettingsButton);
		}

		BuildTestAndLayoutButtons(hooks);

		BuildAiAssetWorkflowButton(hooks);

		BuildCollaborationButton(hooks);
	}

	private void BuildCollaborationButton(TopToolbarHooks hooks)
	{
		CollaborationButton = new Button();
		CollaborationButton.Name = "BtnCollaboration";
		hooks.SetupButton(
			CollaborationButton,
			$"{UnicodeIcons.USERS} " + TranslationServer.Translate("COLLABORATE"),
			() => hooks.OpenCollaboration(),
			13,
			"Open the collaboration dialog to host or join a shared map editing session");
		CollaborationButton.CustomMinimumSize = new Vector2(0, 32);
		hooks.StyleTopButton(CollaborationButton);
		LocalizedText.BindTooltip(CollaborationButton, BuildCollaborationTooltip);

		CollaborationStatusIcon = new Label();
		CollaborationStatusIcon.Name = "CollaborationStatusIcon";
		CollaborationStatusIcon.Text = UnicodeIcons.CIRCLE;
		CollaborationStatusIcon.MouseFilter = Control.MouseFilterEnum.Ignore;
		CollaborationStatusIcon.HorizontalAlignment = HorizontalAlignment.Center;
		CollaborationStatusIcon.VerticalAlignment = VerticalAlignment.Center;
		CollaborationStatusIcon.AddThemeFontSizeOverride("font_size", 9);
		CollaborationStatusIcon.AddThemeColorOverride("font_color", new Color(0.55f, 0.6f, 0.62f, 0.9f));
		var font = hooks.FontAwesomeFont();
		if (font != null)
		{
			CollaborationStatusIcon.AddThemeFontOverride("font", font);
		}

		CollaborationStatusIcon.AnchorLeft = 1.0f;
		CollaborationStatusIcon.AnchorTop = 0.0f;
		CollaborationStatusIcon.AnchorRight = 1.0f;
		CollaborationStatusIcon.AnchorBottom = 0.0f;
		CollaborationStatusIcon.OffsetLeft = -15.0f;
		CollaborationStatusIcon.OffsetTop = 0.0f;
		CollaborationStatusIcon.OffsetRight = -1.0f;
		CollaborationStatusIcon.OffsetBottom = 14.0f;
		CollaborationButton.AddChild(CollaborationStatusIcon);

		if (hooks.TopLeftBox != null)
		{
			hooks.TopLeftBox.AddChild(CollaborationButton);
		}
	}

	private string BuildCollaborationTooltip()
	{
		if (_lastCollaborationStatus == null || (!_lastCollaborationStatus.IsActive && _lastCollaborationStatus.State != CollaborationState.Starting))
		{
			return TranslationServer.Translate("Open the collaboration dialog to host or join a shared map editing session");
		}

		if (!string.IsNullOrEmpty(_lastCollaborationStatus.Message))
		{
			return string.Format(
				TranslationServer.Translate("Collaboration sync problem: {0}"),
				_lastCollaborationStatus.Message);
		}

		if (_lastCollaborationStatus.Conflicts.Count > 0)
		{
			return string.Format(
				TranslationServer.Translate("Collaborating - {0} unresolved conflict(s). Click to review."),
				_lastCollaborationStatus.Conflicts.Count);
		}

		if (_lastCollaborationStatus.IsBusy)
		{
			return TranslationServer.Translate("Collaborating - syncing...");
		}

		return TranslationServer.Translate("Collaborating - click to view session status and stop syncing.");
	}

	private CollaborationStatus? _lastCollaborationStatus;

	public void UpdateCollaborationStatus(CollaborationStatus status)
	{
		if (CollaborationStatusIcon == null || CollaborationButton == null) return;
		string previousKey = _lastCollaborationStatus == null
			? string.Empty
			: string.Join(
				"|",
				_lastCollaborationStatus.IsActive,
				_lastCollaborationStatus.IsBusy,
				_lastCollaborationStatus.State,
				_lastCollaborationStatus.Conflicts.Count,
				_lastCollaborationStatus.DataConflictCount,
				_lastCollaborationStatus.Message);
		string currentKey = string.Join(
			"|",
			status.IsActive,
			status.IsBusy,
			status.State,
			status.Conflicts.Count,
			status.DataConflictCount,
			status.Message);
		_lastCollaborationStatus = status;

		Color color;
		if (status.State == CollaborationState.Error || !string.IsNullOrEmpty(status.Message))
		{
			color = new Color(1.0f, 0.35f, 0.28f, 1.0f);
		}
		else if (status.Conflicts.Count > 0 || status.DataConflictCount > 0)
		{
			color = new Color(1.0f, 0.72f, 0.22f, 1.0f);
		}
		else if (status.IsActive && status.IsBusy)
		{
			color = new Color(0.35f, 0.82f, 0.95f, 1.0f);
		}
		else if (status.IsActive)
		{
			color = new Color(0.45f, 0.9f, 0.55f, 1.0f);
		}
		else
		{
			color = new Color(0.55f, 0.6f, 0.62f, 0.9f);
		}

		CollaborationStatusIcon.AddThemeColorOverride("font_color", color);
		if (!string.Equals(previousKey, currentKey, StringComparison.Ordinal))
		{
			LocalizedText.RefreshAll();
		}
	}

	private void BuildAiAssetWorkflowButton(TopToolbarHooks hooks)
	{
		AiAssetWorkflowButton = new Button();
		AiAssetWorkflowButton.Name = "BtnAiAssetWorkflow";
		hooks.SetupButton(AiAssetWorkflowButton, UnicodeIcons.WAND_SPARKLES, () => hooks.OpenAiAssetWorkflow(), 13, "AI Asset Workflow");
		AiAssetWorkflowButton.CustomMinimumSize = new Vector2(36, 32);
		hooks.StyleTopButton(AiAssetWorkflowButton);

		AiAssetWorkflowAlertIcon = new Label();
		AiAssetWorkflowAlertIcon.Name = "AiAssetWorkflowAlertIcon";
		AiAssetWorkflowAlertIcon.Text = UnicodeIcons.CIRCLE_EXCLAMATION;
		AiAssetWorkflowAlertIcon.MouseFilter = Control.MouseFilterEnum.Ignore;
		AiAssetWorkflowAlertIcon.HorizontalAlignment = HorizontalAlignment.Center;
		AiAssetWorkflowAlertIcon.VerticalAlignment = VerticalAlignment.Center;
		AiAssetWorkflowAlertIcon.AddThemeFontSizeOverride("font_size", 11);
		AiAssetWorkflowAlertIcon.AddThemeColorOverride("font_color", new Color(1.0f, 0.35f, 0.28f, 1.0f));
		var font = hooks.FontAwesomeFont();
		if (font != null)
		{
			AiAssetWorkflowAlertIcon.AddThemeFontOverride("font", font);
		}
		AiAssetWorkflowAlertIcon.AnchorLeft = 1.0f;
		AiAssetWorkflowAlertIcon.AnchorTop = 0.0f;
		AiAssetWorkflowAlertIcon.AnchorRight = 1.0f;
		AiAssetWorkflowAlertIcon.AnchorBottom = 0.0f;
		AiAssetWorkflowAlertIcon.OffsetLeft = -15.0f;
		AiAssetWorkflowAlertIcon.OffsetTop = 0.0f;
		AiAssetWorkflowAlertIcon.OffsetRight = -1.0f;
		AiAssetWorkflowAlertIcon.OffsetBottom = 15.0f;
		AiAssetWorkflowAlertIcon.Visible = false;
		AiAssetWorkflowButton.AddChild(AiAssetWorkflowAlertIcon);

		if (hooks.TopLeftBox != null)
		{
			hooks.TopLeftBox.AddChild(AiAssetWorkflowButton);
		}
	}

	public void UpdateAiAssetWorkflowUnreadAlerts(bool unreadAlerts)
	{
		if (AiAssetWorkflowAlertIcon == null) return;
		if (AiAssetWorkflowAlertIcon.Visible == unreadAlerts) return;
		AiAssetWorkflowAlertIcon.Visible = unreadAlerts;
	}

	private void BuildTestAndLayoutButtons(TopToolbarHooks hooks)
	{
		TestMapButton = hooks.Owner.GetNodeOrNull<Button>("TopLeftBox/BtnTestMap");
		if (TestMapButton == null)
		{
			TestMapButton = new Button();
			TestMapButton.Name = "BtnTestMap";
			if (hooks.TopLeftBox != null)
			{
				hooks.TopLeftBox.AddChild(TestMapButton);
			}
		}

		hooks.SetupButton(TestMapButton, $"{UnicodeIcons.GAMEPAD} " + TranslationServer.Translate("TEST"), () => hooks.TestMap(), 13, "Launch single-player mode on the current editor map");
		hooks.StyleTopButton(TestMapButton);

		TestSettingsOption = new OptionButton();
		TestSettingsOption.Name = "OptTestSettings";
		TestSettingsOption.FitToLongestItem = false;
		TestSettingsOption.CustomMinimumSize = new Vector2(20, 0);
		TestSettingsOption.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
		TestSettingsOption.Alignment = HorizontalAlignment.Center;
		TestSettingsOption.AddThemeIconOverride("arrow", new PlaceholderTexture2D { Size = Vector2.Zero });
		TestSettingsOption.AddThemeConstantOverride("arrow_margin", 0);
		TestSettingsOption.Text = UnicodeIcons.CHEVRON_DOWN;
		var font = hooks.FontAwesomeFont();
		if (font != null)
		{
			TestSettingsOption.AddThemeFontOverride("font", font);
		}
		TestSettingsOption.AddThemeFontSizeOverride("font_size", 11);
		TestSettingsOption.TooltipText = TranslationServer.Translate("Test Settings");
		TestSettingsOption.AddItem(TranslationServer.Translate("Test Settings"), 0);
		TestSettingsOption.Selected = -1;
		TestSettingsOption.Text = UnicodeIcons.CHEVRON_DOWN;
		hooks.StyleOptionPopup(TestSettingsOption);
		hooks.StyleCompactTopButton(TestSettingsOption, 4);
		TestSettingsOption.ItemSelected += (idx) =>
		{
			Callable.From(() =>
			{
				TestSettingsOption.Selected = -1;
				TestSettingsOption.Text = UnicodeIcons.CHEVRON_DOWN;
			}).CallDeferred();
			hooks.OpenTestSettingsDialog();
		};
		if (hooks.TopLeftBox != null)
		{
			hooks.TopLeftBox.AddChild(TestSettingsOption);
		}

		if (hooks.TopLeftBox != null)
		{
			if (TestMapButton != null && GameSettingsButton != null)
			{
				hooks.TopLeftBox.MoveChild(TestMapButton, GameSettingsButton.GetIndex() + 1);
				hooks.TopLeftBox.MoveChild(TestSettingsOption, TestMapButton.GetIndex() + 1);
			}

			ResetLayoutButton = new Button();
			ResetLayoutButton.Name = "BtnResetLayout";
			hooks.SetupButton(ResetLayoutButton, $"{UnicodeIcons.PIN} " + TranslationServer.Translate("RESET LAYOUT"), () => hooks.ResetAllPanelPositions(), 12, "Reset all floating panels back to default sidebar positions");
			hooks.StyleTopButton(ResetLayoutButton);
			hooks.TopLeftBox.AddChild(ResetLayoutButton);
			if (GameSettingsButton != null)
			{
				hooks.TopLeftBox.MoveChild(ResetLayoutButton, GameSettingsButton.GetIndex());
			}
		}
	}

	private void BuildEditorsPopup(TopToolbarHooks hooks)
	{
		var editorsVBox = BuildEditorsPopupShell(hooks);

		BuildVSCodeButton(hooks, editorsVBox);

		BuildEditorModuleButtons(hooks, editorsVBox);

		EditorsButton = hooks.Owner.GetNodeOrNull<Button>("TopLeftBox/BtnEditors") ?? hooks.Owner.GetNodeOrNull<Button>("TopLeftBox/BtnVSCode");
		if (EditorsButton == null)
		{
			EditorsButton = new Button();
			EditorsButton.Name = "BtnEditors";
		}

		hooks.SetupButton(EditorsButton, TranslationServer.Translate("WINDOWS") + $" {UnicodeIcons.CHEVRON_DOWN}", () =>
		{
			var popupPosition = EditorsButton.GetScreenPosition() + new Vector2(0, EditorsButton.Size.Y);
			EditorsPopup.Popup(new Rect2I((Vector2I)popupPosition, Vector2I.Zero));
		}, 13, "Open Modules");
		hooks.StyleTopButton(EditorsButton);
	}

	private VBoxContainer BuildEditorsPopupShell(TopToolbarHooks hooks)
	{
		EditorsPopup = new PopupPanel();
		EditorsPopup.Name = "PopupEditors";
		EditorsPopup.AddThemeStyleboxOverride("panel", UIStyle.CreateEditorPopupPanel(10));

		var editorsVBox = new VBoxContainer();
		editorsVBox.Name = "EditorsVBox_VBoxContainer";
		editorsVBox.AddThemeConstantOverride("separation", 6);
		editorsVBox.CustomMinimumSize = new Vector2(170, 0);
		EditorsPopup.AddChild(editorsVBox);
		hooks.Owner.AddChild(EditorsPopup);
		return editorsVBox;
	}

	private void BuildVSCodeButton(TopToolbarHooks hooks, VBoxContainer editorsVBox)
	{
		VSCodeButton = new Button();
		VSCodeButton.Name = "BtnVSCode";
		hooks.SetupOptionButton(VSCodeButton, $"{UnicodeIcons.CODE} " + TranslationServer.Translate("CODE & DATA"), () => hooks.ToggleVSCode(), 13, "Toggle the embedded VSCode editor (Right-click or Middle-click: DevTools)");
		VSCodeButton.Pressed += () => EditorsPopup.Hide();

		if (OperatingSystem.IsWindows())
		{
			hooks.GenerateVSCodeFiles();
			GameContext.VSCode.Initialize(hooks.Owner);
			VSCodeButton.GuiInput += (@event) =>
			{
				if (OperatingSystem.IsWindows() && @event is InputEventMouseButton mouseButton && mouseButton.Pressed)
				{
					if (mouseButton.ButtonIndex == MouseButton.Right || mouseButton.ButtonIndex == MouseButton.Middle)
					{
						if (!GameContext.VSCode.IsVisible)
						{
							hooks.ToggleVSCode();
						}

						hooks.Owner.GetViewport().SetInputAsHandled();
					}
				}
			};
			editorsVBox.AddChild(VSCodeButton);
		}
	}

	private void BuildEditorModuleButtons(TopToolbarHooks hooks, VBoxContainer editorsVBox)
	{
		AssetsManagerButton = new Button();
		AssetsManagerButton.Name = "BtnAssetsManager";
		hooks.SetupOptionButton(AssetsManagerButton, $"{UnicodeIcons.CUBE} " + TranslationServer.Translate("ASSETS"), () => hooks.OpenAssetManager(), 13, "Open Map Assets Manager & Importer");
		AssetsManagerButton.Pressed += () => EditorsPopup.Hide();
		editorsVBox.AddChild(AssetsManagerButton);

		TemplateManagerButton = new Button();
		TemplateManagerButton.Name = "BtnTemplateManager";
		hooks.SetupOptionButton(TemplateManagerButton, $"{UnicodeIcons.CUBES} " + TranslationServer.Translate("TEMPLATES"), () => hooks.OpenTemplateManager(), 13, "Open dialog to manage object template types and visual properties");
		TemplateManagerButton.Pressed += () => EditorsPopup.Hide();
		editorsVBox.AddChild(TemplateManagerButton);

		InstanceManagerButton = new Button();
		InstanceManagerButton.Name = "BtnInstanceManager";
		hooks.SetupOptionButton(InstanceManagerButton, $"{UnicodeIcons.LIST} " + TranslationServer.Translate("INSTANCES"), () => hooks.OpenInstanceManager(), 13, "Open dialog to list and locate all placed instances");
		InstanceManagerButton.Pressed += () => EditorsPopup.Hide();
		editorsVBox.AddChild(InstanceManagerButton);

		ImportFromMapButton = new Button();
		ImportFromMapButton.Name = "BtnImportFromMap";
		hooks.SetupOptionButton(ImportFromMapButton, $"🗺 " + TranslationServer.Translate("IMPORT FROM MAP"), () => hooks.OpenImportFromMap(), 13, "Copy assets, templates, and code from another map into this map");
		ImportFromMapButton.Pressed += () => EditorsPopup.Hide();
		editorsVBox.AddChild(ImportFromMapButton);

		CompositeMapButton = new Button();
		CompositeMapButton.Name = "BtnCompositeMap";
		hooks.SetupOptionButton(CompositeMapButton, $"{UnicodeIcons.CUBES} " + TranslationServer.Translate("COMPOSITE MAP"), () => hooks.OpenCompositeMap(), 13, "Build an export-only composite package that references other maps one layer deep");
		CompositeMapButton.Pressed += () => EditorsPopup.Hide();
		editorsVBox.AddChild(CompositeMapButton);

		UtilitiesButton = new Button();
		UtilitiesButton.Name = "BtnUtilities";
		hooks.SetupOptionButton(UtilitiesButton, $"{UnicodeIcons.WRENCH} " + TranslationServer.Translate("UTILITIES"), () => hooks.OpenUtilities(), 13, "Open batch utilities and maintenance tools");
		UtilitiesButton.Pressed += () => EditorsPopup.Hide();
		editorsVBox.AddChild(UtilitiesButton);
	}
}
