using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.UI;
using Realm.Shared.Distribution;
using Realm.Shared.Metadata;
using Realm.Shared.Services;

namespace Realm.Client.UI.MapEditor;

[GlobalClass]
public partial class MapSettingsDialog : FloatingDialogBase
{
	public MapSettingsDialog() { }

	private LineEdit _txtMapName = null!;
	private TextEdit _txtMapDescription = null!;
	private LineEdit _txtMapVersion = null!;
	private LineEdit _txtDiscordInvite = null!;
	private Label _discordInviteStatus = null!;
	private OptionButton _optMapType = null!;
	private MapTagMenu _tagMenu = null!;
	private HFlowContainer _tagChips = null!;
	private readonly List<string> _selectedTags = new();
	private OptionButton _optSkybox = null!;
	private SpinBox _spinGrassRange = null!;
	private readonly List<string> _skyboxFiles = new();
	private bool _suppressSkyboxSelection;
	private bool _skyboxListRebuilding;
	private bool _filteringMapName;

	private Label? _lblCamLeftVal;
	private Label? _lblCamRightVal;
	private Label? _lblCamTopVal;
	private Label? _lblCamBottomVal;

	private Label _lblMapWidthVal = null!;
	private Label _lblMapHeightVal = null!;
	private Button _btnScaleMap = null!;

	private const float CameraBoundsShiftStep = 5.0f;

	public int SelectedMapTypeIndex => _optMapType?.Selected ?? 0;

	public MapSettingsDialog(MapEditorHUD hud)
		: base(hud, TranslationServer.Translate("Map Settings"), new Vector2(510, 520))
	{
		SetUncompressedPanelTexture("res://Assets/UI/map_editor_usability_settings.webp", 55, 15, 60, 60);
		if (TitleLabel?.GetParent() is MarginContainer titleMargin)
		{
			titleMargin.AddThemeConstantOverride("margin_top", -42);
		}
		if (CloseButton?.GetParent() is MarginContainer closeMargin)
		{
			closeMargin.AddThemeConstantOverride("margin_top", -32);
		}
		SetFooterCloseOnly("CLOSE");
		FooterHBox.Alignment = BoxContainer.AlignmentMode.Center;
		BuildControls();
	}

	private void BuildControls()
	{
		var contentVBox = SetupMainContainers();

		BuildNamePanel(contentVBox);
		BuildDescriptionPanel(contentVBox);
		BuildVersionPanel(contentVBox);
		BuildDiscordInvitePanel(contentVBox);
		BuildMapTypePanel(contentVBox);
		BuildTagsPanel(contentVBox);
		BuildSkyboxPanel(contentVBox);
		BuildCameraBoundsPanel(contentVBox);
		BuildGroundCoverPanel(contentVBox);
		BuildMapSizePanel(contentVBox);

		RebuildTagsUI();
		RefreshSkyboxList();
	}

	private VBoxContainer SetupMainContainers()
	{
		var scroll = UIStyle.CreateScrollingBody();
		BodyContainer.AddChild(scroll);

		var contentVBox = new VBoxContainer();
		contentVBox.Name = "ContentVBox_VBoxContainer";
		contentVBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		contentVBox.AddThemeConstantOverride("separation", 8);
		scroll.AddChild(contentVBox);

		var topInfoSpacer = new Control();
		topInfoSpacer.Name = "TopInfoSpacer_Control";
		topInfoSpacer.CustomMinimumSize = new Vector2(0, 18);
		contentVBox.AddChild(topInfoSpacer);

		return contentVBox;
	}

	private void BuildNamePanel(VBoxContainer contentVBox)
	{
		var namePanel = CreateSectionBox(contentVBox, "🏷️ " + TranslationServer.Translate("Map Name"));
		_txtMapName = new LineEdit();
		_txtMapName.Name = "TxtMapName_LineEdit";
		_txtMapName.PlaceholderText = TranslationServer.Translate("Enter map name...");

		_txtMapName.TextChanged += (text) =>
		{
			if (_filteringMapName) return;

			string filtered = MapNameNormalizer.FilterAsciiMapName(text);
			if (!string.Equals(filtered, text, StringComparison.Ordinal))
			{
				_filteringMapName = true;
				int caretColumn = _txtMapName.CaretColumn;
				_txtMapName.Text = filtered;
				_txtMapName.CaretColumn = Math.Min(caretColumn, filtered.Length);
				_filteringMapName = false;
			}

			SaveMapProperties();
			Hud?.UpdateMapNameHeader();
		};
		namePanel.AddChild(_txtMapName);
	}

	private void BuildDescriptionPanel(VBoxContainer contentVBox)
	{
		var descriptionPanel = CreateSectionBox(contentVBox, TranslationServer.Translate("Map Description"));
		_txtMapDescription = new TextEdit();
		_txtMapDescription.Name = "TxtMapDescription_TextEdit";
		_txtMapDescription.PlaceholderText = TranslationServer.Translate("Describe your map for players...");
		_txtMapDescription.CustomMinimumSize = new Vector2(0, 90);
		_txtMapDescription.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_txtMapDescription.WrapMode = TextEdit.LineWrappingMode.Boundary;
		_txtMapDescription.AddThemeFontSizeOverride("font_size", 11);
		UIStyle.ApplyTextInput(_txtMapDescription);
		_txtMapDescription.TextChanged += () => SaveMapProperties();
		descriptionPanel.AddChild(_txtMapDescription);
	}

	private void BuildVersionPanel(VBoxContainer contentVBox)
	{
		var versionPanel = CreateSectionBox(contentVBox, "🔢 " + TranslationServer.Translate("Map Version"));
		_txtMapVersion = new LineEdit();
		_txtMapVersion.Name = "TxtMapVersion_LineEdit";
		_txtMapVersion.PlaceholderText = "1.0.0";
		_txtMapVersion.TextChanged += (_) => { SaveMapProperties(); };
		versionPanel.AddChild(_txtMapVersion);
	}

	private void BuildDiscordInvitePanel(VBoxContainer contentVBox)
	{
		var discordPanel = CreateSectionBox(contentVBox, TranslationServer.Translate("Discord server invite"));

		_txtDiscordInvite = new LineEdit();
		_txtDiscordInvite.Name = "TxtDiscordInvite_LineEdit";
		_txtDiscordInvite.PlaceholderText = "https://discord.gg/<code>";
		_txtDiscordInvite.TextChanged += (_) => SaveMapProperties();
		_txtDiscordInvite.FocusExited += () => SaveMapProperties();
		discordPanel.AddChild(_txtDiscordInvite);

		var helper = new Label();
		helper.Name = "DiscordInviteHelper_Label";
		helper.Text = TranslationServer.Translate("In Discord, open Server Settings → Invites → Create Invite, set Expire After to Never and Max Uses to No Limit, then paste the invite link here. Do not use a temporary or single-use invite.");
		helper.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		helper.CustomMinimumSize = new Vector2(360, 0);
		helper.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		helper.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		helper.AddThemeFontSizeOverride("font_size", 11);
		discordPanel.AddChild(helper);

		_discordInviteStatus = new Label();
		_discordInviteStatus.Name = "DiscordInviteStatus_Label";
		_discordInviteStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_discordInviteStatus.CustomMinimumSize = new Vector2(360, 0);
		_discordInviteStatus.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_discordInviteStatus.AddThemeFontSizeOverride("font_size", 11);
		_discordInviteStatus.Visible = false;
		discordPanel.AddChild(_discordInviteStatus);
	}

	private void BuildMapTypePanel(VBoxContainer contentVBox)
	{
		var mapTypePanel = CreateSectionBox(contentVBox, TranslationServer.Translate("Map Type"));
		_optMapType = new OptionButton();
		_optMapType.Name = "OptMapType_OptionButton";
		_optMapType.FocusMode = FocusModeEnum.None;
		_optMapType.AddItem(TranslationServer.Translate("Custom Map"), 0);
		_optMapType.AddItem(TranslationServer.Translate("Asset Pack"), 1);
		_optMapType.ItemSelected += (idx) =>
		{
			RebuildTagsUI();
			SaveMapProperties();
		};
		mapTypePanel.AddChild(_optMapType);
	}

	private void BuildTagsPanel(VBoxContainer contentVBox)
	{
		var tagsPanel = CreateSectionBox(contentVBox, TranslationServer.Translate("Map Tags & Category"));

		_tagMenu = new MapTagMenu();
		_tagMenu.Name = "TagMenu_MenuButton";
		_tagMenu.CustomMinimumSize = new Vector2(0, 28);
		tagsPanel.AddChild(_tagMenu);

		_tagChips = new HFlowContainer();
		_tagChips.Name = "TagChips_HFlowContainer";
		_tagChips.AddThemeConstantOverride("h_separation", 4);
		_tagChips.AddThemeConstantOverride("v_separation", 4);
		_tagChips.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		tagsPanel.AddChild(_tagChips);
	}

	private void BuildSkyboxPanel(VBoxContainer contentVBox)
	{
		var skyboxPanel = CreateSectionBox(contentVBox, "🌅 " + TranslationServer.Translate("Skybox Environment"));
		_optSkybox = new OptionButton();
		_optSkybox.Name = "OptSkybox_OptionButton";
		_optSkybox.FocusMode = FocusModeEnum.None;
		_optSkybox.ItemSelected += OnSkyboxSelected;
		skyboxPanel.AddChild(_optSkybox);

		var btnEnvConfig = new Button();
		btnEnvConfig.Name = "BtnEnvConfig_Button";
		btnEnvConfig.Set("icon_max_width", 0);
		btnEnvConfig.Text = "💡 " + TranslationServer.Translate("Configure Weather & Lighting Presets");
		btnEnvConfig.Pressed += () => Hud?.OpenEnvironmentConfigDialog();
		skyboxPanel.AddChild(btnEnvConfig);
	}

	private void OnSkyboxSelected(long index)
	{
		if (_suppressSkyboxSelection) return;

		int idx = (int)index;
		if (idx < 0 || idx >= _skyboxFiles.Count) return;

		string selectedFile = _skyboxFiles[idx];
		string relPath = string.IsNullOrEmpty(selectedFile)
			? string.Empty
			: selectedFile.Contains("/") || selectedFile.Contains("\\")
				? selectedFile
				: $"Assets/skyboxes/{selectedFile}";

		string currentPath = GameContext.Host?.EditorSkyboxPath ?? string.Empty;
		bool unchanged = relPath.Length == 0
			? currentPath.Length == 0
			: string.Equals(Path.GetFileName(relPath), Path.GetFileName(currentPath), StringComparison.OrdinalIgnoreCase);
		if (unchanged) return;

		GameContext.Host?.SetSkyboxTexture(relPath);
	}

	private void BuildCameraBoundsPanel(VBoxContainer contentVBox)
	{
		var camBoundsPanel = CreateSectionBox(contentVBox, TranslationServer.Translate("Camera Boundaries"));
		var camGrid = new GridContainer();
		camGrid.Name = "CamGrid_GridContainer";
		camGrid.Columns = 3;
		camGrid.AddThemeConstantOverride("h_separation", 6);
		camGrid.AddThemeConstantOverride("v_separation", 4);
		camBoundsPanel.AddChild(camGrid);

		BuildCameraBoundsLeftControls(camGrid);
		BuildCameraBoundsRightControls(camGrid);
		BuildCameraBoundsTopControls(camGrid);
		BuildCameraBoundsBottomControls(camGrid);
	}

	private void BuildCameraBoundsLeftControls(GridContainer camGrid)
	{
		_lblCamLeftVal = BuildCameraBoundsControls(
			camGrid,
			() => GameContext.Host?.EditorCameraBoundsLeft ?? 0.0f,
			value => { if (GameContext.Host is { } host) host.EditorCameraBoundsLeft = value; },
			() => -(GameContext.Host?.GroundTerrain?.Width ?? 0),
			() => GameContext.Host?.EditorCameraBoundsRight ?? 0.0f,
			"Move Left boundary further left (West)",
			"Move Left boundary further right (East)");
	}

	private void BuildCameraBoundsRightControls(GridContainer camGrid)
	{
		_lblCamRightVal = BuildCameraBoundsControls(
			camGrid,
			() => GameContext.Host?.EditorCameraBoundsRight ?? 0.0f,
			value => { if (GameContext.Host is { } host) host.EditorCameraBoundsRight = value; },
			() => GameContext.Host?.EditorCameraBoundsLeft ?? 0.0f,
			() => (GameContext.Host?.GroundTerrain?.Width ?? 0),
			"Move Right boundary further left (West)",
			"Move Right boundary further right (East)");
	}

	private void BuildCameraBoundsTopControls(GridContainer camGrid)
	{
		_lblCamTopVal = BuildCameraBoundsControls(
			camGrid,
			() => GameContext.Host?.EditorCameraBoundsTop ?? 0.0f,
			value => { if (GameContext.Host is { } host) host.EditorCameraBoundsTop = value; },
			() => -(GameContext.Host?.GroundTerrain?.Depth ?? 0),
			() => GameContext.Host?.EditorCameraBoundsBottom ?? 0.0f,
			"Move Top boundary further North (Up)",
			"Move Top boundary further South (Down)");
	}

	private void BuildCameraBoundsBottomControls(GridContainer camGrid)
	{
		_lblCamBottomVal = BuildCameraBoundsControls(
			camGrid,
			() => GameContext.Host?.EditorCameraBoundsBottom ?? 0.0f,
			value => { if (GameContext.Host is { } host) host.EditorCameraBoundsBottom = value; },
			() => GameContext.Host?.EditorCameraBoundsTop ?? 0.0f,
			() => (GameContext.Host?.GroundTerrain?.Depth ?? 0),
			"Move Bottom boundary further North (Up)",
			"Move Bottom boundary further South (Down)");
	}

	private Label BuildCameraBoundsControls(
		GridContainer camGrid,
		Func<float> readBound,
		Action<float> writeBound,
		Func<float> readLowerLimit,
		Func<float> readUpperLimit,
		string decreaseTooltip,
		string increaseTooltip)
	{
		var valueLabel = CreateBadgeLabel();
		var decreaseButton = CreateControlButton(UnicodeIcons.ARROW_LEFT, decreaseTooltip, () => ShiftCameraBounds(readBound, writeBound, readLowerLimit, -CameraBoundsShiftStep));
		var increaseButton = CreateControlButton(UnicodeIcons.ARROW_RIGHT, increaseTooltip, () => ShiftCameraBounds(readBound, writeBound, readUpperLimit, CameraBoundsShiftStep));

		camGrid.AddChild(valueLabel);
		camGrid.AddChild(decreaseButton);
		camGrid.AddChild(increaseButton);

		return valueLabel;
	}

	private void ShiftCameraBounds(Func<float> readBound, Action<float> writeBound, Func<float> readLimit, float delta)
	{
		if (GameContext.Host?.GroundTerrain == null) return;

		Hud?.EnsureCameraBoundsVisible();
		float shiftedBound = readBound() + delta;
		float limit = readLimit();
		writeBound(delta < 0.0f ? Mathf.Max(limit, shiftedBound) : Mathf.Min(limit, shiftedBound));
		GameContext.Host.RebuildCameraBoundsOverlay();
		UpdateCameraBoundsUI();
	}

	private void BuildGroundCoverPanel(VBoxContainer contentVBox)
	{
		var groundCoverPanel = CreateSectionBox(contentVBox, "🌿 " + TranslationServer.Translate("Ground Cover"));
		var row = new HBoxContainer();
		row.Name = "GrassRangeRow_HBoxContainer";
		row.AddThemeConstantOverride("separation", 6);
		groundCoverPanel.AddChild(row);

		var label = new Label();
		label.Name = "LblGrassRange_Label";
		label.Text = TranslationServer.Translate("Grass draw distance");
		label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		row.AddChild(label);

		_spinGrassRange = new SpinBox();
		_spinGrassRange.Name = "SpinGrassRange_SpinBox";
		_spinGrassRange.MinValue = 0;
		_spinGrassRange.MaxValue = 640;
		_spinGrassRange.Step = 5;
		_spinGrassRange.Suffix = "m";
		_spinGrassRange.CustomMinimumSize = new Vector2(110, 0);
		_spinGrassRange.TooltipText = TranslationServer.Translate("How far from the camera grass is still drawn. Zero uses the engine default.");
		_spinGrassRange.SetValueNoSignal(Mathf.Round(GameContext.Host?.EditorGrassVisibilityRange ?? RuntimeTerrain.DefaultGrassVisibilityRange));
		_spinGrassRange.ValueChanged += (value) =>
		{
			if (GameContext.Host is not { } host) return;
			host.EditorGrassVisibilityRange = (float)value;
			SaveMapProperties();
		};
		row.AddChild(_spinGrassRange);
	}

	private void BuildMapSizePanel(VBoxContainer contentVBox)
	{
		var mapSizePanel = CreateSectionBox(contentVBox, TranslationServer.Translate("Map Dimensions"));
		var sizeGrid = new GridContainer();
		sizeGrid.Name = "SizeGrid_GridContainer";
		sizeGrid.Columns = 3;
		sizeGrid.AddThemeConstantOverride("h_separation", 6);
		sizeGrid.AddThemeConstantOverride("v_separation", 4);
		mapSizePanel.AddChild(sizeGrid);

		BuildMapWidthControls(sizeGrid);
		BuildMapHeightControls(sizeGrid);
		BuildScaleMapButton(mapSizePanel);
	}

	private void BuildMapWidthControls(GridContainer sizeGrid)
	{
		_lblMapWidthVal = CreateBadgeLabel();
		var btnWidthDec = CreateControlButton(UnicodeIcons.MINUS, "Decrease map tile columns (West)", () =>
		{
			if (GameContext.Host?.GroundTerrain == null) return;

			int w = GameContext.Host.GroundTerrain.Width;
			if (w <= 32) return;

			int targetW = Math.Max(32, (w % 32 == 0 ? w - 32 : (w / 32) * 32));
			GameContext.IEditorAPI.ResizeMap(targetW, GameContext.Host.GroundTerrain.Depth);
			UpdateCameraBoundsUI();
		});
		var btnWidthInc = CreateControlButton(UnicodeIcons.PLUS, "Increase map tile columns (East)", () =>
		{
			if (GameContext.Host?.GroundTerrain == null) return;

			int w = GameContext.Host.GroundTerrain.Width;
			if (w >= 512) return;

			int targetW = Math.Min(512, (w / 32 + 1) * 32);
			GameContext.IEditorAPI.ResizeMap(targetW, GameContext.Host.GroundTerrain.Depth);
			UpdateCameraBoundsUI();
		});
		sizeGrid.AddChild(_lblMapWidthVal);
		sizeGrid.AddChild(btnWidthDec);
		sizeGrid.AddChild(btnWidthInc);
	}

	private void BuildMapHeightControls(GridContainer sizeGrid)
	{
		_lblMapHeightVal = CreateBadgeLabel();
		var btnHeightDec = CreateControlButton(UnicodeIcons.MINUS, "Decrease map tile rows (North)", () =>
		{
			if (GameContext.Host?.GroundTerrain == null) return;

			int d = GameContext.Host.GroundTerrain.Depth;
			if (d <= 32) return;

			int targetD = Math.Max(32, (d % 32 == 0 ? d - 32 : (d / 32) * 32));
			GameContext.IEditorAPI.ResizeMap(GameContext.Host.GroundTerrain.Width, targetD);
			UpdateCameraBoundsUI();
		});
		var btnHeightInc = CreateControlButton(UnicodeIcons.PLUS, "Increase map tile rows (South)", () =>
		{
			if (GameContext.Host?.GroundTerrain == null) return;

			int d = GameContext.Host.GroundTerrain.Depth;
			if (d >= 512) return;

			int targetD = Math.Min(512, (d / 32 + 1) * 32);
			GameContext.IEditorAPI.ResizeMap(GameContext.Host.GroundTerrain.Width, targetD);
			UpdateCameraBoundsUI();
		});
		sizeGrid.AddChild(_lblMapHeightVal);
		sizeGrid.AddChild(btnHeightDec);
		sizeGrid.AddChild(btnHeightInc);
	}

	private void BuildScaleMapButton(Control mapSizePanel)
	{
		_btnScaleMap = new Button();
		_btnScaleMap.Name = "BtnScaleMap_Button";
		_btnScaleMap.Set("icon_max_width", 0);
		_btnScaleMap.Text = UnicodeIcons.SCALE + " " + TranslationServer.Translate("SCALE MAP");
		_btnScaleMap.TooltipText = TranslationServer.Translate("Scale the entire map: stretches/shrinks terrain data and repositions all entities proportionally");
		_btnScaleMap.FocusMode = FocusModeEnum.None;
		_btnScaleMap.CustomMinimumSize = new Vector2(0, 26);
		var faFontScale = Hud?.GetFontAwesomeFont();
		if (faFontScale != null)
		{
			_btnScaleMap.AddThemeFontOverride("font", faFontScale);
		}
		_btnScaleMap.Pressed += () =>
		{
			if (GameContext.Host?.GroundTerrain == null || Hud == null) return;

			RequireHud.SetScaleDialogTargets(GameContext.Host.GroundTerrain.Width, GameContext.Host.GroundTerrain.Depth);
			RequireHud.OpenScaleMapDialog();
		};
		mapSizePanel.AddChild(_btnScaleMap);
	}

	private VBoxContainer CreateSectionBox(Control parent, string titleText)
	{
		var panel = new PanelContainer();
		panel.Name = "Panel_PanelContainer";
		panel.AddThemeStyleboxOverride("panel", UIStyle.CreateLightInnerPanel());
		panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		parent.AddChild(panel);

		var vbox = new VBoxContainer();
		vbox.Name = "Vbox_VBoxContainer";
		vbox.AddThemeConstantOverride("separation", 6);
		panel.AddChild(vbox);

		var lbl = new Label();
		lbl.Name = "Lbl_Label";
		lbl.Text = titleText;
		lbl.AddThemeFontSizeOverride("font_size", 12);
		lbl.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		var faFont = Hud?.GetFontAwesomeFont();
		if (faFont != null)
		{
			lbl.AddThemeFontOverride("font", faFont);
		}
		vbox.AddChild(lbl);

		return vbox;
	}

	private Label CreateBadgeLabel()
	{
		var lbl = new Label();
		lbl.Name = "Lbl_Label";
		lbl.AddThemeFontSizeOverride("font_size", 11);
		lbl.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		lbl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		return lbl;
	}

	private Button CreateControlButton(string text, string tooltip, Action onClick)
	{
		var btn = CreateDialogButton();
		btn.Text = text;
		btn.TooltipText = TranslationServer.Translate(tooltip);
		btn.FocusMode = FocusModeEnum.None;
		btn.CustomMinimumSize = new Vector2(32, 24);
		btn.AddThemeFontSizeOverride("font_size", 11);
		var faFont = Hud?.GetFontAwesomeFont();
		if (faFont != null)
		{
			btn.AddThemeFontOverride("font", faFont);
		}
		btn.Pressed += onClick;
		return btn;
	}

	public override void OpenDialog()
	{
		UpdateCameraBoundsUI();
		RefreshSkyboxList();
		LoadMapProperties();
		base.OpenDialog();
	}

	public void LoadMapProperties()
	{
		string wsPath = MapWorkspaceService.GetActiveWorkspacePath();
		var metadata = MapFileService.LoadMetadata(wsPath);
		var manifest = MapFileService.LoadManifest(wsPath);

		UpdateMapNameProperty(metadata, manifest);
		UpdateMapDescriptionProperty(metadata);
		UpdateMapVersionProperty(metadata, manifest);
		UpdateDiscordInviteProperty(metadata);
		LoadTagSelection(metadata);
		UpdateMapTypeProperty(metadata);
	}

	private void UpdateMapTypeProperty(MapMetadata metadata)
	{
		if (_optMapType == null) return;

		bool isAssetPack = MapTagCatalog.IsAssetPackTag(metadata.MapProperties?.MapType);
		_optMapType.Selected = isAssetPack ? 1 : 0;
		RebuildTagsUI();
	}

	private void UpdateMapNameProperty(MapMetadata metadata, MapManifest manifest)
	{
		if (_txtMapName == null) return;

		string? name = !string.IsNullOrEmpty(metadata.MapProperties?.MapName)
			? metadata.MapProperties.MapName
			: manifest.MapName;

		if (string.IsNullOrEmpty(name)) return;

		_txtMapName.Text = MapNameNormalizer.FilterAsciiMapName(name).Trim();
	}

	private void UpdateMapDescriptionProperty(MapMetadata metadata)
	{
		if (_txtMapDescription == null) return;

		_txtMapDescription.Text = metadata.MapProperties?.MapDescription ?? string.Empty;
	}

	private void UpdateDiscordInviteProperty(MapMetadata metadata)
	{
		if (_txtDiscordInvite == null) return;

		_txtDiscordInvite.Text = metadata.MapProperties?.DiscordServerInviteLink ?? string.Empty;
		ShowDiscordInviteStatus(_txtDiscordInvite.Text);
	}

	private void ShowDiscordInviteStatus(string candidate)
	{
		if (_discordInviteStatus == null) return;

		if (string.IsNullOrWhiteSpace(candidate))
		{
			_discordInviteStatus.Visible = false;
			return;
		}

		bool accepted = DiscordInvite.TryNormalize(candidate, out string normalized);
		_discordInviteStatus.Visible = true;
		_discordInviteStatus.Text = accepted
			? string.Format(TranslationServer.Translate("Saved as {0}"), normalized)
			: TranslationServer.Translate("That is not a Discord invite. Paste an https discord.gg, discord.com/invite or discordapp.com/invite link.");
		_discordInviteStatus.AddThemeColorOverride("font_color", accepted ? UIStyle.ColorCyanGlow : new Color(0.9f, 0.45f, 0.4f));
	}

	private void UpdateMapVersionProperty(MapMetadata metadata, MapManifest manifest)
	{
		if (_txtMapVersion == null) return;

		string? ver = !string.IsNullOrEmpty(manifest.Version)
			? manifest.Version
			: metadata.MapProperties?.Version;

		if (!string.IsNullOrEmpty(ver))
		{
			_txtMapVersion.Text = ver;
			return;
		}

		if (string.IsNullOrEmpty(_txtMapVersion.Text))
		{
			_txtMapVersion.Text = "1.0.0";
		}
	}

	public void SaveMapProperties()
	{
		string wsPath = MapWorkspaceService.GetActiveWorkspacePath();
		string cleanMapName = GetCleanMapName();
		string cleanVersion = GetCleanMapVersion();

		SaveManifestProperties(wsPath, cleanMapName, cleanVersion);
		SaveMetadataProperties(wsPath, cleanMapName, cleanVersion);
	}

	private string GetCleanMapName()
	{
		string rawName = _txtMapName?.Text ?? string.Empty;
		return rawName.Trim();
	}

	private string GetCleanMapVersion()
	{
		string rawVersion = (_txtMapVersion?.Text ?? "1.0.0").Trim();
		return string.IsNullOrEmpty(rawVersion) ? "1.0.0" : rawVersion;
	}

	private void SaveManifestProperties(string wsPath, string cleanMapName, string cleanVersion)
	{
		var manifest = MapFileService.LoadManifest(wsPath);
		manifest.Version = cleanVersion;
		if (!string.IsNullOrEmpty(cleanMapName))
		{
			manifest.MapName = cleanMapName;
		}

		MapFileService.SaveManifest(wsPath, manifest);
	}

	private void SaveMetadataProperties(string wsPath, string cleanMapName, string cleanVersion)
	{
		GameContext.MetadataService.UpdateMetadata(wsPath, meta =>
		{
			if (!string.IsNullOrEmpty(cleanMapName))
			{
				meta.MapProperties.MapName = cleanMapName;
			}

			meta.MapProperties.Version = cleanVersion;
			string cleanDescription = (_txtMapDescription?.Text ?? string.Empty).Trim();
			meta.MapProperties.MapDescription = string.IsNullOrEmpty(cleanDescription) ? null : cleanDescription;
			bool assetPackSelected = _optMapType != null && _optMapType.Selected == 1;
			bool wasAssetPack = MapTagCatalog.IsAssetPackTag(meta.MapProperties.MapType);
			if (assetPackSelected) meta.MapProperties.MapType = MapTagCatalog.AssetPackTag;
			else if (wasAssetPack) meta.MapProperties.MapType = null;
			List<string> savedTags = MapTagCatalog.SortTags(_selectedTags);
			meta.MapProperties.Tags = savedTags.Count > 0 ? savedTags : null;

			DiscordInvite.TryNormalize(_txtDiscordInvite?.Text, out string normalizedInvite);
			string? statedInvite = string.IsNullOrWhiteSpace(_txtDiscordInvite?.Text) ? null : normalizedInvite;
			if (statedInvite != null || string.IsNullOrWhiteSpace(_txtDiscordInvite?.Text)) meta.MapProperties.DiscordServerInviteLink = statedInvite;
			ShowDiscordInviteStatus(_txtDiscordInvite?.Text ?? string.Empty);

			UpdateMetadataTerrainProperties(meta);
			UpdateMetadataCameraProperties(meta);
			UpdateMetadataGroundCoverProperties(meta);
			UpdateMetadataSkyboxProperty(meta);
		});
	}

	private void UpdateMetadataTerrainProperties(MapMetadata meta)
	{
		if (GameContext.Host?.GroundTerrain == null) return;

		meta.MapProperties.MapWidth = GameContext.Host.GroundTerrain.Width;
		meta.MapProperties.MapHeight = GameContext.Host.GroundTerrain.Depth;
	}

	private void UpdateMetadataCameraProperties(MapMetadata meta)
	{
		if (GameContext.Host == null) return;

		meta.MapProperties.CameraBoundsLeft = GameContext.Host.EditorCameraBoundsLeft;
		meta.MapProperties.CameraBoundsRight = GameContext.Host.EditorCameraBoundsRight;
		meta.MapProperties.CameraBoundsTop = GameContext.Host.EditorCameraBoundsTop;
		meta.MapProperties.CameraBoundsBottom = GameContext.Host.EditorCameraBoundsBottom;
	}

	private void UpdateMetadataGroundCoverProperties(MapMetadata meta)
	{
		if (_spinGrassRange == null) return;

		meta.MapProperties.GrassVisibilityRange = (float)_spinGrassRange.Value;
	}

	private void UpdateMetadataSkyboxProperty(MapMetadata meta)
	{
		string path = GameContext.Host?.EditorSkyboxPath ?? string.Empty;
		meta.MapProperties.SkyboxPath = string.IsNullOrWhiteSpace(path) ? null : path;
	}

	public void RebuildTagsUI()
	{
		if (_tagMenu == null || _tagChips == null) return;

		string[] tags = _optMapType != null && _optMapType.Selected == 1
			? MapTagCatalog.AssetPackCategories
			: MapTagCatalog.MapFilters;

		_tagMenu.Configure(tags, _selectedTags, OnTagMenuChanged, lobbyStyle: false);
		_tagMenu.AddThemeFontSizeOverride("font_size", 11);
		RebuildTagChips();
	}

	private void OnTagMenuChanged()
	{
		_selectedTags.Clear();
		_selectedTags.AddRange(_tagMenu.SelectedTags);
		RebuildTagChips();
		SaveMapProperties();
	}

	private void RebuildTagChips()
	{
		foreach (Node child in _tagChips.GetChildren())
		{
			_tagChips.RemoveChild(child);
			child.QueueFree();
		}

		foreach (string tag in MapTagCatalog.SortTags(_selectedTags))
		{
			string selectedTag = tag;
			var chip = new Button();
			chip.Name = "TagChip_" + MapTagCatalog.NormalizeTag(tag).Replace(" ", string.Empty);
			chip.Text = MapTagCatalog.GetDisplayName(tag) + "  ✕";
			chip.TooltipText = string.Format(TranslationServer.Translate("Remove tag: {0}"), MapTagCatalog.GetDisplayName(tag));
			chip.FocusMode = FocusModeEnum.None;
			chip.CustomMinimumSize = new Vector2(0, 24);
			chip.AddThemeFontSizeOverride("font_size", 10);
			UIStyle.ApplyDropdownButton(chip);
			chip.Pressed += () =>
			{
				_selectedTags.RemoveAll(existing => MapTagCatalog.TagsEqual(existing, selectedTag));
				_tagMenu.SetSelected(_selectedTags);
				RebuildTagChips();
				SaveMapProperties();
			};
			_tagChips.AddChild(chip);
		}
	}

	private void LoadTagSelection(MapMetadata metadata)
	{
		_selectedTags.Clear();
		if (metadata.MapProperties?.Tags == null) return;

		foreach (string? tag in metadata.MapProperties.Tags)
		{
			AddSelectedTag(tag);
		}
	}

	private bool HasSelectedTag(string tag)
	{
		return MapTagCatalog.ContainsTag(_selectedTags, tag);
	}

	private void AddSelectedTag(string? tag)
	{
		string normalized = MapTagCatalog.NormalizeTag(tag);
		if (normalized.Length == 0) return;
		if (HasSelectedTag(normalized)) return;

		_selectedTags.Add(normalized);
	}

	public void UpdateCameraBoundsUI()
	{
		if (GameContext.Host == null) return;
		if (_lblCamLeftVal != null) _lblCamLeftVal.Text = $"L: {GameContext.Host.EditorCameraBoundsLeft:F0}m";
		if (_lblCamRightVal != null) _lblCamRightVal.Text = $"R: {GameContext.Host.EditorCameraBoundsRight:F0}m";
		if (_lblCamTopVal != null) _lblCamTopVal.Text = $"T: {GameContext.Host.EditorCameraBoundsTop:F0}m";
		if (_lblCamBottomVal != null) _lblCamBottomVal.Text = $"B: {GameContext.Host.EditorCameraBoundsBottom:F0}m";

		if (_spinGrassRange != null) _spinGrassRange.SetValueNoSignal(Mathf.Round(GameContext.Host.EditorGrassVisibilityRange));

		if (GameContext.Host.GroundTerrain != null)
		{
			if (_lblMapWidthVal != null) _lblMapWidthVal.Text = $"W: {GameContext.Host.GroundTerrain.Width}";
			if (_lblMapHeightVal != null) _lblMapHeightVal.Text = $"H: {GameContext.Host.GroundTerrain.Depth}";
		}
	}

	public void RefreshSkyboxList()
	{
		if (_optSkybox == null || _skyboxListRebuilding) return;

		_skyboxListRebuilding = true;
		_suppressSkyboxSelection = true;
		try
		{
			PopulateSkyboxList();

			SelectSkybox(GameContext.Host?.EditorSkyboxPath ?? string.Empty);
		}
		finally
		{
			_suppressSkyboxSelection = false;
			_skyboxListRebuilding = false;
		}
	}

	private void PopulateSkyboxList()
	{
		_skyboxFiles.Clear();
		_optSkybox.Clear();

		_skyboxFiles.Add(string.Empty);
		_optSkybox.AddItem(TranslationServer.Translate("None"));

		string wsPath = GameContext.EditorService._editingDirectory;
		try
		{
			var unionedAssets = MapAssetHelper.LoadAssets(wsPath);
			if (unionedAssets?.Skybox != null)
			{
				foreach (var kvp in unionedAssets.Skybox)
				{
					string filename = kvp.Key;
					if (!_skyboxFiles.Contains(filename))
					{
						_skyboxFiles.Add(filename);
						string cleanName = Path.GetFileNameWithoutExtension(filename).Replace("_", " ");
						cleanName = CultureInfo.CurrentCulture.TextInfo.ToTitleCase(cleanName);
						_optSkybox.AddItem(TranslationServer.Translate(cleanName));
					}
				}
			}
		}
		catch (Exception ex)
		{
			GameLog.LogError($"RefreshSkyboxList error: {ex.Message}");
		}

		if (_skyboxFiles.Count == 0)
		{
			_skyboxFiles.Add("skybox_panoramic.rtex");
			_optSkybox.AddItem(TranslationServer.Translate("Default Panoramic"));
		}
	}

	public void SelectSkybox(string relPath)
	{
		if (_optSkybox == null) return;

		string file = Path.GetFileName(relPath);
		int index = _skyboxFiles.IndexOf(file);
		if (index < 0 && !_skyboxListRebuilding)
		{
			RefreshSkyboxList();
			index = _skyboxFiles.IndexOf(file);
		}

		if (index >= 0)
		{
			_optSkybox.Selected = index;
		}
	}
}