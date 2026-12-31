using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Realm.Shared.Generation.Workflows;
using Realm.Client.Utils;

namespace Realm.Client.UI.MapEditor;

public partial class AiAssetWorkflowDialog
{
	private static readonly Color ColorWindowBackground = Color.FromHtml("#1D2024");
	private static readonly Color ColorRailBackground = Color.FromHtml("#202328");
	private static readonly Color ColorWorkAreaBackground = Color.FromHtml("#181B1F");
	private static readonly Color ColorCardBackground = Color.FromHtml("#2B2F35");
	private static readonly Color ColorOptionsBackground = Color.FromHtml("#262A30");
	private static readonly Color ColorFieldBackground = Color.FromHtml("#1F2327");
	private static readonly Color ColorPreviewBackground = Color.FromHtml("#15181C");
	private static readonly Color ColorBorder = Color.FromHtml("#3A3F47");
	private static readonly Color ColorSubtleBorder = Color.FromHtml("#33383F");
	private static readonly Color ColorDropZoneBorder = Color.FromHtml("#4A5568");
	private static readonly Color ColorQueueItemBackground = Color.FromHtml("#2F343B");
	private static readonly Color ColorQueueItemHover = Color.FromHtml("#363C44");
	private static readonly Color ColorText = Color.FromHtml("#E8EAED");
	private static readonly Color ColorTextSecondary = Color.FromHtml("#9AA3AD");
	private static readonly Color ColorTextMuted = Color.FromHtml("#6F7984");
	private static readonly Color ColorChipText = Color.FromHtml("#C7CDD4");
	private static readonly Color ColorAccent = Color.FromHtml("#3B82F6");
	private static readonly Color ColorAccentHover = Color.FromHtml("#4B91FA");
	private static readonly Color ColorAccentPressed = Color.FromHtml("#2F6FD8");
	private static readonly Color ColorAccentSelected = Color.FromHtml("#2F5FA8");
	private static readonly Color ColorAccentTinted = Color.FromHtml("#243B5C");
	private static readonly Color ColorAccentText = Color.FromHtml("#8FB8FF");
	private static readonly Color ColorShortcutText = Color.FromHtml("#CFE0FF");
	private static readonly Color ColorSuccess = Color.FromHtml("#34D399");
	private static readonly Color ColorWarning = Color.FromHtml("#FBBF24");
	private static readonly Color ColorEstimateOrange = Color.FromHtml("#FB923C");
	private static readonly Color ColorError = Color.FromHtml("#F87171");
	private static readonly Color ColorDisabledBackground = Color.FromHtml("#39414D");
	private static readonly Color ColorNoMapBannerBackground = Color.FromHtml("#3B2F1A");
	private static readonly Color ColorTransparent = new Color(0, 0, 0, 0);

	private void BuildDialogUi()
	{
		AddThemeStyleboxOverride("panel", CreatePlate(ColorWindowBackground, ColorBorder, 1, 8, 0, 0));
		MainVBox.AddThemeConstantOverride("separation", 0);
		foreach (Node baseChild in new Node[] { BodyContainer, FooterHBox })
		{
			MainVBox.RemoveChild(baseChild);
			baseChild.QueueFree();
		}
		BuildHeaderBar();

		var bodyRow = new HBoxContainer { Name = "BodyRow_HBoxContainer" };
		bodyRow.AddThemeConstantOverride("separation", 0);
		bodyRow.SizeFlagsVertical = SizeFlags.ExpandFill;
		MainVBox.AddChild(bodyRow);
		BuildWorkflowRail(bodyRow);
		BuildWorkArea(bodyRow);
		BuildQueueResizeHandle(bodyRow);
		BuildQueuePanel(bodyRow);
		BuildStatusBar();

		ApplyWorkflowPanelVisibility(AssetWorkflowKinds.Reference3D);
		ApplyAssetKindTileSelection();
		ApplyAssetKindOptions(SelectedAssetKind, resetRiggedHumanoid: true);
		ApplyInputModeUi();
		ApplyStyleChipSelection();
		ApplyGenderChipSelection();
		ApplyResultsTabSelection();
		ApplyGenericTabSelection();
		ApplyVfxOrientationSelection();
		UpdateRailSelection();
		UpdatePrimaryButtonStates();
		UpdateContextStrip();
		UpdateEstimateLabels(force: true);
	}

	private void BuildHeaderBar()
	{
		foreach (Node child in HeaderHBox.GetChildren())
		{
			HeaderHBox.RemoveChild(child);
			child.QueueFree();
		}

		HeaderHBox.AddThemeConstantOverride("separation", 8);
		HeaderHBox.CustomMinimumSize = new Vector2(0, 44);
		HeaderHBox.MouseDefaultCursorShape = CursorShape.Move;

		var titleMargin = new MarginContainer { Name = "HeaderTitleMargin_MarginContainer", MouseFilter = MouseFilterEnum.Ignore };
		titleMargin.AddThemeConstantOverride("margin_left", 16);
		var titleLabel = MakeLabel(TranslationServer.Translate("Asset Generator"), 15, ColorText, "HeaderTitle_Label");
		titleLabel.VerticalAlignment = VerticalAlignment.Center;
		titleMargin.AddChild(titleLabel);
		HeaderHBox.AddChild(titleMargin);

		BuildTopNoticeRow();

		var spacer = new Control { Name = "HeaderSpacer_Control", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
		HeaderHBox.AddChild(spacer);

		var vramRow = new HBoxContainer { Name = "VramRow_HBoxContainer", SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
		vramRow.AddThemeConstantOverride("separation", 8);
		_lblAiFlops = MakeLabel(string.Empty, 11, ColorTextSecondary, "AiFlops_Label");
		_lblAiFlops.VerticalAlignment = VerticalAlignment.Center;
		vramRow.AddChild(_lblAiFlops);
		LocalizedText.Bind(_lblAiFlops, RenderAiFlopsText);
		_btnBenchmark = MakeFlatButton("BtnBenchmark_Button", UnicodeIcons.GAUGE, 13, ColorText, new Vector2(26, 26));
		_btnBenchmark.SizeFlagsVertical = SizeFlags.ShrinkCenter;
		_btnBenchmark.TooltipText = TranslationServer.Translate("Benchmark: re-run the 10 second GPU benchmark and update the time estimates");
		var benchmarkFont = Hud?.GetFontAwesomeFont();
		if (benchmarkFont != null) _btnBenchmark.AddThemeFontOverride("font", benchmarkFont);
		ApplySecondaryButtonStyle(_btnBenchmark);
		_btnBenchmark.Pressed += OnBenchmarkPressed;
		vramRow.AddChild(_btnBenchmark);
		_vramLabel = MakeLabel(string.Empty, 11, ColorText, "VramLabel_Label");
		_vramLabel.VerticalAlignment = VerticalAlignment.Center;
		vramRow.AddChild(_vramLabel);

		_vramBar = new Control { Name = "VramMeter_Control", CustomMinimumSize = new Vector2(96, 12), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Stop };
		var track = new Panel { Name = "VramTrack_Panel", MouseFilter = MouseFilterEnum.Ignore };
		track.AddThemeStyleboxOverride("panel", CreatePlate(ColorBorder, ColorBorder, 0, 4));
		track.SetAnchorsPreset(LayoutPreset.FullRect);
		track.OffsetTop = 2;
		track.OffsetBottom = -2;
		_vramBar.AddChild(track);
		_vramFill = new Panel { Name = "VramFill_Panel", MouseFilter = MouseFilterEnum.Ignore };
		_vramFill.AddThemeStyleboxOverride("panel", CreatePlate(ColorSuccess, ColorSuccess, 0, 4));
		_vramBar.AddChild(_vramFill);
		_vramMarker = new ColorRect { Name = "VramRecommendedMarker_ColorRect", Color = ColorText, MouseFilter = MouseFilterEnum.Ignore };
		_vramBar.AddChild(_vramMarker);
		vramRow.AddChild(_vramBar);
		HeaderHBox.AddChild(vramRow);

		_btnClose = MakeFlatButton("BtnHeaderClose_Button", "×", 15, ColorTextSecondary, new Vector2(28, 28));
		_btnClose.SizeFlagsVertical = SizeFlags.ShrinkCenter;
		_btnClose.TooltipText = TranslationServer.Translate("Close. Queue items keep running.");
		ApplyFlatBorderlessButtonStyle(_btnClose);
		_btnClose.AddThemeColorOverride("font_hover_color", ColorError);
		_btnClose.Pressed += OnHeaderClosePressed;
		HeaderHBox.AddChild(_btnClose);

		HeaderHBox.AddChild(new Control { Name = "HeaderRightPad_Control", CustomMinimumSize = new Vector2(4, 0), MouseFilter = MouseFilterEnum.Ignore });
	}

	private void BuildTopNoticeRow()
	{
		StyleBoxFlat noticeStyle = CreatePlate(ColorNoMapBannerBackground, ColorWarning, 1, 4, 10, 4);
		var noticePanel = CreatePanel("LocalAiNotice_PanelContainer", noticeStyle);
		noticePanel.CustomMinimumSize = new Vector2(0, 26);
		noticePanel.SizeFlagsVertical = SizeFlags.ShrinkCenter;
		noticePanel.MouseFilter = MouseFilterEnum.Ignore;
		HeaderHBox.AddChild(noticePanel);

		var noticeRow = new HBoxContainer { Name = "LocalAiNoticeRow_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
		noticeRow.AddThemeConstantOverride("separation", 8);
		noticePanel.AddChild(noticeRow);

		Label noteLabel = MakeLabel(TranslationServer.Translate("NOTE: High-End modern GPU required for Local AI"), 10, ColorWarning, "LocalAiNotice_Label");
		noteLabel.VerticalAlignment = VerticalAlignment.Center;
		noteLabel.MouseFilter = MouseFilterEnum.Stop;
		noteLabel.TooltipText = TranslationServer.Translate("VRAM 8GB minimum, 16GB+ recommended. Use 'Cloud Generation' for any local workflows that fail.");
		noticeRow.AddChild(noteLabel);

		_btnGenerateAiOnline = MakeFlatButton("BtnGenerateAiOnline_Button", $"{UnicodeIcons.CLOUD} {TranslationServer.Translate("Cloud Generation")} {UnicodeIcons.CHEVRON_DOWN}", 11, Colors.White, new Vector2(190, 26));
		_btnGenerateAiOnline.SizeFlagsVertical = SizeFlags.ShrinkCenter;
		_btnGenerateAiOnline.TooltipText = TranslationServer.Translate("Generate a new asset online in your browser");
		var fontAwesomeFont = Hud?.GetFontAwesomeFont();
		if (fontAwesomeFont != null) _btnGenerateAiOnline.AddThemeFontOverride("font", fontAwesomeFont);
		ApplySecondaryButtonStyle(_btnGenerateAiOnline);
		_btnGenerateAiOnline.Pressed += ShowGenerateAiOnlineMenu;
		noticeRow.AddChild(_btnGenerateAiOnline);

		if (Hud != null)
		{
			_generateAiOnlineMenu = new DropdownSuggestionList(Hud, _btnGenerateAiOnline) { MinWidth = 190.0f, RowHeight = 24.0f };
			_generateAiOnlineMenu.ItemSelected += (index, _) => OnGenerateAiOnlineSelected((int)index);
		}
	}

	private void BuildWorkflowRail(HBoxContainer bodyRow)
	{
		_workflowRail = CreatePanel("WorkflowRail_PanelContainer", CreateRailStyle(false));
		_workflowRail.CustomMinimumSize = new Vector2(200, 0);
		_workflowRail.SizeFlagsVertical = SizeFlags.ExpandFill;
		bodyRow.AddChild(_workflowRail);

		var railColumn = new VBoxContainer { Name = "WorkflowRailColumn_VBoxContainer", SizeFlagsVertical = SizeFlags.ExpandFill };
		railColumn.AddThemeConstantOverride("separation", 6);
		_workflowRail.AddChild(railColumn);

		var railScroll = new ScrollContainer { Name = "WorkflowRailScroll_ScrollContainer", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill };
		railColumn.AddChild(railScroll);

		var railContent = new VBoxContainer { Name = "WorkflowRailContent_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		railContent.AddThemeConstantOverride("separation", 2);
		railScroll.AddChild(railContent);

		_railTitleLabel = MakeLabel(TranslationServer.Translate("WORKFLOW"), 10, ColorTextMuted, "WorkflowRailTitle_Label");
		railContent.AddChild(_railTitleLabel);

		string[] railOrder =
		[
			AssetWorkflowKinds.Reference3D,
			AssetWorkflowKinds.Animation,
			AssetWorkflowKinds.Decals,
			AssetWorkflowKinds.Tilesheets,
			AssetWorkflowKinds.Icons,
			AssetWorkflowKinds.SpellSpritesheets,
			AssetWorkflowKinds.Skyboxes,
			AssetWorkflowKinds.Ribbons,
			AssetWorkflowKinds.Vfx,
			AssetWorkflowKinds.SoundEffects,
			AssetWorkflowKinds.Music,
			AssetWorkflowKinds.VoiceLines,
			AssetWorkflowKinds.VoiceSet
		];
		foreach (string workflowKind in railOrder)
		{
			AddRailButton(railContent, workflowKind, GetWorkflowIcon(workflowKind));
		}

		var dividerMargin = new MarginContainer { Name = "WorkflowRailDividerMargin_MarginContainer" };
		dividerMargin.AddThemeConstantOverride("margin_top", 6);
		dividerMargin.AddThemeConstantOverride("margin_bottom", 6);
		var divider = new ColorRect { Name = "WorkflowRailDivider_ColorRect", Color = ColorBorder, CustomMinimumSize = new Vector2(0, 1), SizeFlagsHorizontal = SizeFlags.ExpandFill };
		dividerMargin.AddChild(divider);
		railContent.AddChild(dividerMargin);

		AddRailButton(railContent, GenerateNoiseWorkflowKind, UnicodeIcons.NOISE);

		var btnAssetVariations = new Button
		{
			Name = "WorkflowRail_AssetVariations_Button",
			Text = $"{UnicodeIcons.ROTATE} {TranslationServer.Translate("Asset Variations")}",
			TooltipText = TranslationServer.Translate("Review generated alternate assets and replace the current map asset"),
			CustomMinimumSize = new Vector2(0, 32),
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			FocusMode = FocusModeEnum.None,
			MouseDefaultCursorShape = CursorShape.PointingHand
		};
		btnAssetVariations.Set("icon_max_width", 0);
		btnAssetVariations.AddThemeFontSizeOverride("font_size", 11);
		Font? railFontAwesome = Hud?.GetFontAwesomeFont();
		if (railFontAwesome != null) btnAssetVariations.AddThemeFontOverride("font", railFontAwesome);
		ApplySecondaryButtonStyle(btnAssetVariations);
		btnAssetVariations.Pressed += () => Hud?.OpenAssetVariationsDialog();
		railColumn.AddChild(btnAssetVariations);
	}

	private void AddRailButton(VBoxContainer parent, string workflowKind, string iconGlyph)
	{
		var button = new Button
		{
			Name = $"WorkflowRail_{workflowKind}_Button",
			CustomMinimumSize = new Vector2(0, 36),
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			FocusMode = FocusModeEnum.None,
			MouseDefaultCursorShape = CursorShape.PointingHand,
			TooltipText = GetWorkflowDisplayName(workflowKind)
		};
		button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());

		var margin = new MarginContainer { Name = "WorkflowRailRowMargin_MarginContainer", MouseFilter = MouseFilterEnum.Ignore };
		margin.SetAnchorsPreset(LayoutPreset.FullRect);
		margin.AddThemeConstantOverride("margin_left", 10);
		margin.AddThemeConstantOverride("margin_right", 8);
		var row = new HBoxContainer { Name = "WorkflowRailRow_HBoxContainer", MouseFilter = MouseFilterEnum.Ignore };
		row.AddThemeConstantOverride("separation", 10);
		margin.AddChild(row);

		var iconLabel = MakeIconLabel(iconGlyph, 12, ColorChipText, "WorkflowRailIcon_Label");
		iconLabel.CustomMinimumSize = new Vector2(18, 0);
		iconLabel.HorizontalAlignment = HorizontalAlignment.Center;
		iconLabel.VerticalAlignment = VerticalAlignment.Center;
		iconLabel.SizeFlagsVertical = SizeFlags.ExpandFill;
		row.AddChild(iconLabel);

		var textLabel = MakeLabel(GetWorkflowDisplayName(workflowKind), 12, ColorChipText, "WorkflowRailText_Label");
		textLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		textLabel.VerticalAlignment = VerticalAlignment.Center;
		textLabel.ClipText = true;
		textLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		row.AddChild(textLabel);

		button.AddChild(margin);
		string capturedKind = workflowKind;
		button.Pressed += () => SwitchWorkflow(capturedKind);
		parent.AddChild(button);
		_workflowRailEntries.Add(new WorkflowRailEntry { Kind = workflowKind, Button = button, IconLabel = iconLabel, TextLabel = textLabel, RowMargin = margin, Row = row });
	}

	private static StyleBoxFlat CreateRailStyle(bool compact)
	{
		StyleBoxFlat style = CreatePlate(ColorRailBackground, ColorBorder, 0, 0, compact ? 4 : 10, 8);
		style.BorderWidthRight = 1;
		return style;
	}

	private void BuildWorkArea(HBoxContainer bodyRow)
	{
		var workAreaPanel = CreatePanel("WorkArea_PanelContainer", CreatePlate(ColorWorkAreaBackground, ColorWorkAreaBackground, 0, 0));
		workAreaPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		workAreaPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
		workAreaPanel.CustomMinimumSize = new Vector2(420, 0);
		bodyRow.AddChild(workAreaPanel);

		var workAreaColumn = new VBoxContainer { Name = "WorkAreaColumn_VBoxContainer", SizeFlagsVertical = SizeFlags.ExpandFill };
		workAreaColumn.AddThemeConstantOverride("separation", 0);
		workAreaPanel.AddChild(workAreaColumn);

		StyleBoxFlat bannerStyle = CreatePlate(ColorNoMapBannerBackground, ColorWarning, 0, 0, 16, 8);
		bannerStyle.BorderWidthBottom = 1;
		_noMapBanner = CreatePanel("NoMapBanner_PanelContainer", bannerStyle);
		_lblNoMapBanner = MakeWrappedLabel(TranslationServer.Translate("No map is open. Open a map to add assets."), 11, ColorWarning, 0);
		_lblNoMapBanner.Name = "NoMapBannerLabel_Label";
		_noMapBanner.AddChild(_lblNoMapBanner);
		_noMapBanner.Visible = false;
		workAreaColumn.AddChild(_noMapBanner);

		_workAreaScroll = new ScrollContainer
		{
			Name = "WorkAreaScroll_ScrollContainer",
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			SizeFlagsVertical = SizeFlags.ExpandFill,
			HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
		};
		workAreaColumn.AddChild(_workAreaScroll);

		var contentMargin = new MarginContainer { Name = "WorkAreaContentMargin_MarginContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		contentMargin.AddThemeConstantOverride("margin_left", 20);
		contentMargin.AddThemeConstantOverride("margin_right", 20);
		contentMargin.AddThemeConstantOverride("margin_top", 18);
		contentMargin.AddThemeConstantOverride("margin_bottom", 20);
		_workAreaScroll.AddChild(contentMargin);

		_contentVBox = new VBoxContainer { Name = "ContentVBox_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_contentVBox.AddThemeConstantOverride("separation", 16);
		contentMargin.AddChild(_contentVBox);

		_workflowPanel3D = new VBoxContainer { Name = "WorkflowPanel3D_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_workflowPanel3D.AddThemeConstantOverride("separation", 16);
		_contentVBox.AddChild(_workflowPanel3D);
		BuildCreateCard3D(_workflowPanel3D);
		BuildResultsCard3D(_workflowPanel3D);

		_workflowPanelGeneric = new VBoxContainer { Name = "WorkflowPanelGeneric_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_workflowPanelGeneric.AddThemeConstantOverride("separation", 16);
		_contentVBox.AddChild(_workflowPanelGeneric);
		BuildGenericWorkflowPanel(_workflowPanelGeneric);

		_workflowPanelNoise = new VBoxContainer { Name = "WorkflowPanelNoise_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
		_workflowPanelNoise.AddThemeConstantOverride("separation", 16);
		_contentVBox.AddChild(_workflowPanelNoise);
		BuildNoiseWorkflowPanel(_workflowPanelNoise);
	}

	private void BuildCreateCard3D(VBoxContainer parent)
	{
		var card = CreatePanel("CreateCard3D_PanelContainer", CreatePlate(ColorCardBackground, ColorBorder, 1, 8, 18, 16));
		card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		parent.AddChild(card);

		var column = new VBoxContainer { Name = "CreateCard3DColumn_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		column.AddThemeConstantOverride("separation", 12);
		card.AddChild(column);

		_contextStrip = CreatePanel("ContextStrip_PanelContainer", CreatePlate(ColorAccentTinted, ColorAccent, 1, 6, 10, 8));
		_contextStrip.Visible = false;
		column.AddChild(_contextStrip);
		var contextRow = new HBoxContainer { Name = "ContextStripRow_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		contextRow.AddThemeConstantOverride("separation", 10);
		_contextStrip.AddChild(contextRow);

		_contextStripThumb = new TextureRect
		{
			Name = "ContextStripThumb_TextureRect",
			CustomMinimumSize = new Vector2(44, 44),
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
			StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
		};
		contextRow.AddChild(_contextStripThumb);
		_contextStripIcon = MakeIconLabel(UnicodeIcons.CUBE, 20, ColorText, "ContextStripIcon_Label");
		_contextStripIcon.CustomMinimumSize = new Vector2(44, 44);
		_contextStripIcon.HorizontalAlignment = HorizontalAlignment.Center;
		_contextStripIcon.VerticalAlignment = VerticalAlignment.Center;
		contextRow.AddChild(_contextStripIcon);

		var contextInfo = new VBoxContainer { Name = "ContextStripInfo_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		contextInfo.AddThemeConstantOverride("separation", 2);
		contextRow.AddChild(contextInfo);
		_lblContextFileName = MakeLabel(string.Empty, 12, ColorText, "ContextStripFileName_Label");
		_lblContextFileName.ClipText = true;
		contextInfo.AddChild(_lblContextFileName);
		var contextHint = MakeWrappedLabel(TranslationServer.Translate("Suggested prompt and settings are filled in. Edit them as you like."), 10, ColorTextSecondary, 0);
		contextHint.Name = "ContextStripHint_Label";
		contextInfo.AddChild(contextHint);
		_lblContextStatus = MakeWrappedLabel(string.Empty, 10, ColorShortcutText, 0);
		_lblContextStatus.Name = "ContextStripStatus_Label";
		_lblContextStatus.Visible = false;
		contextInfo.AddChild(_lblContextStatus);

		_contextTypeChip = CreatePanel("ContextTypeChip_PanelContainer", CreatePlate(ColorQueueItemBackground, ColorBorder, 1, 4, 8, 4));
		_contextTypeChip.SizeFlagsVertical = SizeFlags.ShrinkBegin;
		_lblContextTypeChip = MakeLabel(string.Empty, 10, ColorChipText, "ContextTypeChipLabel_Label");
		_contextTypeChip.AddChild(_lblContextTypeChip);
		contextRow.AddChild(_contextTypeChip);

		column.AddChild(MakeLabel(TranslationServer.Translate("ASSET TYPE"), 10, ColorTextMuted, "AssetTypeHeader_Label"));

		_assetTypeRow = new HBoxContainer { Name = "AssetTypeRow_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_assetTypeRow.AddThemeConstantOverride("separation", 8);
		column.AddChild(_assetTypeRow);
		AddAssetKindTile(ReferenceAssetKind.Prop, TranslationServer.Translate("Prop"), UnicodeIcons.CUBE);
		AddAssetKindTile(ReferenceAssetKind.Character, TranslationServer.Translate("Character"), UnicodeIcons.USERS);
		AddAssetKindTile(ReferenceAssetKind.Building, TranslationServer.Translate("Building"), UnicodeIcons.CASTLE);
		AddAssetKindTile(ReferenceAssetKind.Weapon, TranslationServer.Translate("Weapon"), UnicodeIcons.HAND_FIST);
		AddAssetKindTile(ReferenceAssetKind.Projectile, TranslationServer.Translate("Projectile"), UnicodeIcons.BULLSEYE);

		var modeRow = new HBoxContainer { Name = "InputModeRow_HBoxContainer" };
		column.AddChild(modeRow);
		var modePill = CreatePanel("InputModePill_PanelContainer", CreatePlate(ColorFieldBackground, ColorBorder, 1, 6, 3, 3));
		modePill.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
		modeRow.AddChild(modePill);
		var modeButtons = new HBoxContainer { Name = "InputModeButtons_HBoxContainer" };
		modeButtons.AddThemeConstantOverride("separation", 2);
		modePill.AddChild(modeButtons);
		_btnPromptMode = MakeFlatButton("BtnPromptMode_Button", TranslationServer.Translate("Prompt"), 11, Colors.White, new Vector2(96, 26));
		_btnPromptMode.Pressed += () => SelectInputMode(0);
		modeButtons.AddChild(_btnPromptMode);
		_btnSourceImageMode = MakeFlatButton("BtnSourceImageMode_Button", TranslationServer.Translate("Source image"), 11, ColorTextSecondary, new Vector2(130, 26));
		_btnSourceImageMode.Pressed += () => SelectInputMode(1);
		modeButtons.AddChild(_btnSourceImageMode);

		_promptInputPanel = new VBoxContainer { Name = "PromptInputPanel_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_promptInputPanel.AddThemeConstantOverride("separation", 4);
		column.AddChild(_promptInputPanel);
		_txtSubject = new TextEdit
		{
			Name = "TxtSubject_TextEdit",
			PlaceholderText = TranslationServer.Translate("Describe the subject, e.g. round wooden shield, armored dwarf warrior"),
			CustomMinimumSize = new Vector2(0, 64),
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			WrapMode = TextEdit.LineWrappingMode.Boundary
		};
		ApplyTextEditStyle(_txtSubject, 12, accentBorder: false);
		_txtSubject.TextChanged += OnSubjectTextChanged;
		_promptInputPanel.AddChild(_txtSubject);

		_sourceImagePanel = new VBoxContainer { Name = "SourceImagePanel_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
		_sourceImagePanel.AddThemeConstantOverride("separation", 4);
		column.AddChild(_sourceImagePanel);

		_sourceDropZone = CreatePanel("SourceDropZone_PanelContainer", CreateDropZoneStyle(false));
		_sourceDropZone.CustomMinimumSize = new Vector2(0, 96);
		_sourceDropZone.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_sourceDropZone.MouseFilter = MouseFilterEnum.Stop;
		_sourceDropZone.MouseDefaultCursorShape = CursorShape.PointingHand;
		_sourceDropZone.TooltipText = TranslationServer.Translate("Drop an image here or click to browse");
		_sourceDropZone.GuiInput += OnSourceDropZoneGuiInput;
		_sourceImagePanel.AddChild(_sourceDropZone);

		var dropStack = new VBoxContainer { Name = "SourceDropZoneStack_VBoxContainer", MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill };
		dropStack.AddThemeConstantOverride("separation", 4);
		dropStack.Alignment = BoxContainer.AlignmentMode.Center;
		_sourceDropZone.AddChild(dropStack);

		_sourceDropZoneHint = new VBoxContainer { Name = "SourceDropZoneHint_VBoxContainer", MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_sourceDropZoneHint.AddThemeConstantOverride("separation", 2);
		dropStack.AddChild(_sourceDropZoneHint);
		var dropTitle = MakeLabel(TranslationServer.Translate("Drop an image here or click to browse"), 12, ColorChipText, "SourceDropTitle_Label");
		dropTitle.HorizontalAlignment = HorizontalAlignment.Center;
		dropTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_sourceDropZoneHint.AddChild(dropTitle);
		var dropTypes = MakeLabel(TranslationServer.Translate("PNG, WEBP, JPG, JPEG, BMP, TGA, RTEX"), 10, ColorTextMuted, "SourceDropTypes_Label");
		dropTypes.HorizontalAlignment = HorizontalAlignment.Center;
		dropTypes.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_sourceDropZoneHint.AddChild(dropTypes);

		_sourceDropZoneChosen = new HBoxContainer { Name = "SourceChosenRow_HBoxContainer", Visible = false, MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_sourceDropZoneChosen.AddThemeConstantOverride("separation", 10);
		dropStack.AddChild(_sourceDropZoneChosen);
		_sourceThumb = new TextureRect
		{
			Name = "SourceImageThumb_TextureRect",
			CustomMinimumSize = new Vector2(48, 48),
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
			StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
			MouseFilter = MouseFilterEnum.Ignore
		};
		_sourceDropZoneChosen.AddChild(_sourceThumb);
		var sourceInfo = new VBoxContainer { Name = "SourceImageInfo_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
		sourceInfo.AddThemeConstantOverride("separation", 1);
		_sourceDropZoneChosen.AddChild(sourceInfo);
		_lblSourceFileName = MakeLabel(string.Empty, 12, ColorText, "SourceFileName_Label");
		_lblSourceFileName.ClipText = true;
		sourceInfo.AddChild(_lblSourceFileName);
		_lblSourceFilePath = MakeLabel(string.Empty, 10, ColorTextMuted, "SourceFilePath_Label");
		_lblSourceFilePath.ClipText = true;
		sourceInfo.AddChild(_lblSourceFilePath);
		var changeButton = MakeFlatButton("BtnChangeSourceImage_Button", TranslationServer.Translate("Change"), 11, ColorAccentText, new Vector2(60, 24));
		changeButton.TooltipText = TranslationServer.Translate("Choose a different source image");
		ApplyFlatBorderlessButtonStyle(changeButton);
		changeButton.AddThemeColorOverride("font_hover_color", Colors.White);
		changeButton.Pressed += OnBrowseSourceImagePressed;
		_sourceDropZoneChosen.AddChild(changeButton);

		_lblSourceError = MakeLabel(TranslationServer.Translate("File not found. Choose the image again."), 11, ColorError, "SourceImageError_Label");
		_lblSourceError.Visible = false;
		_sourceImagePanel.AddChild(_lblSourceError);

		_lblMaskDetectedInfo = MakeLabel(string.Empty, 10, ColorAccentText, "MaskColorDetected_Label");
		_lblMaskDetectedInfo.Visible = false;
		_sourceImagePanel.AddChild(_lblMaskDetectedInfo);

		_optionsCard = CreatePanel("OptionsCard_PanelContainer", CreatePlate(ColorOptionsBackground, ColorSubtleBorder, 1, 8, 10, 10));
		column.AddChild(_optionsCard);
		var optionsColumn = new VBoxContainer { Name = "OptionsColumn_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		optionsColumn.AddThemeConstantOverride("separation", 8);
		_optionsCard.AddChild(optionsColumn);
		optionsColumn.AddChild(MakeLabel(TranslationServer.Translate("Options"), 12, ColorText, "OptionsGroupTitle_Label"));

		_styleRow = new HBoxContainer { Name = "StyleRow_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_styleRow.AddThemeConstantOverride("separation", 8);
		optionsColumn.AddChild(_styleRow);
		var styleLabel = MakeLabel(TranslationServer.Translate("Style Options"), 11, ColorTextSecondary, "StyleOptionsLabel_Label");
		styleLabel.CustomMinimumSize = new Vector2(92, 0);
		_styleRow.AddChild(styleLabel);
		var styleChips = new HFlowContainer { Name = "StyleChips_HFlowContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		styleChips.AddThemeConstantOverride("h_separation", 6);
		styleChips.AddThemeConstantOverride("v_separation", 6);
		_styleRow.AddChild(styleChips);

		PromptOptionGroup styleGroup = ReferencePromptBuilder.Groups.First(group => group.Key == "style");
		_styleOptionValues.Clear();
		_selectedStyleValue = ResolveInitialStyleValue(styleGroup);
		foreach (PromptOption option in styleGroup.Options)
		{
			string value = option.Value;
			_styleOptionValues.Add(value);
			var chip = MakeFlatButton($"StyleChip_{value}_Button", GetStyleOptionDisplayLabel(value), 11, ColorChipText, new Vector2(0, 26));
			chip.Pressed += () => OnStyleChipPressed(value);
			styleChips.AddChild(chip);
			_styleChipButtons.Add(new OptionChip { Value = value, Button = chip });
		}

		_genderRow = new HBoxContainer { Name = "GenderRow_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_genderRow.AddThemeConstantOverride("separation", 8);
		optionsColumn.AddChild(_genderRow);
		var genderLabel = MakeLabel(TranslationServer.Translate("Gender"), 11, ColorTextSecondary, "GenderLabel_Label");
		genderLabel.CustomMinimumSize = new Vector2(92, 0);
		_genderRow.AddChild(genderLabel);
		var genderChips = new HBoxContainer { Name = "GenderChips_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		genderChips.AddThemeConstantOverride("separation", 6);
		_genderRow.AddChild(genderChips);
		PromptOptionGroup genderGroup = ReferencePromptBuilder.Groups.First(group => group.Key == "gender");
		foreach (PromptOption option in genderGroup.Options)
		{
			string value = option.Value;
			var chip = MakeFlatButton($"GenderChip_{value}_Button", GetStyleOptionDisplayLabel(value), 11, ColorChipText, new Vector2(0, 26));
			chip.Pressed += () => OnGenderChipPressed(value);
			genderChips.AddChild(chip);
			_genderChipButtons.Add(new OptionChip { Value = value, Button = chip });
		}

		_teamColorContainer = new VBoxContainer { Name = "TeamColorContainer_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_teamColorContainer.AddThemeConstantOverride("separation", 6);
		optionsColumn.AddChild(_teamColorContainer);
		var maskRow = new HBoxContainer { Name = "TeamColorMaskRow_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		maskRow.AddThemeConstantOverride("separation", 8);
		_teamColorContainer.AddChild(maskRow);
		var maskLabel = MakeLabel(TranslationServer.Translate("Team Color Mask"), 11, ColorTextSecondary, "TeamColorMaskLabel_Label");
		maskLabel.CustomMinimumSize = new Vector2(92, 0);
		maskRow.AddChild(maskLabel);
		_chkTeamColorMask = new CheckButton { Name = "ChkTeamColorMask_CheckButton", Text = string.Empty, ButtonPressed = true, FocusMode = FocusModeEnum.None };
		_chkTeamColorMask.Toggled += OnTeamColorMaskToggled;
		maskRow.AddChild(_chkTeamColorMask);

		_colorPickerRow = new HBoxContainer { Name = "MaskColorRow_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_colorPickerRow.AddThemeConstantOverride("separation", 8);
		maskRow.AddChild(_colorPickerRow);
		_colorPicker = new ColorPickerButton
		{
			Name = "MaskColorPicker_ColorPickerButton",
			CustomMinimumSize = new Vector2(28, 28),
			EditAlpha = false,
			Color = Color.FromHtml("#FF00FF"),
			FocusMode = FocusModeEnum.None
		};
		_colorPicker.ColorChanged += OnMaskColorPickerChanged;
		_colorPickerRow.AddChild(_colorPicker);
		_txtMaskColorHex = new LineEdit
		{
			Name = "TxtMaskColorHex_LineEdit",
			Text = "#FF00FF",
			CustomMinimumSize = new Vector2(84, 28),
			MaxLength = 7,
			SizeFlagsHorizontal = SizeFlags.ShrinkBegin
		};
		ApplyLineEditStyle(_txtMaskColorHex, 11, accentBorder: false);
		_txtMaskColorHex.TextSubmitted += OnMaskHexSubmitted;
		_txtMaskColorHex.FocusExited += OnMaskHexFocusExited;
		_colorPickerRow.AddChild(_txtMaskColorHex);

		_riggedColumn = new VBoxContainer { Name = "RiggedHumanoid_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_riggedColumn.AddThemeConstantOverride("separation", 2);
		optionsColumn.AddChild(_riggedColumn);
		var riggedRow = new HBoxContainer { Name = "RiggedHumanoidRow_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		riggedRow.AddThemeConstantOverride("separation", 8);
		_riggedColumn.AddChild(riggedRow);
		string rigModeTooltip = TranslationServer.Translate("Humanoid's can all share each other's animations, but do not support 4 legs, tails, wings, etc and cannot animate their clothing or gear. Generic can animate anything but need to generate custom animations");
		var riggedLabel = MakeLabel(TranslationServer.Translate("Rig Model"), 11, ColorTextSecondary, "RiggedHumanoidLabel_Label");
		riggedLabel.CustomMinimumSize = new Vector2(92, 0);
		riggedLabel.MouseFilter = MouseFilterEnum.Stop;
		riggedLabel.TooltipText = rigModeTooltip;
		riggedRow.AddChild(riggedLabel);
		_chkRiggedHumanoid = new CheckButton { Name = "ChkRiggedHumanoid_CheckButton", Text = string.Empty, ButtonPressed = true, FocusMode = FocusModeEnum.None, TooltipText = rigModeTooltip };
		_chkRiggedHumanoid.Toggled += OnRiggedHumanoidToggled;
		riggedRow.AddChild(_chkRiggedHumanoid);
		_optRigMode = new OptionButton { Name = "OptRigMode_OptionButton", CustomMinimumSize = new Vector2(128, 28), FocusMode = FocusModeEnum.None, TooltipText = rigModeTooltip };
		_optRigMode.AddItem(TranslationServer.Translate("Humanoid"), 0);
		_optRigMode.AddItem(TranslationServer.Translate("Generic"), 1);
		_optRigMode.Selected = 0;
		_optRigMode.ItemSelected += OnRigModeSelected;
		riggedRow.AddChild(_optRigMode);

		var nameGroup = new VBoxContainer { Name = "AssetNameGroup_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		nameGroup.AddThemeConstantOverride("separation", 4);
		column.AddChild(nameGroup);
		nameGroup.AddChild(MakeLabel(TranslationServer.Translate("Asset Name (optional)"), 11, ColorTextSecondary, "AssetNameLabel_Label"));
		_txtFinalizeAssetName = new LineEdit { Name = "TxtFinalizeAssetName_LineEdit", SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 32) };
		ApplyLineEditStyle(_txtFinalizeAssetName, 12, accentBorder: false);
		_txtFinalizeAssetName.TextChanged += _ => UpdateFinalizeAssetNameHelper();
		nameGroup.AddChild(_txtFinalizeAssetName);
		_lblAssetNameHelper = MakeLabel(string.Empty, 10, ColorTextMuted, "AssetNameHelper_Label");
		_lblAssetNameHelper.Visible = false;
		nameGroup.AddChild(_lblAssetNameHelper);

		_lblPipelinePreview = MakeWrappedLabel(string.Empty, 11, ColorTextSecondary, 0);
		_lblPipelinePreview.Name = "PipelinePreview_Label";
		column.AddChild(_lblPipelinePreview);

		_btnAddToAssetLibrary = CreatePrimaryButton("BtnAddToAssetLibrary_Button", TranslationServer.Translate("Generate"), out _);
		_btnAddToAssetLibrary.TooltipText = TranslationServer.Translate("Generate the reference image, build the 3D model, rig it when requested, and add the result to the asset library");
		_btnAddToAssetLibrary.Pressed += OnAddToAssetLibraryPressed;
		column.AddChild(_btnAddToAssetLibrary);

		_lblEstimate3D = MakeLabel(string.Empty, 10, ColorTextMuted, "Estimate3D_Label");
		_lblEstimate3D.HorizontalAlignment = HorizontalAlignment.Center;
		_lblEstimate3D.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		column.AddChild(_lblEstimate3D);
		LocalizedText.Bind(_lblEstimate3D, Render3DEstimateText);

		_lblPromptStatus = MakeWrappedLabel(string.Empty, 11, ColorTextSecondary, 0);
		_lblPromptStatus.Name = "LblPromptStatus_Label";
		_lblPromptStatus.HorizontalAlignment = HorizontalAlignment.Center;
		column.AddChild(_lblPromptStatus);
	}

	private void AddAssetKindTile(ReferenceAssetKind kind, string labelText, string iconGlyph)
	{
		var button = new Button
		{
			Name = $"AssetTypeTile_{kind}_Button",
			CustomMinimumSize = new Vector2(0, 60),
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			FocusMode = FocusModeEnum.None,
			MouseDefaultCursorShape = CursorShape.PointingHand
		};
		button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());

		var margin = new MarginContainer { Name = "AssetTypeTileMargin_MarginContainer", MouseFilter = MouseFilterEnum.Ignore };
		margin.SetAnchorsPreset(LayoutPreset.FullRect);
		margin.AddThemeConstantOverride("margin_left", 4);
		margin.AddThemeConstantOverride("margin_right", 4);
		margin.AddThemeConstantOverride("margin_top", 6);
		margin.AddThemeConstantOverride("margin_bottom", 6);
		var column = new VBoxContainer { Name = "AssetTypeTileColumn_VBoxContainer", MouseFilter = MouseFilterEnum.Ignore };
		column.AddThemeConstantOverride("separation", 2);
		column.Alignment = BoxContainer.AlignmentMode.Center;
		margin.AddChild(column);
		var iconLabel = MakeIconLabel(iconGlyph, 15, ColorChipText, "AssetTypeTileIcon_Label");
		iconLabel.HorizontalAlignment = HorizontalAlignment.Center;
		iconLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		column.AddChild(iconLabel);
		var textLabel = MakeLabel(labelText, 11, ColorChipText, "AssetTypeTileText_Label");
		textLabel.HorizontalAlignment = HorizontalAlignment.Center;
		textLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		column.AddChild(textLabel);
		button.AddChild(margin);

		var check = new Panel { Name = "AssetTypeTileCheck_Panel", MouseFilter = MouseFilterEnum.Ignore };
		check.AddThemeStyleboxOverride("panel", CreatePlate(ColorAccent, ColorAccent, 0, 4));
		check.AnchorLeft = 1;
		check.AnchorRight = 1;
		check.AnchorTop = 0;
		check.AnchorBottom = 0;
		check.OffsetLeft = -16;
		check.OffsetRight = -7;
		check.OffsetTop = 7;
		check.OffsetBottom = 16;
		button.AddChild(check);

		button.Pressed += () => OnAssetKindTilePressed(kind);
		_assetTypeRow.AddChild(button);
		_assetKindTiles.Add(new AssetKindTile { Kind = kind, Button = button, IconLabel = iconLabel, TextLabel = textLabel, CheckLabel = check });
	}

	private void BuildResultsCard3D(VBoxContainer parent)
	{
		var card = CreatePanel("ResultsCard3D_PanelContainer", CreatePlate(ColorCardBackground, ColorBorder, 1, 8, 18, 14));
		card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		parent.AddChild(card);
		var column = new VBoxContainer { Name = "ResultsCard3DColumn_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		column.AddThemeConstantOverride("separation", 10);
		card.AddChild(column);

		var headerRow = new HBoxContainer { Name = "ResultsHeaderRow_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		headerRow.AddThemeConstantOverride("separation", 4);
		column.AddChild(headerRow);
		_btnTabReferences = CreateTabButton("BtnTabReferenceImages_Button", OnReferenceTabPressed);
		headerRow.AddChild(_btnTabReferences);
		_btnTabResults = CreateTabButton("BtnTabResults_Button", OnResultsTabPressed);
		headerRow.AddChild(_btnTabResults);
		headerRow.AddChild(new Control { Name = "ResultsHeaderSpacer_Control", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
		_btnImportIntoMap = MakeFlatButton("BtnImportIntoMap_Button", TranslationServer.Translate("Import into Map"), 10, ColorText, new Vector2(120, 28));
		ApplySecondaryButtonStyle(_btnImportIntoMap);
		_btnImportIntoMap.Pressed += OnImportIntoMapPressed;
		headerRow.AddChild(_btnImportIntoMap);
		_btnOpenOutputFolder = MakeFlatButton("BtnOpenOutputFolder_Button", TranslationServer.Translate("Open Output Folder"), 10, ColorText, new Vector2(132, 28));
		ApplySecondaryButtonStyle(_btnOpenOutputFolder);
		_btnOpenOutputFolder.Pressed += OnOpenOutputFolderPressed;
		headerRow.AddChild(_btnOpenOutputFolder);

		_referenceTabContent = new VBoxContainer { Name = "ReferenceTabContent_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_referenceTabContent.AddThemeConstantOverride("separation", 8);
		column.AddChild(_referenceTabContent);
		_lblReferenceEmpty = MakeWrappedLabel(TranslationServer.Translate("No reference images yet. Queue a 3D Mesh asset to create one."), 11, ColorTextMuted, 0);
		_lblReferenceEmpty.Name = "ReferenceEmpty_Label";
		_lblReferenceEmpty.HorizontalAlignment = HorizontalAlignment.Center;
		_lblReferenceEmpty.VerticalAlignment = VerticalAlignment.Center;
		_lblReferenceEmpty.CustomMinimumSize = new Vector2(0, 80);
		_referenceTabContent.AddChild(_lblReferenceEmpty);
		_referenceBodyRow = new HBoxContainer { Name = "ReferenceBodyRow_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_referenceBodyRow.AddThemeConstantOverride("separation", 12);
		_referenceTabContent.AddChild(_referenceBodyRow);

		var galleryScroll = new ScrollContainer
		{
			Name = "ReferenceGalleryScroll_ScrollContainer",
			CustomMinimumSize = new Vector2(150, 220),
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			SizeFlagsVertical = SizeFlags.ExpandFill,
			HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
		};
		_referenceBodyRow.AddChild(galleryScroll);
		_referenceGallery = new GridContainer { Name = "ReferenceGallery_GridContainer", Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_referenceGallery.AddThemeConstantOverride("h_separation", 8);
		_referenceGallery.AddThemeConstantOverride("v_separation", 8);
		galleryScroll.AddChild(_referenceGallery);

		var previewPanel = CreatePanel("ReferencePreviewPanel_PanelContainer", CreatePlate(ColorPreviewBackground, ColorBorder, 1, 8, 8, 8));
		previewPanel.CustomMinimumSize = new Vector2(250, 240);
		previewPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		previewPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
		_referenceBodyRow.AddChild(previewPanel);
		var previewColumn = new VBoxContainer { Name = "ReferencePreviewColumn_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		previewColumn.AddThemeConstantOverride("separation", 6);
		previewPanel.AddChild(previewColumn);
		_selectedReferencePreview = new TextureRect
		{
			Name = "SelectedReferencePreview_TextureRect",
			CustomMinimumSize = new Vector2(0, 170),
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			SizeFlagsVertical = SizeFlags.ExpandFill,
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
			StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
		};
		previewColumn.AddChild(_selectedReferencePreview);
		_lblReferencePreviewLabel = MakeLabel(string.Empty, 12, ColorTextSecondary, "ReferencePreviewLabel_Label");
		_lblReferencePreviewLabel.HorizontalAlignment = HorizontalAlignment.Center;
		previewColumn.AddChild(_lblReferencePreviewLabel);

		_modelsTabContent = new HBoxContainer { Name = "ModelsTabContent_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
		_modelsTabContent.AddThemeConstantOverride("separation", 12);
		column.AddChild(_modelsTabContent);
		var modelListScroll = new ScrollContainer
		{
			Name = "ModelListScroll_ScrollContainer",
			CustomMinimumSize = new Vector2(140, 300),
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			SizeFlagsVertical = SizeFlags.ExpandFill,
			HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
		};
		_modelsTabContent.AddChild(modelListScroll);
		_finalOutputList = new VBoxContainer { Name = "FinalOutputList_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_finalOutputList.AddThemeConstantOverride("separation", 4);
		modelListScroll.AddChild(_finalOutputList);

		_modelPreviewPanel = CreatePanel("ModelPreviewPanel_PanelContainer", CreatePlate(ColorPreviewBackground, ColorBorder, 1, 8, 4, 4));
		_modelPreviewPanel.CustomMinimumSize = new Vector2(260, 300);
		_modelPreviewPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_modelPreviewPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
		_modelsTabContent.AddChild(_modelPreviewPanel);
		var previewStack = new VBoxContainer { Name = "ModelPreviewStack_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
		previewStack.AddThemeConstantOverride("separation", 4);
		_modelPreviewPanel.AddChild(previewStack);
		_modelPreviewEmptyLabel = MakeLabel(TranslationServer.Translate("Select a model to preview it."), 11, ColorTextMuted, "ModelPreviewEmpty_Label");
		_modelPreviewEmptyLabel.HorizontalAlignment = HorizontalAlignment.Center;
		_modelPreviewEmptyLabel.VerticalAlignment = VerticalAlignment.Center;
		_modelPreviewEmptyLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_modelPreviewEmptyLabel.SizeFlagsVertical = SizeFlags.ExpandFill;
		_modelPreviewEmptyLabel.CustomMinimumSize = new Vector2(0, 270);
		previewStack.AddChild(_modelPreviewEmptyLabel);
		_modelPreviewStage = new VBoxContainer { Name = "ModelPreviewStage_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, Visible = false };
		_modelPreviewStage.AddThemeConstantOverride("separation", 4);
		previewStack.AddChild(_modelPreviewStage);
		SubViewportContainer modelPreviewViewport = Add3DPreviewViewport(_modelPreviewStage, new Vector2(240, 200));
		modelPreviewViewport.Name = "FinalOutputPreviewViewport_SubViewportContainer";
		modelPreviewViewport.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		modelPreviewViewport.SizeFlagsVertical = SizeFlags.ExpandFill;
		_modelPreviewStage.AddChild(BuildCameraPresetToolbar());
	}

	private HFlowContainer BuildCameraPresetToolbar()
	{
		var toolbar = new HFlowContainer { Name = "ModelCameraToolbar_HFlowContainer" };
		toolbar.AddThemeConstantOverride("h_separation", 4);
		toolbar.AddThemeConstantOverride("v_separation", 4);
		_activeCameraPresetButton = null;
		AddCameraPresetButton(toolbar, "BtnCameraFront_Button", TranslationServer.Translate("Front"), TranslationServer.Translate("View front"), 0f, 0f);
		AddCameraPresetButton(toolbar, "BtnCameraSide_Button", TranslationServer.Translate("Side"), TranslationServer.Translate("View side"), 90f, 0f);
		AddCameraPresetButton(toolbar, "BtnCameraTop_Button", TranslationServer.Translate("Top"), TranslationServer.Translate("View top"), 0f, 85f);
		AddCameraPresetButton(toolbar, "BtnCameraThreeQuarter_Button", TranslationServer.Translate("3/4"), TranslationServer.Translate("View three-quarter"), 45f, 25f);
		AddCameraPresetButton(toolbar, "BtnCameraBack_Button", TranslationServer.Translate("Back"), TranslationServer.Translate("View back"), 180f, 0f);
		Button resetButton = MakeToolButton("BtnCameraReset_Button", TranslationServer.Translate("Reset"), TranslationServer.Translate("Reset camera zoom and position"));
		resetButton.Pressed += () => { ClearActiveCameraPreset(); ResetCameraDefault(); };
		toolbar.AddChild(resetButton);
		Button lightButton = MakeToolButton("BtnCameraLight_Button", TranslationServer.Translate("Light"), TranslationServer.Translate("Toggle lighting"));
		lightButton.Pressed += TogglePreviewLight;
		toolbar.AddChild(lightButton);
		AddPreviewPlayerColorDropdown(toolbar);
		return toolbar;
	}

	private void AddPreviewPlayerColorDropdown(HFlowContainer toolbar)
	{
		_previewPlayerColorRow = new HBoxContainer { Name = "ModelPlayerColorRow_HBoxContainer", Visible = false };
		_previewPlayerColorRow.AddThemeConstantOverride("separation", 4);
		var playerLabel = MakeLabel(TranslationServer.Translate("Player"), 10, ColorChipText, "LblModelPlayerColor_Label");
		playerLabel.VerticalAlignment = VerticalAlignment.Center;
		_previewPlayerColorRow.AddChild(playerLabel);

		_optPreviewPlayerColor = new OptionButton
		{
			Name = "OptModelPlayerColor_OptionButton",
			CustomMinimumSize = new Vector2(0, 24),
			FocusMode = FocusModeEnum.None,
			TooltipText = TranslationServer.Translate("Preview the model with a player color mask")
		};
		_optPreviewPlayerColor.Set("icon_max_width", 0);
		_optPreviewPlayerColor.AddThemeFontSizeOverride("font_size", 10);
		ApplyOptionButtonStyle(_optPreviewPlayerColor);
		for (int index = 0; index < PlayerColorConfig.Palette.Length; index++)
		{
			_optPreviewPlayerColor.AddItem(PlayerColorConfig.GetPaletteLabel(index), index);
		}
		_optPreviewPlayerColor.Selected = _previewPlayerColorIndex;
		_optPreviewPlayerColor.ItemSelected += OnPreviewPlayerColorSelected;
		_previewPlayerColorRow.AddChild(_optPreviewPlayerColor);
		toolbar.AddChild(_previewPlayerColorRow);
	}

	private void AddCameraPresetButton(HFlowContainer toolbar, string name, string text, string tooltip, float yawDegrees, float pitchDegrees)
	{
		Button button = MakeToolButton(name, text, tooltip);
		button.Pressed += () => SelectCameraPreset(button, yawDegrees, pitchDegrees);
		toolbar.AddChild(button);
		_cameraPresetButtons.Add(button);
	}

	private void BuildGenericWorkflowPanel(VBoxContainer parent)
	{
		var createCard = CreatePanel("CreateCardGeneric_PanelContainer", CreatePlate(ColorCardBackground, ColorBorder, 1, 8, 18, 16));
		createCard.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		parent.AddChild(createCard);
		var createColumn = new VBoxContainer { Name = "CreateCardGenericColumn_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		createColumn.AddThemeConstantOverride("separation", 10);
		createCard.AddChild(createColumn);

		createColumn.AddChild(MakeLabel(TranslationServer.Translate("Prompt"), 11, ColorTextSecondary, "GenericSubjectLabel_Label"));
		_txtGenericSubject = new TextEdit
		{
			Name = "TxtGenericSubject_TextEdit",
			CustomMinimumSize = new Vector2(0, 48),
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			WrapMode = TextEdit.LineWrappingMode.Boundary
		};
		ApplyTextEditStyle(_txtGenericSubject, 12, accentBorder: false);
		_txtGenericSubject.TextChanged += OnGenericSubjectTextChanged;
		createColumn.AddChild(_txtGenericSubject);

		_voiceSetConfigRow = new HBoxContainer { Name = "VoiceSetConfigRow_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
		_voiceSetConfigRow.AddThemeConstantOverride("separation", 8);
		createColumn.AddChild(_voiceSetConfigRow);
		_optVoiceSet = new OptionButton { Name = "OptVoiceSet_OptionButton", CustomMinimumSize = new Vector2(220, 28), FocusMode = FocusModeEnum.None };
		ApplyOptionButtonStyle(_optVoiceSet);
		_optVoiceSet.ItemSelected += _ => OnVoiceSetOptionSelected();
		_voiceSetConfigRow.AddChild(_optVoiceSet);
		_txtVoiceSetTags = new LineEdit { Name = "TxtVoiceSetTags_LineEdit", PlaceholderText = TranslationServer.Translate("Event tags, e.g. Select,MoveOrder,Death"), SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(180, 28) };
		ApplyLineEditStyle(_txtVoiceSetTags, 11, accentBorder: false);
		_voiceSetConfigRow.AddChild(_txtVoiceSetTags);
		_txtVoiceSetReference = new LineEdit { Name = "TxtVoiceSetReference_LineEdit", PlaceholderText = TranslationServer.Translate("Optional reference clip for a new set"), SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(180, 28) };
		ApplyLineEditStyle(_txtVoiceSetReference, 11, accentBorder: false);
		_voiceSetConfigRow.AddChild(_txtVoiceSetReference);
		_btnVoiceSetReference = MakeFlatButton("BtnVoiceSetReference_Button", "📁", 11, ColorText, new Vector2(34, 28));
		ApplySecondaryButtonStyle(_btnVoiceSetReference);
		_btnVoiceSetReference.Pressed += OnVoiceSetBrowseReferencePressed;
		_voiceSetConfigRow.AddChild(_btnVoiceSetReference);

		(_txtGenericAnimationMesh, _setGenericAnimationMeshValue) = AddAssetFilterDropdown(
			createColumn,
			TranslationServer.Translate("Reference .rmesh"),
			string.Empty,
			_ => new List<string>(_animationMeshRelativePaths),
			OnAnimationMeshSelected,
			TranslationServer.Translate("Select .rmesh asset..."),
			92f);
		_genericAnimationMeshRow = (HBoxContainer)createColumn.GetChild(createColumn.GetChildCount() - 1);
		_genericAnimationMeshRow.Name = "GenericAnimationMeshRow_HBoxContainer";
		_txtGenericAnimationMesh.Name = "TxtGenericAnimationMesh_LineEdit";
		_btnGenericAnimationMeshDropdown = _genericAnimationMeshRow.GetNode<Button>("BtnDropdown_Button");

		_genericAnimationMeshPreviewPanel = CreatePanel("GenericAnimationMeshPreviewPanel_PanelContainer", CreatePlate(ColorPreviewBackground, ColorBorder, 1, 6, 8, 8));
		_genericAnimationMeshPreviewPanel.CustomMinimumSize = new Vector2(0, 180);
		_genericAnimationMeshPreviewPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_genericAnimationMeshPreviewPanel.Visible = false;
		createColumn.AddChild(_genericAnimationMeshPreviewPanel);
		_genericAnimationMeshThumbnail = new TextureRect
		{
			Name = "GenericAnimationMeshThumbnail_TextureRect",
			CustomMinimumSize = new Vector2(0, 164),
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			SizeFlagsVertical = SizeFlags.ExpandFill,
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
			StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
		};
		_genericAnimationMeshPreviewPanel.AddChild(_genericAnimationMeshThumbnail);

		_genericVfxOrientationRow = new HBoxContainer { Name = "GenericVfxOrientationRow_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_genericVfxOrientationRow.AddThemeConstantOverride("separation", 8);
		createColumn.AddChild(_genericVfxOrientationRow);
		var orientationLabel = MakeLabel(TranslationServer.Translate("Orientation"), 11, ColorTextSecondary, "GenericOrientationLabel_Label");
		orientationLabel.CustomMinimumSize = new Vector2(92, 0);
		_genericVfxOrientationRow.AddChild(orientationLabel);
		var orientationPill = CreatePanel("OrientationPill_PanelContainer", CreatePlate(ColorFieldBackground, ColorBorder, 1, 6, 3, 3));
		orientationPill.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
		_genericVfxOrientationRow.AddChild(orientationPill);
		var orientationButtons = new HBoxContainer { Name = "OrientationButtons_HBoxContainer" };
		orientationButtons.AddThemeConstantOverride("separation", 2);
		orientationPill.AddChild(orientationButtons);
		_btnVfxRadial = MakeFlatButton("BtnVfxRadial_Button", TranslationServer.Translate("Radial"), 11, Colors.White, new Vector2(84, 26));
		_btnVfxRadial.Pressed += () => SelectVfxOrientation(0);
		orientationButtons.AddChild(_btnVfxRadial);
		_btnVfxVertical = MakeFlatButton("BtnVfxVertical_Button", TranslationServer.Translate("Vertical"), 11, ColorTextSecondary, new Vector2(84, 26));
		_btnVfxVertical.Pressed += () => SelectVfxOrientation(1);
		orientationButtons.AddChild(_btnVfxVertical);

		var actionsRow = new HBoxContainer { Name = "GenericActionsRow_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		actionsRow.AddThemeConstantOverride("separation", 10);
		createColumn.AddChild(actionsRow);
		_btnGenericGenerate = MakeFlatButton("BtnGenericGenerate_Button", TranslationServer.Translate("Generate"), 12, Colors.White, new Vector2(120, 32));
		ApplySecondaryButtonStyle(_btnGenericGenerate);
		Texture2D? sparkTexture = UIStyle.GetUnicodeIconTexture(UnicodeIcons.WAND_SPARKLES, 16, ColorText);
		if (sparkTexture != null)
		{
			_btnGenericGenerate.Icon = sparkTexture;
			_btnGenericGenerate.AddThemeConstantOverride("icon_max_width", 16);
			_btnGenericGenerate.ExpandIcon = false;
			_btnGenericGenerate.IconAlignment = HorizontalAlignment.Left;
		}
		_btnGenericGenerate.TooltipText = TranslationServer.Translate("Generate the asset locally");
		_btnGenericGenerate.Pressed += OnGenericGeneratePressed;
		actionsRow.AddChild(_btnGenericGenerate);
		_lblGenericPromptStatus = MakeWrappedLabel(string.Empty, 11, ColorTextSecondary, 120);
		_lblGenericPromptStatus.Name = "LblGenericPromptStatus_Label";
		_lblGenericPromptStatus.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_lblGenericPromptStatus.VerticalAlignment = VerticalAlignment.Center;
		actionsRow.AddChild(_lblGenericPromptStatus);

		_lblEstimateGeneric = MakeLabel(string.Empty, 10, ColorTextMuted, "EstimateGeneric_Label");
		_lblEstimateGeneric.HorizontalAlignment = HorizontalAlignment.Center;
		_lblEstimateGeneric.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		createColumn.AddChild(_lblEstimateGeneric);
		LocalizedText.Bind(_lblEstimateGeneric, RenderGenericEstimateText);

		var nameGroup = new VBoxContainer { Name = "GenericAssetNameGroup_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		nameGroup.AddThemeConstantOverride("separation", 4);
		createColumn.AddChild(nameGroup);
		nameGroup.AddChild(MakeLabel(TranslationServer.Translate("Asset Name (optional)"), 11, ColorTextSecondary, "GenericAssetNameLabel_Label"));
		_txtGenericAssetName = new LineEdit { Name = "TxtGenericAssetName_LineEdit", SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 32) };
		ApplyLineEditStyle(_txtGenericAssetName, 12, accentBorder: false);
		_txtGenericAssetName.TextChanged += _ => UpdateGenericAssetNameHelper();
		nameGroup.AddChild(_txtGenericAssetName);
		_lblGenericAssetNameHelper = MakeLabel(string.Empty, 10, ColorTextMuted, "GenericAssetNameHelper_Label");
		_lblGenericAssetNameHelper.Visible = false;
		nameGroup.AddChild(_lblGenericAssetNameHelper);

		var resultsCard = CreatePanel("ResultsCardGeneric_PanelContainer", CreatePlate(ColorCardBackground, ColorBorder, 1, 8, 18, 14));
		resultsCard.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		parent.AddChild(resultsCard);
		var resultsColumn = new VBoxContainer { Name = "ResultsCardGenericColumn_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		resultsColumn.AddThemeConstantOverride("separation", 10);
		resultsCard.AddChild(resultsColumn);

		var headerRow = new HBoxContainer { Name = "GenericResultsHeaderRow_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		headerRow.AddThemeConstantOverride("separation", 4);
		resultsColumn.AddChild(headerRow);
		_btnGenericTabResults = CreateTabButton("BtnGenericTabResults_Button", OnGenericResultsTabPressed);
		headerRow.AddChild(_btnGenericTabResults);
		headerRow.AddChild(new Control { Name = "GenericResultsHeaderSpacer_Control", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
		_btnGenericImportIntoMap = MakeFlatButton("BtnGenericImportIntoMap_Button", TranslationServer.Translate("Import into Map"), 10, ColorText, new Vector2(120, 28));
		ApplySecondaryButtonStyle(_btnGenericImportIntoMap);
		_btnGenericImportIntoMap.Pressed += OnImportIntoMapPressed;
		headerRow.AddChild(_btnGenericImportIntoMap);
		_btnVoiceSetCommit = MakeFlatButton("BtnVoiceSetCommit_Button", TranslationServer.Translate("Add Selected Clip to Set"), 10, ColorText, new Vector2(170, 28));
		ApplySecondaryButtonStyle(_btnVoiceSetCommit);
		_btnVoiceSetCommit.Visible = false;
		_btnVoiceSetCommit.Pressed += OnVoiceSetCommitPressed;
		headerRow.AddChild(_btnVoiceSetCommit);
		_btnGenericOpenFolder = MakeFlatButton("BtnGenericOpenFolder_Button", TranslationServer.Translate("Open Output Folder"), 10, ColorText, new Vector2(132, 28));
		ApplySecondaryButtonStyle(_btnGenericOpenFolder);
		_btnGenericOpenFolder.Pressed += OnGenericOpenFolderPressed;
		headerRow.AddChild(_btnGenericOpenFolder);

		_genericResultsTabContent = new HBoxContainer { Name = "GenericResultsTabContent_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_genericResultsTabContent.AddThemeConstantOverride("separation", 12);
		resultsColumn.AddChild(_genericResultsTabContent);
		var outputScroll = new ScrollContainer
		{
			Name = "GenericOutputScroll_ScrollContainer",
			CustomMinimumSize = new Vector2(140, 300),
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			SizeFlagsVertical = SizeFlags.ExpandFill,
			HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
		};
		_genericResultsTabContent.AddChild(outputScroll);
		_genericOutputList = new VBoxContainer { Name = "GenericOutputList_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_genericOutputList.AddThemeConstantOverride("separation", 4);
		outputScroll.AddChild(_genericOutputList);

		_genericPreviewPanel = CreatePanel("GenericPreviewPanel_PanelContainer", CreatePlate(ColorPreviewBackground, ColorBorder, 1, 8, 8, 8));
		_genericPreviewPanel.CustomMinimumSize = new Vector2(260, 300);
		_genericPreviewPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_genericPreviewPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
		_genericResultsTabContent.AddChild(_genericPreviewPanel);
		var previewStack = new VBoxContainer { Name = "GenericPreviewStack_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
		previewStack.AddThemeConstantOverride("separation", 8);
		_genericPreviewPanel.AddChild(previewStack);
		_genericPreviewEmpty = MakeLabel(TranslationServer.Translate("Select a result to preview it."), 11, ColorTextMuted, "GenericPreviewEmpty_Label");
		_genericPreviewEmpty.HorizontalAlignment = HorizontalAlignment.Center;
		_genericPreviewEmpty.VerticalAlignment = VerticalAlignment.Center;
		_genericPreviewEmpty.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_genericPreviewEmpty.SizeFlagsVertical = SizeFlags.ExpandFill;
		_genericPreviewEmpty.CustomMinimumSize = new Vector2(0, 270);
		previewStack.AddChild(_genericPreviewEmpty);
		_genericPreview = new TextureRect
		{
			Name = "GenericPreview_TextureRect",
			CustomMinimumSize = new Vector2(280, 280),
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			SizeFlagsVertical = SizeFlags.ExpandFill,
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
			StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
			Visible = false
		};
		previewStack.AddChild(_genericPreview);
		_genericAudioPanel = new VBoxContainer { Name = "GenericAudioPanel_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center, Visible = false };
		_genericAudioPanel.AddThemeConstantOverride("separation", 10);
		previewStack.AddChild(_genericAudioPanel);
		_btnGenericAnimationPreview = MakeFlatButton("BtnGenericAnimationPreview_Button", TranslationServer.Translate("Preview Animation"), 11, Colors.White, new Vector2(0, 30));
		ApplySecondaryButtonStyle(_btnGenericAnimationPreview);
		_btnGenericAnimationPreview.Visible = false;
		_btnGenericAnimationPreview.Pressed += OnGenericAnimationPreviewPressed;
		previewStack.AddChild(_btnGenericAnimationPreview);
		var audioIcon = MakeIconLabel(UnicodeIcons.AUDIO, 32, ColorTextSecondary, "GenericAudioIcon_Label");
		audioIcon.HorizontalAlignment = HorizontalAlignment.Center;
		_genericAudioPanel.AddChild(audioIcon);
		_lblGenericAudioName = MakeLabel(string.Empty, 12, ColorText, "GenericAudioName_Label");
		_lblGenericAudioName.HorizontalAlignment = HorizontalAlignment.Center;
		_lblGenericAudioName.ClipText = true;
		_genericAudioPanel.AddChild(_lblGenericAudioName);
		var audioControls = new HBoxContainer { Name = "GenericAudioControls_HBoxContainer" };
		audioControls.Alignment = BoxContainer.AlignmentMode.Center;
		audioControls.AddThemeConstantOverride("separation", 10);
		_genericAudioPanel.AddChild(audioControls);
		_btnGenericAudioPlay = MakeFlatButton("BtnGenericAudioPlay_Button", TranslationServer.Translate("Play"), 11, Colors.White, new Vector2(84, 30));
		ApplySecondaryButtonStyle(_btnGenericAudioPlay);
		_btnGenericAudioPlay.Pressed += OnGenericAudioPlayPressed;
		audioControls.AddChild(_btnGenericAudioPlay);
		_lblGenericAudioTime = MakeLabel("0:00 / 0:00", 11, ColorTextSecondary, "GenericAudioTime_Label");
		audioControls.AddChild(_lblGenericAudioTime);
	}

	private void BuildNoiseWorkflowPanel(VBoxContainer parent)
	{
		var noiseCard = CreatePanel("NoiseWorkflowCard_PanelContainer", CreatePlate(ColorCardBackground, ColorBorder, 1, 8, 16, 14));
		noiseCard.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		parent.AddChild(noiseCard);
		_noisePanel = new NoiseTexturePanel();
		_noisePanel.Initialize(Hud, OnNoiseTextureSaved);
		noiseCard.AddChild(_noisePanel);
	}

	private void BuildQueueResizeHandle(HBoxContainer bodyRow)
	{
		_queueResizeHandle = new Control
		{
			Name = "QueueResizeHandle_Control",
			CustomMinimumSize = new Vector2(5, 0),
			MouseFilter = MouseFilterEnum.Stop,
			MouseDefaultCursorShape = CursorShape.Hsize,
			TooltipText = TranslationServer.Translate("Drag to resize the queue")
		};
		_queueResizeHandle.GuiInput += OnQueueResizeHandleGuiInput;
		bodyRow.AddChild(_queueResizeHandle);
	}

	private void BuildQueuePanel(HBoxContainer bodyRow)
	{
		StyleBoxFlat queueStyle = CreatePlate(ColorRailBackground, ColorBorder, 0, 0);
		queueStyle.BorderWidthLeft = 1;
		_queuePanel = CreatePanel("QueuePanel_PanelContainer", queueStyle);
		_queuePanel.CustomMinimumSize = new Vector2(400, 0);
		_queuePanel.SizeFlagsHorizontal = SizeFlags.Fill;
		_queuePanel.SizeFlagsVertical = SizeFlags.ExpandFill;
		bodyRow.AddChild(_queuePanel);
		var queueColumn = new VBoxContainer { Name = "QueueColumn_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
		queueColumn.AddThemeConstantOverride("separation", 8);
		_queuePanel.AddChild(queueColumn);

		_queueHeaderRow = new HBoxContainer { Name = "QueueHeaderRow_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_queueHeaderRow.AddThemeConstantOverride("separation", 6);
		queueColumn.AddChild(_queueHeaderRow);
		var queueTitle = MakeLabel(TranslationServer.Translate("Queue"), 15, ColorText, "QueueTitle_Label");
		queueTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		queueTitle.VerticalAlignment = VerticalAlignment.Center;
		_queueHeaderRow.AddChild(queueTitle);

		_optQueueMapFilter = new OptionButton { Name = "OptQueueMapFilter_OptionButton", CustomMinimumSize = new Vector2(118, 28), FocusMode = FocusModeEnum.None };
		_optQueueMapFilter.AddThemeFontSizeOverride("font_size", 11);
		ApplyOptionButtonStyle(_optQueueMapFilter);
		_optQueueMapFilter.ItemSelected += OnQueueMapFilterSelected;
		_queueHeaderRow.AddChild(_optQueueMapFilter);

		_btnQueuePause = MakeFlatButton("BtnQueuePause_Button", TranslationServer.Translate("Pause"), 11, Colors.White, new Vector2(88, 28));
		_btnQueuePause.Pressed += OnQueuePausePressed;
		_queueHeaderRow.AddChild(_btnQueuePause);

		var summaryRow = new HBoxContainer { Name = "QueueSummaryRow_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		summaryRow.AddThemeConstantOverride("separation", 6);
		queueColumn.AddChild(summaryRow);
		_queueSummaryDot = new Panel { Name = "QueueSummaryDot_Panel", CustomMinimumSize = new Vector2(8, 8), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
		_queueSummaryDot.AddThemeStyleboxOverride("panel", CreatePlate(ColorTextMuted, ColorTextMuted, 0, 4));
		summaryRow.AddChild(_queueSummaryDot);
		_lblQueueSummary = MakeLabel(string.Empty, 11, ColorTextSecondary, "LblQueueSummary_Label");
		_lblQueueSummary.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_lblQueueSummary.ClipText = true;
		summaryRow.AddChild(_lblQueueSummary);
		_btnQueueClearFinished = MakeFlatButton("BtnQueueClearFinished_Button", TranslationServer.Translate("Clear Finished"), 10, Colors.White, new Vector2(104, 24));
		_btnQueueClearFinished.TooltipText = TranslationServer.Translate("Remove completed items from the queue");
		_btnQueueClearFinished.Pressed += OnQueueClearFinishedPressed;
		ApplySecondaryButtonStyle(_btnQueueClearFinished);
		_btnQueueClearFinished.AddThemeColorOverride("font_color", Colors.White);
		_btnQueueClearFinished.AddThemeColorOverride("font_hover_color", Colors.White);
		_btnQueueClearFinished.AddThemeColorOverride("font_pressed_color", Colors.White);
		_btnQueueClearFinished.AddThemeColorOverride("font_disabled_color", ColorTextMuted);
		summaryRow.AddChild(_btnQueueClearFinished);

		_btnQueueClearFailures = MakeFlatButton("BtnQueueClearFailures_Button", TranslationServer.Translate("Clear Failures"), 10, Colors.White, new Vector2(104, 24));
		_btnQueueClearFailures.TooltipText = TranslationServer.Translate("Remove failed and cancelled items from the queue");
		_btnQueueClearFailures.Pressed += OnQueueClearFailuresPressed;
		ApplySecondaryButtonStyle(_btnQueueClearFailures);
		_btnQueueClearFailures.AddThemeColorOverride("font_color", Colors.White);
		_btnQueueClearFailures.AddThemeColorOverride("font_hover_color", Colors.White);
		_btnQueueClearFailures.AddThemeColorOverride("font_pressed_color", Colors.White);
		_btnQueueClearFailures.AddThemeColorOverride("font_disabled_color", ColorTextMuted);
		summaryRow.AddChild(_btnQueueClearFailures);

		queueColumn.AddChild(new ColorRect { Name = "QueueHeaderDivider_ColorRect", Color = ColorBorder, CustomMinimumSize = new Vector2(0, 1) });

		_lblQueuePendingRemaining = MakeLabel(string.Empty, 10, ColorTextSecondary, "LblQueuePendingRemaining_Label");
		_lblQueuePendingRemaining.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_lblQueuePendingRemaining.ClipText = true;
		queueColumn.AddChild(_lblQueuePendingRemaining);
		LocalizedText.Bind(_lblQueuePendingRemaining, RenderQueuePendingRemainingText);

		var split = new VSplitContainer { Name = "QueueSplit_VSplitContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
		queueColumn.AddChild(split);
		_queueListScroll = new ScrollContainer
		{
			Name = "QueueScroll_ScrollContainer",
			CustomMinimumSize = new Vector2(0, 120),
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			SizeFlagsVertical = SizeFlags.ExpandFill,
			HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
		};
		split.AddChild(_queueListScroll);
		_queueList = new VBoxContainer { Name = "QueueList_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_queueList.AddThemeConstantOverride("separation", 4);
		_queueListScroll.AddChild(_queueList);

		_queueDetailScroll = new ScrollContainer
		{
			Name = "QueueDetailScroll_ScrollContainer",
			CustomMinimumSize = new Vector2(0, 140),
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			SizeFlagsVertical = SizeFlags.ExpandFill,
			HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
		};
		split.AddChild(_queueDetailScroll);
		var detailColumn = new VBoxContainer { Name = "QueueDetailColumn_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		detailColumn.AddThemeConstantOverride("separation", 6);
		_queueDetailScroll.AddChild(detailColumn);
		_queueDetailPlaceholder = MakeWrappedLabel(TranslationServer.Translate("Select an item to see its details here."), 11, ColorTextMuted, 0);
		_queueDetailPlaceholder.Name = "QueueDetailPlaceholder_Label";
		_queueDetailPlaceholder.HorizontalAlignment = HorizontalAlignment.Center;
		detailColumn.AddChild(_queueDetailPlaceholder);

		_queueDetailVBox = new VBoxContainer { Name = "QueueDetailVBox_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
		_queueDetailVBox.AddThemeConstantOverride("separation", 6);
		detailColumn.AddChild(_queueDetailVBox);
		_lblQueueDetailTitle = MakeLabel(string.Empty, 13, ColorText, "LblQueueDetailTitle_Label");
		_lblQueueDetailTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_lblQueueDetailTitle.ClipText = true;
		_lblQueueDetailTitle.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		_queueDetailVBox.AddChild(_lblQueueDetailTitle);
		var detailMetaRow = new HBoxContainer { Name = "QueueDetailMetaRow_HBoxContainer" };
		detailMetaRow.AddThemeConstantOverride("separation", 6);
		_queueDetailVBox.AddChild(detailMetaRow);
		_queueDetailWorkflowChip = CreatePanel("QueueDetailWorkflowChip_PanelContainer", CreatePlate(ColorQueueItemBackground, ColorBorder, 0, 4, 6, 2));
		_lblQueueDetailWorkflowChip = MakeLabel(string.Empty, 9, ColorTextSecondary, "QueueDetailWorkflowChipLabel_Label");
		_queueDetailWorkflowChip.AddChild(_lblQueueDetailWorkflowChip);
		detailMetaRow.AddChild(_queueDetailWorkflowChip);
		_lblQueueDetailMap = MakeLabel(string.Empty, 10, ColorTextSecondary, "QueueDetailMapLabel_Label");
		detailMetaRow.AddChild(_lblQueueDetailMap);
		_lblQueueDetailProgress = MakeWrappedLabel(string.Empty, 12, ColorAccentText, 0);
		_lblQueueDetailProgress.Name = "LblQueueDetailProgress_Label";
		_queueDetailVBox.AddChild(_lblQueueDetailProgress);

		(Button assetsToggle, Label assetsChevron, VBoxContainer assetsBody) = CreateCollapsibleSection(_queueDetailVBox, "QueueDetailAssets", TranslationServer.Translate("ASSETS GENERATED SO FAR"), _queueAssetsExpanded);
		_queueDetailAssetsChevron = assetsChevron;
		_queueDetailAssetsBody = assetsBody;
		assetsToggle.Pressed += () => _queueAssetsExpanded = ToggleCollapsibleSection(_queueAssetsExpanded, _queueDetailAssetsChevron, _queueDetailAssetsBody);
		_queueDetailAssets = new VBoxContainer { Name = "QueueDetailAssets_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_queueDetailAssets.AddThemeConstantOverride("separation", 3);
		_queueDetailAssetsBody.AddChild(_queueDetailAssets);

		(Button stepsToggle, Label stepsChevron, VBoxContainer stepsBody) = CreateCollapsibleSection(_queueDetailVBox, "QueueDetailSteps", TranslationServer.Translate("UNFINISHED STEPS REMAINING"), _queueStepsExpanded);
		_queueDetailStepsChevron = stepsChevron;
		_queueDetailStepsBody = stepsBody;
		stepsToggle.Pressed += () => _queueStepsExpanded = ToggleCollapsibleSection(_queueStepsExpanded, _queueDetailStepsChevron, _queueDetailStepsBody);
		_queueDetailSteps = new VBoxContainer { Name = "QueueDetailSteps_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_queueDetailSteps.AddThemeConstantOverride("separation", 3);
		_queueDetailStepsBody.AddChild(_queueDetailSteps);

		var notePanel = CreatePanel("QueueFooterNote_PanelContainer", CreatePlate(ColorOptionsBackground, ColorSubtleBorder, 1, 6, 10, 8));
		queueColumn.AddChild(notePanel);
		var noteLabel = MakeWrappedLabel(TranslationServer.Translate("Queue items keep running when you close the window."), 10, ColorTextSecondary, 0);
		noteLabel.Name = "QueueFooterNote_Label";
		notePanel.AddChild(noteLabel);
	}

	private (Button Button, Label Chevron, VBoxContainer Body) CreateCollapsibleSection(Control parent, string nodePrefix, string title, bool initiallyExpanded)
	{
		var button = new Button
		{
			Name = $"{nodePrefix}_Toggle_Button",
			CustomMinimumSize = new Vector2(0, 24),
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			FocusMode = FocusModeEnum.None,
			MouseDefaultCursorShape = CursorShape.PointingHand
		};
		button.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
		button.AddThemeStyleboxOverride("hover", new StyleBoxEmpty());
		button.AddThemeStyleboxOverride("pressed", new StyleBoxEmpty());
		button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
		var margin = new MarginContainer { Name = $"{nodePrefix}_ToggleMargin_MarginContainer", MouseFilter = MouseFilterEnum.Ignore };
		margin.SetAnchorsPreset(LayoutPreset.FullRect);
		var row = new HBoxContainer { Name = $"{nodePrefix}_ToggleRow_HBoxContainer", MouseFilter = MouseFilterEnum.Ignore };
		row.AddThemeConstantOverride("separation", 6);
		margin.AddChild(row);
		var chevron = MakeIconLabel(initiallyExpanded ? UnicodeIcons.CHEVRON_DOWN : UnicodeIcons.CHEVRON_RIGHT, 9, ColorTextMuted, $"{nodePrefix}_Chevron_Label");
		chevron.VerticalAlignment = VerticalAlignment.Center;
		row.AddChild(chevron);
		var titleLabel = MakeLabel(title, 10, ColorTextMuted, $"{nodePrefix}_Title_Label");
		titleLabel.VerticalAlignment = VerticalAlignment.Center;
		titleLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		row.AddChild(titleLabel);
		button.AddChild(margin);
		parent.AddChild(button);
		var body = new VBoxContainer { Name = $"{nodePrefix}_Body_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = initiallyExpanded };
		body.AddThemeConstantOverride("separation", 3);
		parent.AddChild(body);
		return (button, chevron, body);
	}

	private static bool ToggleCollapsibleSection(bool expanded, Label chevron, VBoxContainer body)
	{
		bool next = !expanded;
		body.Visible = next;
		chevron.Text = next ? UnicodeIcons.CHEVRON_DOWN : UnicodeIcons.CHEVRON_RIGHT;
		return next;
	}

	private void BuildStatusBar()
	{
		StyleBoxFlat statusStyle = CreatePlate(ColorWindowBackground, ColorBorder, 0, 0, 14, 5);
		statusStyle.BorderWidthTop = 1;
		_statusBarPanel = CreatePanel("StatusBar_PanelContainer", statusStyle);
		_statusBarPanel.CustomMinimumSize = new Vector2(0, 28);
		MainVBox.AddChild(_statusBarPanel);
		var statusRow = new HBoxContainer { Name = "StatusBarRow_HBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		statusRow.AddThemeConstantOverride("separation", 6);
		_statusBarPanel.AddChild(statusRow);
		_statusBarIcon = MakeIconLabel(UnicodeIcons.CHECK_CIRCLE, 10, ColorSuccess, "StatusBarIcon_Label");
		_statusBarIcon.VerticalAlignment = VerticalAlignment.Center;
		_statusBarIcon.Visible = false;
		statusRow.AddChild(_statusBarIcon);
		_statusBarLabel = MakeLabel(string.Empty, 11, ColorTextSecondary, "StatusBarLabel_Label");
		_statusBarLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_statusBarLabel.VerticalAlignment = VerticalAlignment.Center;
		_statusBarLabel.ClipText = true;
		statusRow.AddChild(_statusBarLabel);
	}

	private Label MakeLabel(string text, int fontSize, Color color, string name)
	{
		var label = new Label { Name = name, Text = text, MouseFilter = MouseFilterEnum.Ignore };
		label.AddThemeFontSizeOverride("font_size", fontSize);
		label.AddThemeColorOverride("font_color", color);
		return label;
	}

	private Label MakeWrappedLabel(string text, int fontSize, Color color, float minimumWidth)
	{
		var label = MakeLabel(text, fontSize, color, "Label_Label");
		label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		label.CustomMinimumSize = new Vector2(minimumWidth, 0);
		label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		return label;
	}

	private Label MakeIconLabel(string glyph, int fontSize, Color color, string name)
	{
		var label = MakeLabel(glyph, fontSize, color, name);
		var font = Hud?.GetFontAwesomeFont();
		if (font != null) label.AddThemeFontOverride("font", font);
		return label;
	}

	private Button MakeFlatButton(string name, string text, int fontSize, Color textColor, Vector2? minimumSize)
	{
		var button = new Button
		{
			Name = name,
			Text = text,
			FocusMode = FocusModeEnum.None,
			MouseDefaultCursorShape = CursorShape.PointingHand
		};
		button.AddThemeConstantOverride("icon_max_width", 0);
		button.AddThemeFontSizeOverride("font_size", fontSize);
		button.AddThemeColorOverride("font_color", textColor);
		button.AddThemeColorOverride("font_hover_color", textColor);
		button.AddThemeColorOverride("font_pressed_color", textColor);
		button.AddThemeColorOverride("font_focus_color", textColor);
		button.AddThemeColorOverride("font_disabled_color", ColorTextMuted);
		if (minimumSize.HasValue) button.CustomMinimumSize = minimumSize.Value;
		return button;
	}

	private Button MakeToolButton(string name, string text, string tooltip)
	{
		Button button = MakeFlatButton(name, text, 10, ColorChipText, new Vector2(0, 24));
		button.TooltipText = tooltip;
		ApplyChipButtonStyle(button, false);
		return button;
	}

	private Button CreateTabButton(string name, Action onPressed)
	{
		Button button = MakeFlatButton(name, string.Empty, 11, ColorTextSecondary, new Vector2(0, 30));
		ApplyTabButtonStyle(button, false);
		button.Pressed += onPressed;
		return button;
	}

	private Button CreatePrimaryButton(string name, string text, out Label shortcutHint)
	{
		var button = MakeFlatButton(name, text, 14, Colors.White, new Vector2(0, 40));
		button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		ApplyAccentButtonStyle(button);
		shortcutHint = MakeLabel("Ctrl+Enter", 10, ColorShortcutText, $"{name}_ShortcutHint_Label");
		shortcutHint.AnchorLeft = 1;
		shortcutHint.AnchorRight = 1;
		shortcutHint.AnchorTop = 0.5f;
		shortcutHint.AnchorBottom = 0.5f;
		shortcutHint.OffsetLeft = -88;
		shortcutHint.OffsetRight = -14;
		shortcutHint.OffsetTop = -8;
		shortcutHint.OffsetBottom = 8;
		shortcutHint.HorizontalAlignment = HorizontalAlignment.Right;
		button.AddChild(shortcutHint);
		return button;
	}

	private static PanelContainer CreatePanel(string name, StyleBox style)
	{
		var panel = new PanelContainer { Name = name };
		panel.AddThemeStyleboxOverride("panel", style);
		return panel;
	}

	private static StyleBoxFlat CreatePlate(Color background, Color border, int borderWidth, int cornerRadius, int horizontalPadding = 0, int verticalPadding = 0)
	{
		var style = new StyleBoxFlat { BgColor = background, BorderColor = border };
		style.SetBorderWidthAll(borderWidth);
		style.SetCornerRadiusAll(cornerRadius);
		style.ContentMarginLeft = horizontalPadding;
		style.ContentMarginRight = horizontalPadding;
		style.ContentMarginTop = verticalPadding;
		style.ContentMarginBottom = verticalPadding;
		return style;
	}

	private static StyleBoxFlat CreateDropZoneStyle(bool hasError)
	{
		return CreatePlate(ColorFieldBackground, hasError ? ColorError : ColorDropZoneBorder, hasError ? 2 : 1, 6, 10, 10);
	}

	private static StyleBoxFlat CreateQueueItemStyle(bool isSelected, bool isHover)
	{
		Color background = isHover ? ColorQueueItemHover : ColorQueueItemBackground;
		Color border = isSelected ? ColorAccent : ColorBorder;
		return CreatePlate(background, border, isSelected ? 2 : 1, 6, 8, 7);
	}

	private static void ApplyFlatBorderlessButtonStyle(Button button)
	{
		button.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
		button.AddThemeStyleboxOverride("hover", CreatePlate(ColorQueueItemHover, ColorQueueItemHover, 0, 4));
		button.AddThemeStyleboxOverride("pressed", CreatePlate(ColorQueueItemBackground, ColorQueueItemBackground, 0, 4));
		button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
	}

	private static void ApplyAccentButtonStyle(Button button)
	{
		button.AddThemeStyleboxOverride("normal", CreatePlate(ColorAccent, ColorAccent, 0, 6, 12, 6));
		button.AddThemeStyleboxOverride("hover", CreatePlate(ColorAccentHover, ColorAccentHover, 0, 6, 12, 6));
		button.AddThemeStyleboxOverride("pressed", CreatePlate(ColorAccentPressed, ColorAccentPressed, 0, 6, 12, 6));
		button.AddThemeStyleboxOverride("disabled", CreatePlate(ColorDisabledBackground, ColorDisabledBackground, 0, 6, 12, 6));
		button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
	}

	private static void ApplySecondaryButtonStyle(Button button)
	{
		button.AddThemeStyleboxOverride("normal", CreatePlate(ColorQueueItemBackground, ColorBorder, 1, 6, 10, 5));
		button.AddThemeStyleboxOverride("hover", CreatePlate(ColorQueueItemHover, ColorDropZoneBorder, 1, 6, 10, 5));
		button.AddThemeStyleboxOverride("pressed", CreatePlate(ColorOptionsBackground, ColorAccent, 1, 6, 10, 5));
		button.AddThemeStyleboxOverride("disabled", CreatePlate(ColorOptionsBackground, ColorSubtleBorder, 1, 6, 10, 5));
		button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
	}

	private static void ApplyChipButtonStyle(Button button, bool active)
	{
		button.AddThemeStyleboxOverride("normal", CreatePlate(active ? ColorAccent : ColorQueueItemBackground, active ? ColorAccent : ColorBorder, 1, 4, 10, 4));
		button.AddThemeStyleboxOverride("hover", CreatePlate(active ? ColorAccentHover : ColorQueueItemHover, active ? ColorAccentHover : ColorDropZoneBorder, 1, 4, 10, 4));
		button.AddThemeStyleboxOverride("pressed", CreatePlate(active ? ColorAccentPressed : ColorOptionsBackground, ColorAccent, 1, 4, 10, 4));
		button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
		Color textColor = active ? Colors.White : ColorChipText;
		button.AddThemeColorOverride("font_color", textColor);
		button.AddThemeColorOverride("font_hover_color", Colors.White);
		button.AddThemeColorOverride("font_pressed_color", Colors.White);
	}

	private static void ApplyTabButtonStyle(Button button, bool active)
	{
		StyleBoxFlat normal = CreatePlate(ColorTransparent, ColorTransparent, 0, 0, 8, 5);
		if (active)
		{
			normal.BorderColor = ColorAccent;
			normal.BorderWidthBottom = 2;
		}
		StyleBoxFlat hover = CreatePlate(ColorTransparent, ColorTransparent, 0, 0, 8, 5);
		if (active)
		{
			hover.BorderColor = ColorAccent;
			hover.BorderWidthBottom = 2;
		}
		button.AddThemeStyleboxOverride("normal", normal);
		button.AddThemeStyleboxOverride("hover", hover);
		button.AddThemeStyleboxOverride("pressed", normal);
		button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
		Color textColor = active ? ColorText : ColorTextSecondary;
		button.AddThemeColorOverride("font_color", textColor);
		button.AddThemeColorOverride("font_hover_color", ColorText);
		button.AddThemeColorOverride("font_pressed_color", ColorText);
	}

	private static void ApplyOptionButtonStyle(OptionButton option)
	{
		option.AddThemeStyleboxOverride("normal", CreatePlate(ColorQueueItemBackground, ColorBorder, 1, 6, 8, 4));
		option.AddThemeStyleboxOverride("hover", CreatePlate(ColorQueueItemHover, ColorDropZoneBorder, 1, 6, 8, 4));
		option.AddThemeStyleboxOverride("pressed", CreatePlate(ColorOptionsBackground, ColorAccent, 1, 6, 8, 4));
		option.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
		option.AddThemeColorOverride("font_color", ColorText);
		option.AddThemeColorOverride("font_hover_color", ColorText);
		option.AddThemeColorOverride("font_pressed_color", ColorText);
		option.AddThemeColorOverride("font_focus_color", ColorText);
	}

	private static void ApplyIconButtonStyle(Button button, int size)
	{
		button.CustomMinimumSize = new Vector2(size, size);
		button.AddThemeStyleboxOverride("normal", CreatePlate(ColorOptionsBackground, ColorBorder, 1, 4));
		button.AddThemeStyleboxOverride("hover", CreatePlate(ColorQueueItemHover, ColorDropZoneBorder, 1, 4));
		button.AddThemeStyleboxOverride("pressed", CreatePlate(ColorQueueItemBackground, ColorAccent, 1, 4));
		button.AddThemeStyleboxOverride("disabled", CreatePlate(ColorOptionsBackground, ColorSubtleBorder, 1, 4));
		button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
	}

	private void ApplyPauseButtonStyle(bool paused)
	{
		if (paused)
		{
			_btnQueuePause.AddThemeStyleboxOverride("normal", CreatePlate(ColorWarning, ColorWarning, 0, 6, 10, 4));
			_btnQueuePause.AddThemeStyleboxOverride("hover", CreatePlate(Color.FromHtml("#FCD34D"), Color.FromHtml("#FCD34D"), 0, 6, 10, 4));
			_btnQueuePause.AddThemeStyleboxOverride("pressed", CreatePlate(Color.FromHtml("#F59E0B"), Color.FromHtml("#F59E0B"), 0, 6, 10, 4));
			_btnQueuePause.AddThemeColorOverride("font_color", ColorWindowBackground);
			_btnQueuePause.AddThemeColorOverride("font_hover_color", ColorWindowBackground);
			_btnQueuePause.AddThemeColorOverride("font_pressed_color", ColorWindowBackground);
		}
		else
		{
			ApplySecondaryButtonStyle(_btnQueuePause);
			_btnQueuePause.AddThemeColorOverride("font_color", Colors.White);
			_btnQueuePause.AddThemeColorOverride("font_hover_color", Colors.White);
			_btnQueuePause.AddThemeColorOverride("font_pressed_color", Colors.White);
		}
		_btnQueuePause.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
	}

	private static void ApplyLineEditStyle(LineEdit edit, int fontSize, bool accentBorder)
	{
		edit.AddThemeStyleboxOverride("normal", CreatePlate(ColorFieldBackground, accentBorder ? ColorAccent : ColorBorder, accentBorder ? 2 : 1, 6, 9, 5));
		edit.AddThemeStyleboxOverride("focus", CreatePlate(ColorFieldBackground, ColorAccent, 2, 6, 9, 5));
		edit.AddThemeStyleboxOverride("read_only", CreatePlate(ColorFieldBackground, ColorSubtleBorder, 1, 6, 9, 5));
		edit.AddThemeColorOverride("font_color", ColorText);
		edit.AddThemeColorOverride("font_placeholder_color", ColorTextMuted);
		edit.AddThemeColorOverride("caret_color", ColorAccent);
		edit.AddThemeColorOverride("selection_color", new Color(ColorAccent.R, ColorAccent.G, ColorAccent.B, 0.35f));
		edit.AddThemeFontSizeOverride("font_size", fontSize);
		edit.FocusMode = FocusModeEnum.All;
	}

	private static void ApplyTextEditStyle(TextEdit edit, int fontSize, bool accentBorder)
	{
		edit.AddThemeStyleboxOverride("normal", CreatePlate(ColorFieldBackground, accentBorder ? ColorAccent : ColorBorder, accentBorder ? 2 : 1, 6, 9, 7));
		edit.AddThemeStyleboxOverride("focus", CreatePlate(ColorFieldBackground, ColorAccent, 2, 6, 9, 7));
		edit.AddThemeStyleboxOverride("read_only", CreatePlate(ColorFieldBackground, ColorSubtleBorder, 1, 6, 9, 7));
		edit.AddThemeColorOverride("font_color", ColorText);
		edit.AddThemeColorOverride("font_placeholder_color", ColorTextMuted);
		edit.AddThemeColorOverride("caret_color", ColorAccent);
		edit.AddThemeColorOverride("selection_color", new Color(ColorAccent.R, ColorAccent.G, ColorAccent.B, 0.35f));
		edit.AddThemeFontSizeOverride("font_size", fontSize);
		edit.FocusMode = FocusModeEnum.All;
	}

	private string GetWorkflowIcon(string workflowKind)
	{
		return workflowKind switch
		{
			AssetWorkflowKinds.Reference3D => UnicodeIcons.CUBE,
			AssetWorkflowKinds.Animation => UnicodeIcons.PLAY,
			AssetWorkflowKinds.Decals => UnicodeIcons.PAINT_BRUSH,
			AssetWorkflowKinds.Tilesheets => UnicodeIcons.GRID_QUAD,
			AssetWorkflowKinds.Icons => UnicodeIcons.STAR,
			AssetWorkflowKinds.SpellSpritesheets => UnicodeIcons.WAND_SPARKLES,
			AssetWorkflowKinds.Skyboxes => UnicodeIcons.CLOUD_SUN,
			AssetWorkflowKinds.Ribbons => UnicodeIcons.WIND,
			AssetWorkflowKinds.Vfx => UnicodeIcons.FIRE,
			AssetWorkflowKinds.SoundEffects => UnicodeIcons.BURST,
			AssetWorkflowKinds.Music => UnicodeIcons.AUDIO,
			AssetWorkflowKinds.VoiceLines => UnicodeIcons.MICROPHONE,
			AssetWorkflowKinds.VoiceSet => UnicodeIcons.MICROPHONE,
			GenerateNoiseWorkflowKind => UnicodeIcons.NOISE,
			_ => UnicodeIcons.CUBE
		};
	}
}
