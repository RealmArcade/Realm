using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;

namespace Realm.Client.UI.MapEditor;

[GlobalClass]
public partial class EnvironmentConfigDialog : FloatingDialogBase
{
	public EnvironmentConfigDialog() { }

	private List<EnvironmentPresetConfig> _presets = new();
	private int _selectedPresetIdx = 0;
	private EnvironmentPresetConfig _activePreset = null!;
	private List<EnvironmentPresetConfig> _initialSnapshots = new();
	private string _defaultPresetId = "day";

	private OptionButton _optPresetSelect = null!;
	private Button _btnAddPreset = null!;
	private Button _btnDuplicatePreset = null!;
	private Button _btnDeletePreset = null!;
	private Button _btnSetDefault = null!;
	private Button _btnResetDefaults = null!;
	private CheckBox _chkLivePreview = null!;

	private LineEdit _txtName = null!;
	private LineEdit _txtId = null!;
	private Label _lblDefaultBadge = null!;

	private HSlider _sldSunPitch = null!;
	private HSlider _sldSunYaw = null!;
	private HSlider _sldSunEnergy = null!;
	private ColorPickerButton _cpSunColor = null!;
	private HSlider _sldShadowBias = null!;
	private HSlider _sldShadowNormalBias = null!;

	private HSlider _sldAmbientEnergy = null!;
	private ColorPickerButton _cpAmbientColor = null!;
	private HSlider _sldCharacterFill = null!;

	private CheckBox _chkFogEnabled = null!;
	private HSlider _sldFogDensity = null!;
	private ColorPickerButton _cpFogColor = null!;
	private ColorPickerButton _cpSkyHorizon = null!;
	private ColorPickerButton _cpSkyZenith = null!;
	private HSlider _sldSkyGradientHeight = null!;
	private HSlider _sldSkyCloudCoverage = null!;
	private HSlider _sldSkyCloudSoftness = null!;
	private HSlider _sldSkyCloudOpacity = null!;
	private HSlider _sldSkyCloudScale = null!;
	private HSlider _sldSkyCloudSpeed = null!;
	private ColorPickerButton _cpSkyCloudShade = null!;
	private ColorPickerButton _cpSkyCloudColor = null!;
	private HSlider _sldSkyCloudSunTint = null!;
	private HSlider _sldSkySunGlow = null!;
	private HSlider _sldSkySunHalo = null!;
	private ColorPickerButton _cpSkyHazeColor = null!;
	private HSlider _sldSkyHazeStrength = null!;
	private HSlider _sldBaseFogDensity = null!;

	private CheckBox _chkSsaoEnabled = null!;
	private HSlider _sldSsaoRadius = null!;
	private HSlider _sldSsaoIntensity = null!;
	private HSlider _sldSsaoDetail = null!;

	private HSlider _sldExposure = null!;
	private HSlider _sldContrast = null!;
	private HSlider _sldSaturation = null!;
	private HSlider _sldGlowIntensity = null!;
	private HSlider _sldGlowBloom = null!;
	private HSlider _sldGlowStrength = null!;

	private OptionButton _optWeatherType = null!;
	private HSlider _sldRainDensity = null!;
	private LineEdit _txtAnnouncement = null!;

	public EnvironmentConfigDialog(MapEditorHUD hud) : base(hud, TranslationServer.Translate("WEATHER & LIGHTING ENVIRONMENT PRESETS"), new Vector2(640, 700))
	{
		BuildUI();
	}

	private void BuildUI()
	{
		var topRow = new HBoxContainer();
		topRow.Name = "TopRow_HBoxContainer";
		topRow.AddThemeConstantOverride("separation", 6);

		var lblPreset = new Label();
		lblPreset.Name = "LblPreset_Label";
		lblPreset.Text = TranslationServer.Translate("Preset:");
		lblPreset.AddThemeFontSizeOverride("font_size", 12);
		topRow.AddChild(lblPreset);

		_optPresetSelect = new OptionButton();
		_optPresetSelect.Name = "OptPresetSelect_OptionButton";
		_optPresetSelect.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_optPresetSelect.ItemSelected += (idx) => SelectPreset((int)idx);
		topRow.AddChild(_optPresetSelect);

		_btnAddPreset = new Button();
		_btnAddPreset.Name = "BtnAddPreset_Button";
		_btnAddPreset.Set("icon_max_width", 0);
		_btnAddPreset.Text = "+ " + TranslationServer.Translate("NEW");
		_btnAddPreset.Pressed += OnAddPresetClicked;
		topRow.AddChild(_btnAddPreset);

		_btnDuplicatePreset = new Button();
		_btnDuplicatePreset.Name = "BtnDuplicatePreset_Button";
		_btnDuplicatePreset.Set("icon_max_width", 0);
		_btnDuplicatePreset.Text = TranslationServer.Translate("DUPLICATE");
		_btnDuplicatePreset.Pressed += OnDuplicatePresetClicked;
		topRow.AddChild(_btnDuplicatePreset);

		_btnDeletePreset = new Button();
		_btnDeletePreset.Name = "BtnDeletePreset_Button";
		_btnDeletePreset.Set("icon_max_width", 0);
		_btnDeletePreset.Text = TranslationServer.Translate("DELETE");
		_btnDeletePreset.Pressed += OnDeletePresetClicked;
		topRow.AddChild(_btnDeletePreset);

		_btnSetDefault = new Button();
		_btnSetDefault.Name = "BtnSetDefault_Button";
		_btnSetDefault.Set("icon_max_width", 0);
		_btnSetDefault.Text = "★ " + TranslationServer.Translate("SET DEFAULT");
		_btnSetDefault.Pressed += OnSetDefaultClicked;
		topRow.AddChild(_btnSetDefault);

		_btnResetDefaults = new Button();
		_btnResetDefaults.Name = "BtnResetDefaults_Button";
		_btnResetDefaults.Set("icon_max_width", 0);
		_btnResetDefaults.Text = "↺ " + TranslationServer.Translate("RESET DEFAULTS");
		_btnResetDefaults.Pressed += OnResetDefaultsClicked;
		topRow.AddChild(_btnResetDefaults);

		BodyContainer.AddChild(topRow);

		var previewRow = new HBoxContainer();
		previewRow.Name = "PreviewRow_HBoxContainer";
		previewRow.AddThemeConstantOverride("separation", 8);
		_chkLivePreview = new CheckBox();
		_chkLivePreview.Name = "ChkLivePreview_CheckBox";
		_chkLivePreview.Text = TranslationServer.Translate("Live Viewport Preview");
		_chkLivePreview.ButtonPressed = true;
		_chkLivePreview.Toggled += (val) =>
		{
			if (val) ApplyLivePreview();
		};
		previewRow.AddChild(_chkLivePreview);

		_lblDefaultBadge = new Label();
		_lblDefaultBadge.Name = "LblDefaultBadge_Label";
		_lblDefaultBadge.Text = "";
		_lblDefaultBadge.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		_lblDefaultBadge.AddThemeFontSizeOverride("font_size", 11);
		previewRow.AddChild(_lblDefaultBadge);

		BodyContainer.AddChild(previewRow);

		var tabContainer = new TabContainer();
		tabContainer.Name = "TabContainer_TabContainer";
		tabContainer.SizeFlagsVertical = SizeFlags.ExpandFill;
		tabContainer.CustomMinimumSize = new Vector2(600, 520);
		BodyContainer.AddChild(tabContainer);

		BuildSunTab(tabContainer);
		BuildAmbientTab(tabContainer);
		BuildFogTab(tabContainer);
		BuildSkyTab(tabContainer);
		BuildPostProcessingTab(tabContainer);
		BuildWeatherTab(tabContainer);
	}

	private void BuildSunTab(TabContainer tabContainer)
	{
		var tabSun = new ScrollContainer();
		tabSun.Name = TranslationServer.Translate("Sun & Directional Light");
		var vSun = new VBoxContainer();
		vSun.Name = "VSun_VBoxContainer";
		vSun.AddThemeConstantOverride("separation", 6);
		vSun.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		tabSun.AddChild(vSun);
		tabContainer.AddChild(tabSun);

		AddSectionHeader(vSun, TranslationServer.Translate("Preset Identity"));
		var nameRow = new HBoxContainer();
		nameRow.Name = "NameRow_HBoxContainer";
		nameRow.AddChild(new Label { Text = TranslationServer.Translate("Display Name:"), CustomMinimumSize = new Vector2(130, 0) });
		_txtName = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_txtName.TextChanged += (text) =>
		{
			if (_activePreset != null)
			{
				_activePreset.Name = text;
				UpdatePresetListUI();
			}
		};
		nameRow.AddChild(_txtName);
		vSun.AddChild(nameRow);

		var idRow = new HBoxContainer();
		idRow.Name = "IdRow_HBoxContainer";
		idRow.AddChild(new Label { Text = TranslationServer.Translate("Preset ID:"), CustomMinimumSize = new Vector2(130, 0) });
		_txtId = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_txtId.TextChanged += (text) =>
		{
			if (_activePreset != null)
			{
				_activePreset.Id = text.Trim();
				UpdatePresetListUI();
			}
		};
		idRow.AddChild(_txtId);
		vSun.AddChild(idRow);

		AddSectionHeader(vSun, TranslationServer.Translate("Directional Light (Sun / Moon)"));
		var sldPitchRes = AddSlider(vSun, TranslationServer.Translate("Sun Pitch (Deg):"), -90.0f, 90.0f, 1.0f, -58.0f, (v) =>
		{
			if (_activePreset != null) _activePreset.SunPitch = v;
			ApplyLivePreview();
		}, "0.0");
		_sldSunPitch = sldPitchRes.Slider;

		var sldYawRes = AddSlider(vSun, TranslationServer.Translate("Sun Yaw (Deg):"), -180.0f, 180.0f, 1.0f, 29.0f, (v) =>
		{
			if (_activePreset != null) _activePreset.SunYaw = v;
			ApplyLivePreview();
		}, "0.0");
		_sldSunYaw = sldYawRes.Slider;

		var sldSunEnergyRes = AddSlider(vSun, TranslationServer.Translate("Sun Energy:"), 0.0f, 10.0f, 0.05f, 2.50f, (v) =>
		{
			if (_activePreset != null) _activePreset.SunEnergy = v;
			ApplyLivePreview();
		});
		_sldSunEnergy = sldSunEnergyRes.Slider;

		var cpSunRes = AddColorPicker(vSun, TranslationServer.Translate("Sun Light Color:"), Colors.White, (c) =>
		{
			if (_activePreset != null) _activePreset.SunColorHex = "#" + c.ToHtml(false);
			ApplyLivePreview();
		});
		_cpSunColor = cpSunRes.Picker;

		var sldBiasRes = AddSlider(vSun, TranslationServer.Translate("Shadow Bias:"), 0.0f, 0.2f, 0.005f, 0.03f, (v) =>
		{
			if (_activePreset != null) _activePreset.ShadowBias = v;
			ApplyLivePreview();
		}, "0.000");
		_sldShadowBias = sldBiasRes.Slider;

		var sldNormBiasRes = AddSlider(vSun, TranslationServer.Translate("Shadow Normal Bias:"), 0.0f, 5.0f, 0.05f, 1.2f, (v) =>
		{
			if (_activePreset != null) _activePreset.ShadowNormalBias = v;
			ApplyLivePreview();
		});
		_sldShadowNormalBias = sldNormBiasRes.Slider;
	}

	private void BuildAmbientTab(TabContainer tabContainer)
	{
		var tabAmbient = new ScrollContainer();
		tabAmbient.Name = TranslationServer.Translate("Ambient & Fill");
		var vAmbient = new VBoxContainer();
		vAmbient.Name = "VAmbient_VBoxContainer";
		vAmbient.AddThemeConstantOverride("separation", 6);
		vAmbient.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		tabAmbient.AddChild(vAmbient);
		tabContainer.AddChild(tabAmbient);

		AddSectionHeader(vAmbient, TranslationServer.Translate("Ambient Sky Lighting"));
		var sldAmbEnergyRes = AddSlider(vAmbient, TranslationServer.Translate("Ambient Energy:"), 0.0f, 5.0f, 0.05f, 0.80f, (v) =>
		{
			if (_activePreset != null) _activePreset.AmbientEnergy = v;
			ApplyLivePreview();
		});
		_sldAmbientEnergy = sldAmbEnergyRes.Slider;

		var cpAmbRes = AddColorPicker(vAmbient, TranslationServer.Translate("Ambient Color:"), Colors.Gray, (c) =>
		{
			if (_activePreset != null) _activePreset.AmbientColorHex = "#" + c.ToHtml(false);
			ApplyLivePreview();
		});
		_cpAmbientColor = cpAmbRes.Picker;

		AddSectionHeader(vAmbient, TranslationServer.Translate("Character Readability Fill Light"));
		var sldCharFillRes = AddSlider(vAmbient, TranslationServer.Translate("Fill Light Energy:"), 0.0f, 2.0f, 0.02f, 0.15f, (v) =>
		{
			if (_activePreset != null) _activePreset.CharacterFillEnergy = v;
			ApplyLivePreview();
		});
		_sldCharacterFill = sldCharFillRes.Slider;
	}

	private void BuildFogTab(TabContainer tabContainer)
	{
		var tabFog = new ScrollContainer();
		tabFog.Name = TranslationServer.Translate("Atmospheric Fog");
		var vFog = new VBoxContainer();
		vFog.Name = "VFog_VBoxContainer";
		vFog.AddThemeConstantOverride("separation", 6);
		vFog.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		tabFog.AddChild(vFog);
		tabContainer.AddChild(tabFog);

		AddSectionHeader(vFog, TranslationServer.Translate("Volumetric Fog & Distance"));
		_chkFogEnabled = AddCheckBox(vFog, TranslationServer.Translate("Enable Atmospheric Fog"), true, (val) =>
		{
			if (_activePreset != null) _activePreset.FogEnabled = val;
			ApplyLivePreview();
		});

		var sldFogDensRes = AddSlider(vFog, TranslationServer.Translate("Fog Density:"), 0.0f, 0.1f, 0.0005f, 0.0080f, (v) =>
		{
			if (_activePreset != null) _activePreset.FogDensity = v;
			ApplyLivePreview();
		}, "0.0000");
		_sldFogDensity = sldFogDensRes.Slider;

		var cpFogRes = AddColorPicker(vFog, TranslationServer.Translate("Fog Light Color:"), Colors.LightGray, (c) =>
		{
			if (_activePreset != null) _activePreset.FogColorHex = "#" + c.ToHtml(false);
			ApplyLivePreview();
		});
		_cpFogColor = cpFogRes.Picker;

		var sldBaseFogRes = AddSlider(vFog, TranslationServer.Translate("Base Fog Density:"), 0.0f, 0.1f, 0.001f, 0.0f, (v) =>
		{
			if (_activePreset != null) _activePreset.BaseFogDensity = v;
			ApplyLivePreview();
		}, "0.000");
		_sldBaseFogDensity = sldBaseFogRes.Slider;

	}

	private void BuildSkyTab(TabContainer tabContainer)
	{
		var tabSky = new ScrollContainer();
		tabSky.Name = TranslationServer.Translate("Sky & Atmosphere");
		var vSky = new VBoxContainer();
		vSky.Name = "VSky_VBoxContainer";
		vSky.AddThemeConstantOverride("separation", 6);
		vSky.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		tabSky.AddChild(vSky);
		tabContainer.AddChild(tabSky);

		vSky.AddChild(CreateRandomizeButton(RandomizeSkyAtmosphere));

		AddSectionHeader(vSky, TranslationServer.Translate("Sky Gradient & Skybox"));
		var cpSkyHorizonRes = AddColorPicker(vSky, TranslationServer.Translate("Horizon Color:"), new Color(0.44f, 0.56f, 0.67f), (c) =>
		{
			if (_activePreset != null) _activePreset.SkyHorizonColorHex = "#" + c.ToHtml(false);
			ApplyLivePreview();
		});
		_cpSkyHorizon = cpSkyHorizonRes.Picker;

		var cpSkyZenithRes = AddColorPicker(vSky, TranslationServer.Translate("Zenith Color:"), new Color(0.07f, 0.21f, 0.42f), (c) =>
		{
			if (_activePreset != null) _activePreset.SkyZenithColorHex = "#" + c.ToHtml(false);
			ApplyLivePreview();
		});
		_cpSkyZenith = cpSkyZenithRes.Picker;

		var sldGradientHeightRes = AddSlider(vSky, TranslationServer.Translate("Gradient Height:"), 0.05f, 2.0f, 0.01f, 0.94f, (v) =>
		{
			if (_activePreset != null) _activePreset.SkyGradientHeight = v;
			ApplyLivePreview();
		});
		_sldSkyGradientHeight = sldGradientHeightRes.Slider;
		AddDescription(vSky, TranslationServer.Translate("How much of the sky the horizon colour covers before the zenith colour takes over. These colours also tint a skybox, which stays visible over the gradient."));

		AddSectionHeader(vSky, TranslationServer.Translate("Clouds"));
		var sldCloudCoverageRes = AddSlider(vSky, TranslationServer.Translate("Cloud Coverage:"), 0.0f, 1.0f, 0.01f, 0.49f, (v) =>
		{
			if (_activePreset != null) _activePreset.SkyCloudCoverage = v;
			ApplyLivePreview();
		});
		_sldSkyCloudCoverage = sldCloudCoverageRes.Slider;

		var sldCloudSoftnessRes = AddSlider(vSky, TranslationServer.Translate("Cloud Softness:"), 0.01f, 0.8f, 0.01f, 0.20f, (v) =>
		{
			if (_activePreset != null) _activePreset.SkyCloudSoftness = v;
			ApplyLivePreview();
		});
		_sldSkyCloudSoftness = sldCloudSoftnessRes.Slider;

		var sldCloudOpacityRes = AddSlider(vSky, TranslationServer.Translate("Cloud Opacity:"), 0.0f, 1.0f, 0.01f, 0.87f, (v) =>
		{
			if (_activePreset != null) _activePreset.SkyCloudOpacity = v;
			ApplyLivePreview();
		});
		_sldSkyCloudOpacity = sldCloudOpacityRes.Slider;

		var sldCloudScaleRes = AddSlider(vSky, TranslationServer.Translate("Cloud Scale:"), 0.2f, 8.0f, 0.05f, 2.10f, (v) =>
		{
			if (_activePreset != null) _activePreset.SkyCloudScale = v;
			ApplyLivePreview();
		});
		_sldSkyCloudScale = sldCloudScaleRes.Slider;

		var sldCloudSpeedRes = AddSlider(vSky, TranslationServer.Translate("Cloud Speed:"), 0.0f, 4.0f, 0.05f, 1.00f, (v) =>
		{
			if (_activePreset != null) _activePreset.SkyCloudSpeed = v;
			ApplyLivePreview();
		});
		_sldSkyCloudSpeed = sldCloudSpeedRes.Slider;

		var cpCloudShadeRes = AddColorPicker(vSky, TranslationServer.Translate("Cloud Shade Color:"), new Color(0.506f, 0.576f, 0.643f), (c) =>
		{
			if (_activePreset != null) _activePreset.SkyCloudShadowColorHex = "#" + c.ToHtml(false);
			ApplyLivePreview();
		});
		_cpSkyCloudShade = cpCloudShadeRes.Picker;

		var cpCloudColorRes = AddColorPicker(vSky, TranslationServer.Translate("Cloud Lit Color:"), new Color(0.780f, 0.780f, 0.780f), (c) =>
		{
			if (_activePreset != null) _activePreset.SkyCloudColorHex = "#" + c.ToHtml(false);
			ApplyLivePreview();
		});
		_cpSkyCloudColor = cpCloudColorRes.Picker;

		var sldCloudSunTintRes = AddSlider(vSky, TranslationServer.Translate("Cloud Sun Tint:"), 0.0f, 1.0f, 0.01f, 0.13f, (v) =>
		{
			if (_activePreset != null) _activePreset.SkyCloudSunTint = v;
			ApplyLivePreview();
		});
		_sldSkyCloudSunTint = sldCloudSunTintRes.Slider;
		AddDescription(vSky, TranslationServer.Translate("How much of the sunlight's colour the lit side of a cloud takes on, which is what turns clouds gold at dusk."));

		AddSectionHeader(vSky, TranslationServer.Translate("Sun & Haze"));
		var sldSunGlowRes = AddSlider(vSky, TranslationServer.Translate("Sun Glow:"), 0.0f, 4.0f, 0.05f, 1.00f, (v) =>
		{
			if (_activePreset != null) _activePreset.SkySunGlow = v;
			ApplyLivePreview();
		});
		_sldSkySunGlow = sldSunGlowRes.Slider;

		var sldSunHaloRes = AddSlider(vSky, TranslationServer.Translate("Sun Halo:"), 0.0f, 2.0f, 0.01f, 0.35f, (v) =>
		{
			if (_activePreset != null) _activePreset.SkySunHalo = v;
			ApplyLivePreview();
		});
		_sldSkySunHalo = sldSunHaloRes.Slider;

		var cpHazeColorRes = AddColorPicker(vSky, TranslationServer.Translate("Horizon Haze Color:"), new Color(0.396f, 0.584f, 0.714f), (c) =>
		{
			if (_activePreset != null) _activePreset.SkyHorizonHazeColorHex = "#" + c.ToHtml(false);
			ApplyLivePreview();
		});
		_cpSkyHazeColor = cpHazeColorRes.Picker;

		var sldHazeStrengthRes = AddSlider(vSky, TranslationServer.Translate("Haze Strength:"), 0.0f, 1.0f, 0.01f, 1.00f, (v) =>
		{
			if (_activePreset != null) _activePreset.SkyHazeStrength = v;
			ApplyLivePreview();
		});
		_sldSkyHazeStrength = sldHazeStrengthRes.Slider;
		AddDescription(vSky, TranslationServer.Translate("How strongly the haze colours the sky below the board, as if seen through the air."));
	}

	private void RandomizeSkyAtmosphere()
	{
		if (_activePreset == null) return;

		var rng = new Random();

		// One hue for the clouds and the haze keeps a random atmosphere readable as one kind of weather rather than as
		// several skies layered on top of each other.
		float baseHue = (float)rng.NextDouble();
		Color cloudShade = Color.FromHsv(baseHue, 0.12f + (float)rng.NextDouble() * 0.22f, 0.18f + (float)rng.NextDouble() * 0.28f);
		Color cloudLit = Color.FromHsv(baseHue, 0.02f + (float)rng.NextDouble() * 0.18f, 0.62f + (float)rng.NextDouble() * 0.33f);
		Color haze = Color.FromHsv(baseHue, 0.18f + (float)rng.NextDouble() * 0.30f, 0.34f + (float)rng.NextDouble() * 0.34f);

		_activePreset.SkyGradientHeight = (float)Math.Round(0.40 + rng.NextDouble() * 1.00, 2);
		_activePreset.SkyCloudCoverage = (float)Math.Round(0.22 + rng.NextDouble() * 0.56, 2);
		_activePreset.SkyCloudSoftness = (float)Math.Round(0.06 + rng.NextDouble() * 0.38, 2);
		_activePreset.SkyCloudOpacity = (float)Math.Round(0.45 + rng.NextDouble() * 0.55, 2);
		_activePreset.SkyCloudScale = (float)Math.Round(0.80 + rng.NextDouble() * 4.20, 2);
		_activePreset.SkyCloudSpeed = (float)Math.Round(rng.NextDouble() * 2.50, 2);
		_activePreset.SkyCloudShadowColorHex = "#" + cloudShade.ToHtml(false);
		_activePreset.SkyCloudColorHex = "#" + cloudLit.ToHtml(false);
		_activePreset.SkyCloudSunTint = (float)Math.Round(0.02 + rng.NextDouble() * 0.45, 2);
		_activePreset.SkySunGlow = (float)Math.Round(0.40 + rng.NextDouble() * 1.60, 2);
		_activePreset.SkySunHalo = (float)Math.Round(rng.NextDouble() * 0.80, 2);
		_activePreset.SkyHorizonHazeColorHex = "#" + haze.ToHtml(false);
		_activePreset.SkyHazeStrength = (float)Math.Round(0.30 + rng.NextDouble() * 0.70, 2);

		// The controls have to show what was rolled, and the viewport has to draw it, or the button looks like nothing.
		PopulateFormFromActivePreset();
		ApplyLivePreview();
	}

	private Button CreateRandomizeButton(Action onPressed)
	{
		var btn = CreateDialogButton();
		btn.Text = "🎲 " + TranslationServer.Translate("Randomize All");
		btn.CustomMinimumSize = new Vector2(0, 28);
		btn.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
		btn.AddThemeFontSizeOverride("font_size", 11);
		UIStyle.ApplyMapEditorRandomizeButtonStyle(btn);

		btn.Pressed += onPressed;
		return btn;
	}

	private void BuildPostProcessingTab(TabContainer tabContainer)
	{
		var tabPost = new ScrollContainer();
		tabPost.Name = TranslationServer.Translate("Post-Processing & SSAO");
		var vPost = new VBoxContainer();
		vPost.Name = "VPost_VBoxContainer";
		vPost.AddThemeConstantOverride("separation", 6);
		vPost.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		tabPost.AddChild(vPost);
		tabContainer.AddChild(tabPost);

		BuildSsaoSection(vPost);
		BuildColorGradingSection(vPost);
	}

	private void BuildSsaoSection(VBoxContainer vPost)
	{
		AddSectionHeader(vPost, TranslationServer.Translate("Screen Space Ambient Occlusion (SSAO)"));
		_chkSsaoEnabled = AddCheckBox(vPost, TranslationServer.Translate("Enable SSAO"), true, (val) =>
		{
			if (_activePreset != null) _activePreset.SsaoEnabled = val;
			ApplyLivePreview();
		});

		var sldSsaoRadRes = AddSlider(vPost, TranslationServer.Translate("SSAO Radius:"), 0.1f, 5.0f, 0.05f, 1.20f, (v) =>
		{
			if (_activePreset != null) _activePreset.SsaoRadius = v;
			ApplyLivePreview();
		});
		_sldSsaoRadius = sldSsaoRadRes.Slider;

		var sldSsaoIntRes = AddSlider(vPost, TranslationServer.Translate("SSAO Intensity:"), 0.0f, 5.0f, 0.05f, 0.40f, (v) =>
		{
			if (_activePreset != null) _activePreset.SsaoIntensity = v;
			ApplyLivePreview();
		});
		_sldSsaoIntensity = sldSsaoIntRes.Slider;

		var sldSsaoDetRes = AddSlider(vPost, TranslationServer.Translate("SSAO Detail:"), 0.0f, 1.0f, 0.05f, 0.50f, (v) =>
		{
			if (_activePreset != null) _activePreset.SsaoDetail = v;
			ApplyLivePreview();
		});
		_sldSsaoDetail = sldSsaoDetRes.Slider;
	}

	private void BuildColorGradingSection(VBoxContainer vPost)
	{
		AddSectionHeader(vPost, TranslationServer.Translate("Color Grading & Bloom"));
		var sldExpRes = AddSlider(vPost, TranslationServer.Translate("Tonemap Exposure:"), 0.1f, 3.0f, 0.02f, 1.18f, (v) =>
		{
			if (_activePreset != null) _activePreset.TonemapExposure = v;
			ApplyLivePreview();
		});
		_sldExposure = sldExpRes.Slider;

		var sldContRes = AddSlider(vPost, TranslationServer.Translate("Contrast:"), 0.5f, 2.0f, 0.02f, 1.02f, (v) =>
		{
			if (_activePreset != null) _activePreset.AdjustmentContrast = v;
			ApplyLivePreview();
		});
		_sldContrast = sldContRes.Slider;

		var sldSatRes = AddSlider(vPost, TranslationServer.Translate("Saturation:"), 0.0f, 2.0f, 0.02f, 1.06f, (v) =>
		{
			if (_activePreset != null) _activePreset.AdjustmentSaturation = v;
			ApplyLivePreview();
		});
		_sldSaturation = sldSatRes.Slider;

		var sldGlowIntRes = AddSlider(vPost, TranslationServer.Translate("Glow Intensity:"), 0.0f, 2.0f, 0.05f, 0.15f, (v) =>
		{
			if (_activePreset != null) _activePreset.GlowIntensity = v;
			ApplyLivePreview();
		});
		_sldGlowIntensity = sldGlowIntRes.Slider;

		var sldGlowBloomRes = AddSlider(vPost, TranslationServer.Translate("Glow Bloom:"), 0.0f, 1.0f, 0.02f, 0.14f, (v) =>
		{
			if (_activePreset != null) _activePreset.GlowBloom = v;
			ApplyLivePreview();
		});
		_sldGlowBloom = sldGlowBloomRes.Slider;

		var sldGlowStrRes = AddSlider(vPost, TranslationServer.Translate("Glow Strength:"), 0.0f, 2.0f, 0.05f, 0.90f, (v) =>
		{
			if (_activePreset != null) _activePreset.GlowStrength = v;
			ApplyLivePreview();
		});
		_sldGlowStrength = sldGlowStrRes.Slider;
	}

	private void BuildWeatherTab(TabContainer tabContainer)
	{
		var tabWeather = new ScrollContainer();
		tabWeather.Name = TranslationServer.Translate("Weather & Precipitation");
		var vWeather = new VBoxContainer();
		vWeather.Name = "VWeather_VBoxContainer";
		vWeather.AddThemeConstantOverride("separation", 6);
		vWeather.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		tabWeather.AddChild(vWeather);
		tabContainer.AddChild(tabWeather);

		AddSectionHeader(vWeather, TranslationServer.Translate("Precipitation & VFX"));
		var weatherRow = new HBoxContainer();
		weatherRow.Name = "WeatherRow_HBoxContainer";
		weatherRow.AddChild(new Label { Text = TranslationServer.Translate("Weather Condition:"), CustomMinimumSize = new Vector2(130, 0) });
		_optWeatherType = new OptionButton();
		_optWeatherType.Name = "OptWeatherType_OptionButton";
		_optWeatherType.AddItem(TranslationServer.Translate("Clear"), 0);
		_optWeatherType.AddItem(TranslationServer.Translate("Rain Shower"), 1);
		_optWeatherType.AddItem(TranslationServer.Translate("Dense Fog"), 2);
		_optWeatherType.AddItem(TranslationServer.Translate("Snow"), 3);
		_optWeatherType.ItemSelected += HandleWeatherTypeSelection;
		weatherRow.AddChild(_optWeatherType);
		vWeather.AddChild(weatherRow);

		var sldRainRes = AddSlider(vWeather, TranslationServer.Translate("Particle Density:"), 0.0f, 3000.0f, 50.0f, 0.0f, (v) =>
		{
			if (_activePreset != null) _activePreset.RainParticleDensity = (int)v;
			ApplyLivePreview();
		}, "0");
		_sldRainDensity = sldRainRes.Slider;

		AddSectionHeader(vWeather, TranslationServer.Translate("In-Game Notification Banner"));
		var bannerRow = new HBoxContainer();
		bannerRow.Name = "BannerRow_HBoxContainer";
		bannerRow.AddChild(new Label { Text = TranslationServer.Translate("Forecast Text:"), CustomMinimumSize = new Vector2(130, 0) });
		_txtAnnouncement = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_txtAnnouncement.TextChanged += (t) =>
		{
			if (_activePreset != null) _activePreset.WeatherAnnouncement = t;
		};
		bannerRow.AddChild(_txtAnnouncement);
		vWeather.AddChild(bannerRow);
	}

	private void HandleWeatherTypeSelection(long idx)
	{
		if (_activePreset == null) return;

		_activePreset.WeatherType = idx switch
		{
			1 => "rain",
			2 => "fog",
			3 => "snow",
			_ => "clear"
		};

		UpdateRainDensityForWeatherType();

		ApplyLivePreview();
	}

	private void UpdateRainDensityForWeatherType()
	{
		if (_activePreset.WeatherType == "rain" && _activePreset.RainParticleDensity <= 0)
		{
			SetRainDensity(800);
		}
		else if (_activePreset.WeatherType == "snow" && _activePreset.RainParticleDensity <= 0)
		{
			SetRainDensity(600);
		}
		else if (_activePreset.WeatherType == "clear" || _activePreset.WeatherType == "fog")
		{
			SetRainDensity(0);
		}
	}

	private void SetRainDensity(int density)
	{
		_activePreset.RainParticleDensity = density;
		if (_sldRainDensity != null) _sldRainDensity.Value = density;
	}


	public void OpenWithPresets(List<EnvironmentPresetConfig> presets, string? initialPresetId = null, string? defaultPresetId = null)
	{
		_presets.Clear();
		_initialSnapshots.Clear();
		foreach (var p in presets)
		{
			_presets.Add(p.Clone());
			_initialSnapshots.Add(p.Clone());
		}

		if (_presets.Count == 0)
		{
			_presets = EnvironmentPresetConfig.CreateDefaultPresets();
			foreach (var p in _presets) _initialSnapshots.Add(p.Clone());
		}

		_defaultPresetId = !string.IsNullOrWhiteSpace(defaultPresetId) ? defaultPresetId : (_presets.Count > 0 ? _presets[0].Id : "day");

		UpdatePresetListUI();

		int selIdx = 0;
		if (!string.IsNullOrWhiteSpace(initialPresetId))
		{
			selIdx = _presets.FindIndex(p => string.Equals(p.Id, initialPresetId, StringComparison.OrdinalIgnoreCase));
			if (selIdx < 0) selIdx = 0;
		}

		SelectPreset(selIdx);
		OpenDialog();
	}

	private void UpdatePresetListUI()
	{
		_optPresetSelect.Clear();
		for (int i = 0; i < _presets.Count; i++)
		{
			string prefix = string.Equals(_presets[i].Id, _defaultPresetId, StringComparison.OrdinalIgnoreCase) ? "★ " : "";
			_optPresetSelect.AddItem($"{prefix}{_presets[i].Name} ({_presets[i].Id})", i);
		}

		if (_selectedPresetIdx >= 0 && _selectedPresetIdx < _presets.Count)
		{
			_optPresetSelect.Selected = _selectedPresetIdx;
		}
	}

	private void SelectPreset(int idx)
	{
		if (idx < 0 || idx >= _presets.Count) return;
		_selectedPresetIdx = idx;
		_activePreset = _presets[idx];
		PopulateFormFromActivePreset();
		ApplyLivePreview();
	}

	private void PopulateFormFromActivePreset()
	{
		if (_activePreset == null) return;
		_txtName.Text = _activePreset.Name;
		_txtId.Text = _activePreset.Id;

		bool isDefault = string.Equals(_activePreset.Id, _defaultPresetId, StringComparison.OrdinalIgnoreCase);
		_lblDefaultBadge.Text = isDefault ? "★ " + TranslationServer.Translate("Default Map Preset") : "";

		_sldSunPitch.Value = _activePreset.SunPitch;
		_sldSunYaw.Value = _activePreset.SunYaw;
		_sldSunEnergy.Value = _activePreset.SunEnergy;
		_cpSunColor.Color = _activePreset.GetSunColor();
		_sldShadowBias.Value = _activePreset.ShadowBias;
		_sldShadowNormalBias.Value = _activePreset.ShadowNormalBias;

		_sldAmbientEnergy.Value = _activePreset.AmbientEnergy;
		_cpAmbientColor.Color = _activePreset.GetAmbientColor();
		_sldCharacterFill.Value = _activePreset.CharacterFillEnergy;

		_chkFogEnabled.ButtonPressed = _activePreset.FogEnabled;
		_sldFogDensity.Value = _activePreset.FogDensity;
		_cpFogColor.Color = _activePreset.GetFogColor();
		_sldBaseFogDensity.Value = _activePreset.BaseFogDensity;
		_cpSkyHorizon.Color = _activePreset.GetSkyHorizonColor();
		_cpSkyZenith.Color = _activePreset.GetSkyZenithColor();
		_sldSkyGradientHeight.Value = _activePreset.SkyGradientHeight;

		_sldSkyCloudCoverage.Value = _activePreset.SkyCloudCoverage;
		_sldSkyCloudSoftness.Value = _activePreset.SkyCloudSoftness;
		_sldSkyCloudOpacity.Value = _activePreset.SkyCloudOpacity;
		_sldSkyCloudScale.Value = _activePreset.SkyCloudScale;
		_sldSkyCloudSpeed.Value = _activePreset.SkyCloudSpeed;
		_cpSkyCloudShade.Color = _activePreset.GetSkyCloudShadowColor();
		_cpSkyCloudColor.Color = _activePreset.GetSkyCloudColor();
		_sldSkyCloudSunTint.Value = _activePreset.SkyCloudSunTint;

		_sldSkySunGlow.Value = _activePreset.SkySunGlow;
		_sldSkySunHalo.Value = _activePreset.SkySunHalo;
		_cpSkyHazeColor.Color = _activePreset.GetSkyHorizonHazeColor();
		_sldSkyHazeStrength.Value = _activePreset.SkyHazeStrength;

		_chkSsaoEnabled.ButtonPressed = _activePreset.SsaoEnabled;
		_sldSsaoRadius.Value = _activePreset.SsaoRadius;
		_sldSsaoIntensity.Value = _activePreset.SsaoIntensity;
		_sldSsaoDetail.Value = _activePreset.SsaoDetail;

		_sldExposure.Value = _activePreset.TonemapExposure;
		_sldContrast.Value = _activePreset.AdjustmentContrast;
		_sldSaturation.Value = _activePreset.AdjustmentSaturation;
		_sldGlowIntensity.Value = _activePreset.GlowIntensity;
		_sldGlowBloom.Value = _activePreset.GlowBloom;
		_sldGlowStrength.Value = _activePreset.GlowStrength;

		_optWeatherType.Selected = _activePreset.WeatherType?.ToLowerInvariant() switch
		{
			"rain" => 1,
			"fog" => 2,
			"snow" => 3,
			_ => 0
		};
		_sldRainDensity.Value = _activePreset.RainParticleDensity;
		_txtAnnouncement.Text = _activePreset.WeatherAnnouncement ?? "";
	}

	private void OnAddPresetClicked()
	{
		int nextIndex = _presets.Count + 1;
		var newPreset = new EnvironmentPresetConfig
		{
			Id = $"preset_{nextIndex}",
			Name = $"Custom Preset {nextIndex}",
			SunPitch = -55.0f,
			SunYaw = 30.0f,
			SunEnergy = 2.0f,
			AmbientEnergy = 0.8f,
			WeatherType = "clear"
		};
		_presets.Add(newPreset);
		UpdatePresetListUI();
		SelectPreset(_presets.Count - 1);
	}

	private void OnDuplicatePresetClicked()
	{
		if (_activePreset == null) return;
		var dup = _activePreset.Clone();
		dup.Id = $"{_activePreset.Id}_copy";
		dup.Name = $"{_activePreset.Name} (Copy)";
		_presets.Add(dup);
		UpdatePresetListUI();
		SelectPreset(_presets.Count - 1);
	}

	private void OnDeletePresetClicked()
	{
		if (_presets.Count <= 1) return;
		_presets.RemoveAt(_selectedPresetIdx);
		_selectedPresetIdx = Math.Clamp(_selectedPresetIdx, 0, _presets.Count - 1);
		UpdatePresetListUI();
		SelectPreset(_selectedPresetIdx);
	}

	private void OnSetDefaultClicked()
	{
		if (_activePreset == null) return;
		_defaultPresetId = _activePreset.Id;
		UpdatePresetListUI();
		_lblDefaultBadge.Text = "★ " + TranslationServer.Translate("Default Map Preset");
	}

	private void OnResetDefaultsClicked()
	{
		_presets = EnvironmentPresetConfig.CreateDefaultPresets();
		_defaultPresetId = "day";
		UpdatePresetListUI();
		SelectPreset(0);
	}

	private void ApplyLivePreview()
	{
		if (_activePreset == null || _chkLivePreview == null || !_chkLivePreview.ButtonPressed) return;
		if (GameContext.Host != null && GameContext.EnvironmentService != null)
		{
			GameContext.EnvironmentService.ApplyPreset(_activePreset);
		}
	}

	protected override void OnApply()
	{
		if (GameContext.Host != null && GameContext.EnvironmentService != null)
		{
			GameContext.EnvironmentService.LoadPresets(_presets);
			if (!string.IsNullOrWhiteSpace(_defaultPresetId))
			{
				GameContext.EnvironmentService.ApplyPresetById(_defaultPresetId);
			}
			else if (_activePreset != null)
			{
				GameContext.EnvironmentService.ApplyPreset(_activePreset);
			}

			GameContext.Host.EditorHasUnsavedChanges = true;
		}

		string wsPath = MapWorkspaceService.GetActiveWorkspacePath();
		string metaPath = Path.Combine(wsPath, "metadata.json");
		if (File.Exists(metaPath))
		{
			if (GameContext.MetadataService.TryLoadMetadata(wsPath, out var metadataRoot) && metadataRoot != null)
			{
				metadataRoot.CustomEnvironmentPresets = _presets;
				metadataRoot.DefaultEnvironmentPreset = _defaultPresetId;
				GameContext.MetadataService.SaveMetadata(metaPath, metadataRoot);
				Hud?.UpdateLastMetadataSyncTime(metaPath);
			}
		}
	}

	protected override void OnCancel()
	{
		if (GameContext.Host != null && GameContext.EnvironmentService != null)
		{
			GameContext.EnvironmentService.LoadPresets(_initialSnapshots);
			var initial = _initialSnapshots.Count > 0 ? _initialSnapshots[0] : null;
			if (initial != null)
			{
				GameContext.EnvironmentService.ApplyPreset(initial);
			}
		}
	}
}