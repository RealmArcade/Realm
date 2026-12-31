
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;
using Realm.Client.Services;
using Realm.Client.VFX;
using Realm.Shared.Audio;
using Realm.Shared.Textures;
using Realm.Client.Utils;


namespace Realm.Client.UI.MapEditor;

public partial class AbilityVfxDialog
{
	private void BuildControls()
	{
		AssetPreviewViewport previewViewport = Add3DPreviewViewport(BodyContainer, new Vector2(480, 230), new AssetPreviewViewportConfig
		{
			DefaultYawDegrees = 45.0f,
			DefaultPitchDegrees = 30.0f,
			DefaultTargetPosition = new Vector3(0.0f, 0.5f, 0.0f),
			FallbackDistance = 8.0f
		});

		Setup3DEnvironment();

		previewViewport.SetPlaybackCallbacks(
			PlayVfxAnimation,
			PauseVfxAnimation,
			StopVfxAnimation,
			setSpeed: speed =>
			{
				_playbackSpeed = speed;
				if (_vfxInstance != null && GodotObject.IsInstanceValid(_vfxInstance))
				{
					_vfxInstance.SetSpeedScale(_playbackSpeed);
				}
			},
			initialSpeed: _playbackSpeed);

		previewViewport.AddToolbarButton(
			"BtnCastTest_Button",
			$"{UnicodeIcons.FIRE} " + TranslationServer.Translate("Cast Test"),
			TranslationServer.Translate("Simulate casting ability VFX & sound"),
			TriggerCastTest,
			10,
			new Vector2(90, 22));

		var scrollBody = CreateScrollBody(340);
		var configVBox = new VBoxContainer();
		configVBox.Name = "ConfigVBox_VBoxContainer";
		configVBox.AddThemeConstantOverride("separation", 10);
		configVBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		scrollBody.AddChild(configVBox);

		AddSectionHeader(configVBox, "🆔 " + TranslationServer.Translate("IDENTITY"), new Color(0.95f, 0.8f, 0.4f));

		var rowId = BuildIdentityRow(configVBox, "ability/", out _lblObjectTypePrefix);

		_txtSlug = CreateSlugField("ability_slug");
		_txtSlug.TextChanged += (val) =>
		{
			if (_isUpdatingUI) return;
			_slug = TemplateIDHelper.ToSnakeCase(val);
			_abilityId = TemplateIDHelper.NormalizeTemplateID("ability", _slug);
		};
		rowId.AddChild(_txtSlug);
		

		_txtName = AddTextInput(
			configVBox,
			TranslationServer.Translate("Display Name:"),
			_abilityName,
			(val) =>
			{
				if (_isUpdatingUI) return;
				_abilityName = val ?? "";
			},
			TranslationServer.Translate("Ability display name..."),
			140f
		);

		AddSectionHeader(configVBox, "🎨 " + TranslationServer.Translate("ABILITY ICON"), new Color(0.95f, 0.8f, 0.4f));

		var iconRow = new HBoxContainer();
		iconRow.Name = "IconRow_HBoxContainer";
		iconRow.AddThemeConstantOverride("separation", 8);

		var iconPanel = new PanelContainer();
		iconPanel.Name = "IconPanel_PanelContainer";
		iconPanel.CustomMinimumSize = new Vector2(48, 48);
		iconPanel.AddThemeStyleboxOverride("panel", UIStyle.CreateLightInnerPanel());

		_iconPreviewRect = new TextureRect();
		_iconPreviewRect.Name = "IconPreviewRect_TextureRect";
		_iconPreviewRect.CustomMinimumSize = new Vector2(44, 44);
		_iconPreviewRect.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
		_iconPreviewRect.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
		iconPanel.AddChild(_iconPreviewRect);
		iconRow.AddChild(iconPanel);

		var iconDropdownVBox = new VBoxContainer();
		iconDropdownVBox.Name = "IconDropdownVBox_VBoxContainer";
		iconDropdownVBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;

		(_txtIconPath, _setIconPathValue) = AddAssetFilterDropdown(
			iconDropdownVBox,
			TranslationServer.Translate("Icon Texture:"),
			_currentIconPath,
			(all) => ScanAvailableAssets("icons", all),
			(val) =>
			{
				_currentIconPath = val ?? string.Empty;
				UpdateIconPreview(_currentIconPath);
			},
			TranslationServer.Translate("Select or search icon from metadata..."),
			100f
		);

		iconRow.AddChild(iconDropdownVBox);
		configVBox.AddChild(iconRow);

		AddSectionHeader(configVBox, "✨ " + TranslationServer.Translate("VISUAL EFFECT (VFX)"), new Color(0.35f, 0.75f, 0.9f));

		(_txtVisualEffect, _setVisualEffectValue) = AddAssetFilterDropdown(
			configVBox,
			TranslationServer.Translate("Visual Effect (VFX):"),
			_currentVisualEffect,
			(all) => ScanAvailableAssets("vfx", all),
			(val) =>
			{
				_currentVisualEffect = val ?? string.Empty;
				ReloadVfx();
			},
			TranslationServer.Translate("Select or search VFX preset, custom VFX, or texture..."),
			140f
		);


		AddSectionHeader(configVBox, "🎯 " + TranslationServer.Translate("AREA OF EFFECT (AOE)"), new Color(0.4f, 0.85f, 0.5f));

		(_sldAoeRadius, _lblAoeRadiusVal) = AddSlider(
			configVBox,
			TranslationServer.Translate("AoE Radius:"),
			0.0f,
			20.0f,
			0.25f,
			_currentAoeRadius,
			(val) =>
			{
				_currentAoeRadius = val;
				UpdateAoEIndicator(_currentAoeRadius);
			},
			"0.00m",
			140f
		);

		AddSectionHeader(configVBox, "🔊 " + TranslationServer.Translate("AUDIO & CAST SOUND"), new Color(0.9f, 0.6f, 0.35f));

		(_txtCastSound, _setCastSoundValue) = AddAssetFilterDropdown(
			configVBox,
			TranslationServer.Translate("Cast Sound:"),
			_currentCastSound,
			(all) => ScanAvailableAssets("audio", all),
			(val) => { _currentCastSound = val ?? string.Empty; },
			TranslationServer.Translate("Select or search audio event..."),
			140f,
			false,
			(soundVal) => PlaySoundFile(soundVal)
		);
	}

}