using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Godot;
using Realm.Client.Services;
using Realm.Client.Utils;
using Realm.Shared.Distribution;

namespace Realm.Client.UI.MapEditor;

[GlobalClass]
public partial class NoiseTexturePanel : VBoxContainer
{
	[GeneratedRegex(@"^(.*)_(\d+)$")]
	private static partial Regex TrailingIndexRegex();

	private MapEditorHUD? _hud;
	private Action<string>? _onSavedCallback;
	private bool _built;

	private LineEdit _txtName = null!;
	private OptionButton _optResolution = null!;
	private OptionButton _optNoiseType = null!;
	private LineEdit _txtSeed = null!;
	private Button _btnRandomizeSeed = null!;
	private HSlider _sliderFrequency = null!;
	private Label _lblFrequencyVal = null!;
	private OptionButton _optFractalType = null!;
	private HSlider _sliderOctaves = null!;
	private Label _lblOctavesVal = null!;
	private HSlider _sliderLacunarity = null!;
	private Label _lblLacunarityVal = null!;
	private HSlider _sliderGain = null!;
	private Label _lblGainVal = null!;
	private HSlider _sliderWeightedStrength = null!;
	private Label _lblWeightedStrengthVal = null!;

	private VBoxContainer _cellularGroup = null!;
	private OptionButton _optCellularDistFunc = null!;
	private OptionButton _optCellularReturnType = null!;
	private HSlider _sliderCellularJitter = null!;
	private Label _lblCellularJitterVal = null!;

	private VBoxContainer _domainWarpGroup = null!;
	private CheckBox _chkDomainWarpEnabled = null!;
	private OptionButton _optDomainWarpType = null!;
	private HSlider _sliderDomainWarpAmplitude = null!;
	private Label _lblDomainWarpAmplitudeVal = null!;
	private HSlider _sliderDomainWarpFrequency = null!;
	private Label _lblDomainWarpFrequencyVal = null!;
	private HSlider _sliderDomainWarpOctaves = null!;
	private Label _lblDomainWarpOctavesVal = null!;

	private CheckBox _chkInvert = null!;
	private CheckBox _chkNormalize = null!;
	private CheckBox _chkFlowMap = null!;

	private OptionButton _optColorMode = null!;
	private HBoxContainer _colorRampRow = null!;
	private ColorPickerButton _pickerColorA = null!;
	private ColorPickerButton _pickerColorB = null!;

	private TextureRect _previewTextureRect = null!;
	private Label _lblPreviewInfo = null!;
	private Button _btnSave = null!;

	private bool _isUpdatingPreview;

	public Action? AfterSave { get; set; }

	public NoiseTexturePanel()
	{
		Name = "NoiseTexturePanel";
		SizeFlagsHorizontal = SizeFlags.ExpandFill;
		SizeFlagsVertical = SizeFlags.ExpandFill;
		AddThemeConstantOverride("separation", 8);
	}

	public void Initialize(MapEditorHUD? hud, Action<string>? onSaved = null)
	{
		_hud = hud;
		_onSavedCallback = onSaved;
		if (_built) return;
		_built = true;
		BuildDialogUi();
	}

	public void SetOnSavedCallback(Action<string>? onSaved)
	{
		_onSavedCallback = onSaved;
	}

	public void PrepareForOpen()
	{
		if (_txtName == null) return;
		_txtName.Text = GetUniqueDefaultAssetName("procedural_noise_1");
		SchedulePreviewUpdate();
	}

	private void BuildDialogUi()
	{
		var contentHBox = new HBoxContainer();
		contentHBox.Name = "ContentHBox_HBoxContainer";
		contentHBox.AddThemeConstantOverride("separation", 14);
		contentHBox.SizeFlagsVertical = SizeFlags.ExpandFill;
		AddChild(contentHBox);

		var scrollLeft = new ScrollContainer();
		scrollLeft.Name = "ScrollLeft_ScrollContainer";
		scrollLeft.CustomMinimumSize = new Vector2(400, 0);
		scrollLeft.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		scrollLeft.SizeFlagsVertical = SizeFlags.ExpandFill;
		contentHBox.AddChild(scrollLeft);

		var leftVBox = new VBoxContainer();
		leftVBox.Name = "LeftVBox_VBoxContainer";
		leftVBox.AddThemeConstantOverride("separation", 8);
		leftVBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		scrollLeft.AddChild(leftVBox);

		AddSectionHeader(leftVBox, TranslationServer.Translate("TEXTURE ASSET DETAILS"));

		_txtName = AddTextInput(leftVBox, TranslationServer.Translate("Asset Name:"), "procedural_noise_1", (_) => SchedulePreviewUpdate(), TranslationServer.Translate("e.g. magic_swirl_noise"), 120f);

		_optResolution = AddOptionDropdown(leftVBox, TranslationServer.Translate("Resolution:"), new[] { "128x128", "256x256", "512x512", "1024x1024" }, 2, (_) => SchedulePreviewUpdate(), 120f);

		string[] colorModes = new[] { "Grayscale", "ColorRamp" };
		_optColorMode = AddOptionDropdown(leftVBox, TranslationServer.Translate("Color Mode:"), colorModes, 0, (idx) =>
		{
			UpdateVisibility();
			SchedulePreviewUpdate();
		}, 120f);

		_colorRampRow = new HBoxContainer();
		_colorRampRow.Name = "ColorRampRow_HBoxContainer";
		_colorRampRow.AddThemeConstantOverride("separation", 8);
		_colorRampRow.Visible = false;

		var lblColorRamp = new Label();
		lblColorRamp.Name = "LblColorRamp_Label";
		lblColorRamp.Text = TranslationServer.Translate("Ramp Colors:");
		lblColorRamp.CustomMinimumSize = new Vector2(120f, 0);
		lblColorRamp.AddThemeFontSizeOverride("font_size", 11);
		_colorRampRow.AddChild(lblColorRamp);

		var lblA = new Label { Text = "A:" };
		lblA.AddThemeFontSizeOverride("font_size", 10);
		_colorRampRow.AddChild(lblA);
		_pickerColorA = new ColorPickerButton { CustomMinimumSize = new Vector2(40, 24), Color = Colors.Black, EditAlpha = false };
		_pickerColorA.ColorChanged += (_) => SchedulePreviewUpdate();
		_colorRampRow.AddChild(_pickerColorA);

		var lblB = new Label { Text = "B:" };
		lblB.AddThemeFontSizeOverride("font_size", 10);
		_colorRampRow.AddChild(lblB);
		_pickerColorB = new ColorPickerButton { CustomMinimumSize = new Vector2(40, 24), Color = Colors.White, EditAlpha = false };
		_pickerColorB.ColorChanged += (_) => SchedulePreviewUpdate();
		_colorRampRow.AddChild(_pickerColorB);

		leftVBox.AddChild(_colorRampRow);

		_chkInvert = AddCheckBox(leftVBox, TranslationServer.Translate("Invert Colors"), false, (_) => SchedulePreviewUpdate());
		_chkNormalize = AddCheckBox(leftVBox, TranslationServer.Translate("Normalize (Full Contrast)"), true, (_) => SchedulePreviewUpdate());
		_chkFlowMap = AddCheckBox(leftVBox, TranslationServer.Translate("Flow Map"), false, (_) => SchedulePreviewUpdate());

		var btnRandomizeAll = new Button();
		btnRandomizeAll.Name = "BtnRandomizeAll_Button";
		btnRandomizeAll.Set("icon_max_width", 0);
		btnRandomizeAll.Text = "🎲 " + TranslationServer.Translate("Randomize All");
		btnRandomizeAll.CustomMinimumSize = new Vector2(0, 28);
		btnRandomizeAll.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
		btnRandomizeAll.AddThemeFontSizeOverride("font_size", 11);
		UIStyle.ApplyMapEditorRandomizeButtonStyle(btnRandomizeAll);
		btnRandomizeAll.Pressed += () => RandomizeAllNoiseParameters();
		leftVBox.AddChild(btnRandomizeAll);

		AddSectionHeader(leftVBox, TranslationServer.Translate("NOISE PARAMETERS"));

		string[] noiseTypes = new[] { "Perlin", "Simplex", "SimplexSmooth", "Cellular", "ValueCubic", "Value" };
		_optNoiseType = AddOptionDropdown(leftVBox, TranslationServer.Translate("Noise Type:"), noiseTypes, 0, (idx) =>
		{
			UpdateVisibility();
			SchedulePreviewUpdate();
		}, 120f);

		var seedRow = new HBoxContainer();
		seedRow.Name = "SeedRow_HBoxContainer";
		seedRow.AddThemeConstantOverride("separation", 6);
		var lblSeed = new Label();
		lblSeed.Name = "LblSeed_Label";
		lblSeed.Text = TranslationServer.Translate("Seed:");
		lblSeed.CustomMinimumSize = new Vector2(120f, 0);
		lblSeed.AddThemeFontSizeOverride("font_size", 11);
		seedRow.AddChild(lblSeed);

		_txtSeed = new LineEdit();
		_txtSeed.Name = "TxtSeed_LineEdit";
		_txtSeed.Text = "1337";
		_txtSeed.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_txtSeed.AddThemeFontSizeOverride("font_size", 11);
		_txtSeed.TextChanged += (_) => SchedulePreviewUpdate();
		seedRow.AddChild(_txtSeed);

		_btnRandomizeSeed = new Button();
		_btnRandomizeSeed.Name = "BtnRandomizeSeed_Button";
		_btnRandomizeSeed.Set("icon_max_width", 0);
		_btnRandomizeSeed.Text = "🎲 " + TranslationServer.Translate("Random");
		_btnRandomizeSeed.CustomMinimumSize = new Vector2(70, 22);
		_btnRandomizeSeed.AddThemeFontSizeOverride("font_size", 10);
		_btnRandomizeSeed.Pressed += () =>
		{
			_txtSeed.Text = Random.Shared.Next(1, 999999).ToString();
			SchedulePreviewUpdate();
		};
		seedRow.AddChild(_btnRandomizeSeed);
		leftVBox.AddChild(seedRow);

		(_sliderFrequency, _lblFrequencyVal) = AddSlider(leftVBox, TranslationServer.Translate("Frequency:"), 0.001f, 0.1f, 0.001f, 0.015f, (_) => SchedulePreviewUpdate(), "0.000", 120f);

		string[] fractalTypes = new[] { "Fbm", "Ridged", "PingPong", "None" };
		_optFractalType = AddOptionDropdown(leftVBox, TranslationServer.Translate("Fractal Type:"), fractalTypes, 0, (_) => SchedulePreviewUpdate(), 120f);

		(_sliderOctaves, _lblOctavesVal) = AddSlider(leftVBox, TranslationServer.Translate("Octaves:"), 1f, 10f, 1f, 5f, (_) => SchedulePreviewUpdate(), "0", 120f);
		(_sliderLacunarity, _lblLacunarityVal) = AddSlider(leftVBox, TranslationServer.Translate("Lacunarity:"), 1.0f, 4.0f, 0.1f, 2.0f, (_) => SchedulePreviewUpdate(), "0.0", 120f);
		(_sliderGain, _lblGainVal) = AddSlider(leftVBox, TranslationServer.Translate("Gain:"), 0.05f, 1.0f, 0.05f, 0.5f, (_) => SchedulePreviewUpdate(), "0.00", 120f);
		(_sliderWeightedStrength, _lblWeightedStrengthVal) = AddSlider(leftVBox, TranslationServer.Translate("Weighted Strength:"), 0.0f, 1.0f, 0.05f, 0.0f, (_) => SchedulePreviewUpdate(), "0.00", 120f);

		_cellularGroup = new VBoxContainer();
		_cellularGroup.Name = "CellularGroup_VBoxContainer";
		_cellularGroup.AddThemeConstantOverride("separation", 6);
		_cellularGroup.Visible = false;
		AddSectionHeader(_cellularGroup, TranslationServer.Translate("CELLULAR SETTINGS"));

		string[] distFuncs = new[] { "Euclidean", "EuclideanSquared", "Manhattan", "Hybrid" };
		_optCellularDistFunc = AddOptionDropdown(_cellularGroup, TranslationServer.Translate("Dist Function:"), distFuncs, 0, (_) => SchedulePreviewUpdate(), 120f);

		string[] retTypes = new[] { "CellValue", "Distance", "Distance2", "Distance2Add", "Distance2Sub", "Distance2Mul", "Distance2Div" };
		_optCellularReturnType = AddOptionDropdown(_cellularGroup, TranslationServer.Translate("Return Type:"), retTypes, 1, (_) => SchedulePreviewUpdate(), 120f);

		(_sliderCellularJitter, _lblCellularJitterVal) = AddSlider(_cellularGroup, TranslationServer.Translate("Jitter:"), 0.0f, 2.0f, 0.05f, 1.0f, (_) => SchedulePreviewUpdate(), "0.00", 120f);
		leftVBox.AddChild(_cellularGroup);

		_domainWarpGroup = new VBoxContainer();
		_domainWarpGroup.Name = "DomainWarpGroup_VBoxContainer";
		_domainWarpGroup.AddThemeConstantOverride("separation", 6);
		AddSectionHeader(_domainWarpGroup, TranslationServer.Translate("DOMAIN WARP"));

		_chkDomainWarpEnabled = AddCheckBox(_domainWarpGroup, TranslationServer.Translate("Enable Domain Warp"), false, (_) =>
		{
			UpdateVisibility();
			SchedulePreviewUpdate();
		});

		string[] warpTypes = new[] { "Simplex", "SimplexReduced", "BasicGrid" };
		_optDomainWarpType = AddOptionDropdown(_domainWarpGroup, TranslationServer.Translate("Warp Type:"), warpTypes, 0, (_) => SchedulePreviewUpdate(), 120f);

		(_sliderDomainWarpAmplitude, _lblDomainWarpAmplitudeVal) = AddSlider(_domainWarpGroup, TranslationServer.Translate("Amplitude:"), 1f, 100f, 1f, 30f, (_) => SchedulePreviewUpdate(), "0", 120f);
		(_sliderDomainWarpFrequency, _lblDomainWarpFrequencyVal) = AddSlider(_domainWarpGroup, TranslationServer.Translate("Warp Frequency:"), 0.001f, 0.2f, 0.005f, 0.05f, (_) => SchedulePreviewUpdate(), "0.000", 120f);
		(_sliderDomainWarpOctaves, _lblDomainWarpOctavesVal) = AddSlider(_domainWarpGroup, TranslationServer.Translate("Warp Octaves:"), 1f, 10f, 1f, 5f, (_) => SchedulePreviewUpdate(), "0", 120f);
		leftVBox.AddChild(_domainWarpGroup);

		var rightVBox = new VBoxContainer();
		rightVBox.Name = "RightVBox_VBoxContainer";
		rightVBox.CustomMinimumSize = new Vector2(280, 0);
		rightVBox.AddThemeConstantOverride("separation", 10);
		rightVBox.Alignment = BoxContainer.AlignmentMode.Center;
		contentHBox.AddChild(rightVBox);

		AddSectionHeader(rightVBox, TranslationServer.Translate("LIVE PREVIEW"));

		var previewPanel = new PanelContainer();
		previewPanel.Name = "PreviewPanel_PanelContainer";
		previewPanel.CustomMinimumSize = new Vector2(256, 256);
		previewPanel.AddThemeStyleboxOverride("panel", UIStyle.CreateStonePanel(false));
		previewPanel.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;

		_previewTextureRect = new TextureRect();
		_previewTextureRect.Name = "PreviewTextureRect_TextureRect";
		_previewTextureRect.CustomMinimumSize = new Vector2(256, 256);
		_previewTextureRect.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
		_previewTextureRect.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
		_previewTextureRect.TextureFilter = TextureFilterEnum.Linear;
		previewPanel.AddChild(_previewTextureRect);
		rightVBox.AddChild(previewPanel);

		_lblPreviewInfo = new Label();
		_lblPreviewInfo.Name = "LblPreviewInfo_Label";
		_lblPreviewInfo.Text = "512 x 512 | FastNoiseLite";
		_lblPreviewInfo.HorizontalAlignment = HorizontalAlignment.Center;
		_lblPreviewInfo.AddThemeFontSizeOverride("font_size", 11);
		_lblPreviewInfo.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		rightVBox.AddChild(_lblPreviewInfo);

		var saveRow = new HBoxContainer();
		saveRow.Name = "SaveRow_HBoxContainer";
		saveRow.Alignment = BoxContainer.AlignmentMode.End;
		AddChild(saveRow);

		_btnSave = new Button();
		_btnSave.Name = "BtnGenerateNoise_Button";
		_btnSave.Set("icon_max_width", 0);
		_btnSave.Text = "💾 " + TranslationServer.Translate("Generate & Save (.rtex)");
		_btnSave.CustomMinimumSize = new Vector2(180, 30);
		_btnSave.FocusMode = FocusModeEnum.None;
		_btnSave.Pressed += () => Save();
		saveRow.AddChild(_btnSave);

		UpdateVisibility();
		SchedulePreviewUpdate();
	}

	private static Label AddSectionHeader(Control parent, string titleText, Color? color = null)
	{
		var header = new Label();
		header.Name = "Header_Label";
		header.Text = titleText;
		header.AddThemeColorOverride("font_color", color ?? UIStyle.ColorGold);
		header.AddThemeFontSizeOverride("font_size", 12);
		parent.AddChild(header);
		return header;
	}

	private static LineEdit AddTextInput(VBoxContainer parent, string labelText, string initialText, Action<string> onChanged, string placeholder, float labelWidth)
	{
		HBoxContainer row = FloatingDialogBase.BuildNameRow(labelText, initialText, onChanged, placeholder, labelWidth);
		parent.AddChild(row);
		return (LineEdit)row.GetChild(1);
	}

	private static OptionButton AddOptionDropdown(VBoxContainer parent, string labelText, string[] options, int initialIndex, Action<int> onChanged, float labelWidth)
	{
		var row = UIStyle.CreateRowContainer();
		var lbl = new Label();
		lbl.Name = "Lbl_Label";
		lbl.Text = labelText;
		lbl.CustomMinimumSize = new Vector2(labelWidth, 0);
		lbl.AddThemeFontSizeOverride("font_size", 11);
		row.AddChild(lbl);

		var opt = new OptionButton();
		opt.Name = "Opt_OptionButton";
		opt.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		opt.AddThemeFontSizeOverride("font_size", 11);
		for (int i = 0; i < options.Length; i++)
		{
			opt.AddItem(options[i], i);
		}
		if (initialIndex >= 0 && initialIndex < options.Length)
		{
			opt.Selected = initialIndex;
		}
		opt.ItemSelected += (long idx) => onChanged((int)idx);
		row.AddChild(opt);
		parent.AddChild(row);
		return opt;
	}

	private static (HSlider Slider, Label ValueLabel) AddSlider(VBoxContainer parent, string labelText, float min, float max, float step, float initialValue, Action<float> onChanged, string format, float labelWidth)
	{
		var row = UIStyle.CreateRowContainer();
		var lbl = new Label();
		lbl.Name = "Lbl_Label";
		lbl.Text = labelText;
		lbl.CustomMinimumSize = new Vector2(labelWidth, 0);
		lbl.AddThemeFontSizeOverride("font_size", 11);
		row.AddChild(lbl);

		var slider = new HSlider();
		slider.Name = "Slider_HSlider";
		slider.MinValue = min;
		slider.MaxValue = max;
		slider.Step = step;
		slider.Value = initialValue;
		slider.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		row.AddChild(slider);

		var valLbl = new Label();
		valLbl.Name = "ValLbl_Label";
		valLbl.Text = initialValue.ToString(format);
		valLbl.CustomMinimumSize = new Vector2(45, 0);
		valLbl.AddThemeFontSizeOverride("font_size", 11);
		row.AddChild(valLbl);

		slider.ValueChanged += (double val) =>
		{
			valLbl.Text = ((float)val).ToString(format);
			onChanged((float)val);
		};
		parent.AddChild(row);
		return (slider, valLbl);
	}

	private static CheckBox AddCheckBox(VBoxContainer parent, string labelText, bool initialValue, Action<bool>? onChanged)
	{
		var chk = new CheckBox();
		chk.Name = "Chk_CheckBox";
		chk.Text = labelText;
		chk.ButtonPressed = initialValue;
		chk.AddThemeFontSizeOverride("font_size", 11);
		chk.Toggled += (pressed) => onChanged?.Invoke(pressed);
		parent.AddChild(chk);
		return chk;
	}

	private void UpdateVisibility()
	{
		bool isCellular = _optNoiseType.GetItemText(_optNoiseType.Selected) == "Cellular";
		_cellularGroup.Visible = isCellular;

		bool warpEnabled = _chkDomainWarpEnabled.ButtonPressed;
		_optDomainWarpType.GetParent<Control>().Visible = warpEnabled;
		_sliderDomainWarpAmplitude.GetParent<Control>().Visible = warpEnabled;
		_sliderDomainWarpFrequency.GetParent<Control>().Visible = warpEnabled;
		_sliderDomainWarpOctaves.GetParent<Control>().Visible = warpEnabled;

		bool isColorRamp = _optColorMode.GetItemText(_optColorMode.Selected) == "ColorRamp";
		_colorRampRow.Visible = isColorRamp;
	}

	private void RandomizeAllNoiseParameters()
	{
		_optNoiseType.Selected = Random.Shared.Next(0, _optNoiseType.ItemCount);
		_txtSeed.Text = Random.Shared.Next(1, 999999).ToString();
		_sliderFrequency.Value = Math.Round(Random.Shared.NextDouble() * (0.05 - 0.003) + 0.003, 3);
		_optFractalType.Selected = Random.Shared.Next(0, _optFractalType.ItemCount);
		_sliderOctaves.Value = Random.Shared.Next(1, 9);
		_sliderLacunarity.Value = Math.Round(Random.Shared.NextDouble() * (3.5 - 1.2) + 1.2, 1);
		_sliderGain.Value = Math.Round(Random.Shared.NextDouble() * (0.9 - 0.1) + 0.1, 2);
		_sliderWeightedStrength.Value = Math.Round(Random.Shared.NextDouble() * 0.8, 2);

		_optCellularDistFunc.Selected = Random.Shared.Next(0, _optCellularDistFunc.ItemCount);
		_optCellularReturnType.Selected = Random.Shared.Next(0, _optCellularReturnType.ItemCount);
		_sliderCellularJitter.Value = Math.Round(Random.Shared.NextDouble() * 1.5, 2);

		_chkDomainWarpEnabled.ButtonPressed = Random.Shared.NextDouble() > 0.6;
		_optDomainWarpType.Selected = Random.Shared.Next(0, _optDomainWarpType.ItemCount);
		_sliderDomainWarpAmplitude.Value = Random.Shared.Next(5, 75);
		_sliderDomainWarpFrequency.Value = Math.Round(Random.Shared.NextDouble() * (0.15 - 0.005) + 0.005, 3);
		_sliderDomainWarpOctaves.Value = Random.Shared.Next(1, 8);

		UpdateVisibility();
		SchedulePreviewUpdate();
	}

	private int GetSelectedResolution()
	{
		return _optResolution.Selected switch
		{
			0 => 128,
			1 => 256,
			2 => 512,
			3 => 1024,
			_ => 512
		};
	}

	private JsonObject BuildConfigObject()
	{
		int res = GetSelectedResolution();
		int.TryParse(_txtSeed.Text, out int seed);

		var config = new JsonObject
		{
			["asset_type"] = "Noise",
			["generator"] = "FastNoiseLite",
			["noise_type"] = _optNoiseType.GetItemText(_optNoiseType.Selected),
			["seed"] = seed,
			["frequency"] = (float)_sliderFrequency.Value,
			["fractal_type"] = _optFractalType.GetItemText(_optFractalType.Selected),
			["fractal_octaves"] = (int)_sliderOctaves.Value,
			["fractal_lacunarity"] = (float)_sliderLacunarity.Value,
			["fractal_gain"] = (float)_sliderGain.Value,
			["fractal_weighted_strength"] = (float)_sliderWeightedStrength.Value,
			["invert"] = _chkInvert.ButtonPressed,
			["normalize"] = _chkNormalize.ButtonPressed,
			["flow_map"] = _chkFlowMap.ButtonPressed,
			["is_flow_map"] = _chkFlowMap.ButtonPressed,
			["width"] = res,
			["height"] = res
		};

		if (_optNoiseType.GetItemText(_optNoiseType.Selected) == "Cellular")
		{
			config["cellular_distance_function"] = _optCellularDistFunc.GetItemText(_optCellularDistFunc.Selected);
			config["cellular_return_type"] = _optCellularReturnType.GetItemText(_optCellularReturnType.Selected);
			config["cellular_jitter"] = (float)_sliderCellularJitter.Value;
		}

		if (_chkDomainWarpEnabled.ButtonPressed)
		{
			config["domain_warp_enabled"] = true;
			config["domain_warp_type"] = _optDomainWarpType.GetItemText(_optDomainWarpType.Selected);
			config["domain_warp_amplitude"] = (float)_sliderDomainWarpAmplitude.Value;
			config["domain_warp_frequency"] = (float)_sliderDomainWarpFrequency.Value;
			config["domain_warp_fractal_octaves"] = (int)_sliderDomainWarpOctaves.Value;
		}

		if (_optColorMode.GetItemText(_optColorMode.Selected) == "ColorRamp")
		{
			config["color_mode"] = "ColorRamp";
			config["color_a"] = $"#{_pickerColorA.Color.ToHtml(false)}";
			config["color_b"] = $"#{_pickerColorB.Color.ToHtml(false)}";
		}
		else
		{
			config["color_mode"] = "Grayscale";
		}

		return config;
	}

	private void SchedulePreviewUpdate()
	{
		if (_isUpdatingPreview) return;
		_isUpdatingPreview = true;

		Callable.From(() =>
		{
			_isUpdatingPreview = false;
			UpdatePreview();
		}).CallDeferred();
	}

	private void UpdatePreview()
	{
		try
		{
			JsonObject config = BuildConfigObject();
			Image? img = NoiseTextureGenerator.GenerateNoiseImage(config, 256, 256);
			if (img != null)
			{
				ImageTexture tex = ImageTexture.CreateFromImage(img);
				_previewTextureRect.Texture = tex;
				int res = GetSelectedResolution();
				_lblPreviewInfo.Text = $"{res} x {res} | {config["noise_type"]} ({config["fractal_type"]})";
			}
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[NoiseTexturePanel] Preview error: {ex.Message}");
		}
	}

	private string GetUniqueDefaultAssetName(string baseName = "procedural_noise_1")
	{
		string wsPath = GameContext.EditorService._editingDirectory;
		MapManifestAssets assetsObj = MapAssetHelper.LoadAssets(wsPath);
		Dictionary<string, string>? noiseObj = assetsObj.GetCategory("Noise");

		string cleanBase = baseName.ToLowerInvariant().Replace(" ", "_").Replace(".rtex", "");
		Match match = TrailingIndexRegex().Match(cleanBase);
		string prefix = match.Success ? match.Groups[1].Value : cleanBase;
		int counter = match.Success && int.TryParse(match.Groups[2].Value, out int idx) ? idx : 1;

		string candidate = $"{prefix}_{counter}";
		string candidateFileName = $"{candidate}.rtex";
		string candidatePath = Path.Combine(wsPath, "Assets", "noise", candidateFileName);

		while (File.Exists(candidatePath) || (noiseObj != null && noiseObj.ContainsKey(candidateFileName)))
		{
			counter++;
			candidate = $"{prefix}_{counter}";
			candidateFileName = $"{candidate}.rtex";
			candidatePath = Path.Combine(wsPath, "Assets", "noise", candidateFileName);
		}

		return candidate;
	}

	public void Save()
	{
		CommitPendingInputFocus();
		string? rawName = _txtName.Text?.Trim();
		if (string.IsNullOrEmpty(rawName))
		{
			rawName = GetUniqueDefaultAssetName("procedural_noise_1");
		}

		string cleanBase = rawName.ToLowerInvariant().Replace(" ", "_").Replace(".rtex", "");
		string wsPath = GameContext.EditorService._editingDirectory;

		MapManifestAssets assetsObj = MapAssetHelper.LoadAssets(wsPath);
		Dictionary<string, string>? noiseObj = assetsObj.GetCategory("Noise");

		string fileName = $"{cleanBase}.rtex";
		string outputRtex = Path.Combine(wsPath, "Assets", "noise", fileName);

		if (File.Exists(outputRtex) || (noiseObj != null && noiseObj.ContainsKey(fileName)))
		{
			string msg = string.Format(TranslationServer.Translate("An asset named '{0}' already exists.\nOverwriting will replace the existing file. Do you want to continue?"), fileName);
			_hud?.ShowConfirmationDialog(
				msg,
				() => { ExecuteSave(fileName, outputRtex, wsPath, assetsObj); },
				confirmText: TranslationServer.Translate("SAVE"),
				cancelText: TranslationServer.Translate("CANCEL")
			);
			return;
		}

		ExecuteSave(fileName, outputRtex, wsPath, assetsObj);
	}

	private void ExecuteSave(string fileName, string outputRtex, string wsPath, MapManifestAssets assetsObj)
	{
		try
		{
			JsonObject config = BuildConfigObject();
			string blake3Hash = NoiseTextureGenerator.GenerateAndSaveRtex(config, outputRtex);

			MapAssetHelper.UpdateManifestAsset(wsPath, "Noise", fileName, blake3Hash);

			GameContext.MetadataService.UpdateMetadata(wsPath, m =>
			{
				m.NoiseTextures ??= new(StringComparer.OrdinalIgnoreCase);
				m.NoiseTextures[fileName] = new TextureMetadata
				{
					NoiseConfig = config.ToJsonString()
				};
			});

			int width = config.TryGetPropertyValue("width", out var wNode) && int.TryParse(wNode?.ToString(), out int w) ? w : 512;
			_hud?.ShowFeedback(string.Format(TranslationServer.Translate("Generated noise texture '{0}' ({1}x{1})!"), fileName, width));

			_hud?.ReadMetadataAndRefreshTextures();
			_onSavedCallback?.Invoke(fileName);
			AfterSave?.Invoke();
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[NoiseTexturePanel] Failed to save noise texture: {ex.Message}");
			_hud?.ShowFeedback(string.Format(TranslationServer.Translate("Failed to save noise texture: {0}"), ex.Message));
		}
	}

	private void CommitPendingInputFocus()
	{
		try
		{
			Control? focusOwner = GetViewport()?.GuiGetFocusOwner();
			if (focusOwner != null && (IsAncestorOf(focusOwner) || focusOwner == this))
			{
				focusOwner.ReleaseFocus();
			}
		}
		catch
		{
		}
	}
}
