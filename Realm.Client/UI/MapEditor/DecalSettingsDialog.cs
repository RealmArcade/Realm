using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Shared.Metadata;
using Realm.Shared.Services;
using Realm.Shared.Textures;

namespace Realm.Client.UI.MapEditor;

[GlobalClass]
public partial class DecalSettingsDialog : FloatingDialogBase
{
	private const string MultiplierSuffix = "x";

	public DecalSettingsDialog() { }

	private string _decalKey = "";
	private string _texturePath = "";
	private float _brightness = 1.0f;
	private Color _tint = Colors.White;
	private float _contrast = 1.0f;
	private float _saturation = 1.0f;
	private float _opacity = 1.0f;
	private float _albedoMix = 1.0f;
	private float _normalStrength = 0.0f;
	private float _roughness = 1.0f;
	private float _metallic = 0.0f;
	private string _blendMode = "Mix";

	private bool _animateOpacity = false;
	private float _opacityPulseSpeed = 1.0f;
	private float _minOpacity = 0.2f;
	private float _maxOpacity = 1.0f;

	private bool _animateEmission = false;
	private float _emissionPulseSpeed = 1.0f;
	private float _minEmission = 0.0f;
	private float _maxEmission = 2.0f;

	private bool _animateScale = false;
	private float _scalePulseSpeed = 1.0f;
	private float _minScaleRatio = 0.8f;
	private float _maxScaleRatio = 1.2f;

	private float _upperFade = 0.3f;
	private float _lowerFade = 0.3f;

	private VfxPlacementMode _placementMode = VfxPlacementMode.Free;
	private float _projectionSize = 0.0f;
	private float _projectionHeight = 0.0f;
	private float _groundOffset = 0.05f;
	private float _normalFade = 0.0f;
	private bool _distanceFadeEnabled = false;
	private float _distanceFadeBegin = 10.0f;
	private float _distanceFadeEnd = 30.0f;

	private bool _isSyncingControls = false;
	private string _slug = "";
	private Label _lblObjectTypePrefix = null!;
	private LineEdit _txtSlug = null!;
	private LineEdit _txtTexturePath = null!;
	private Action<string> _setTexturePathValue = null!;
	private CheckBox _chkAnimateOpacity = null!;
	private HSlider _sldOpacitySpeed = null!;
	private Label _lblOpacitySpeed = null!;
	private HSlider _sldMinOpacity = null!;
	private Label _lblMinOpacity = null!;
	private HSlider _sldMaxOpacity = null!;
	private Label _lblMaxOpacity = null!;

	private CheckBox _chkAnimateEmission = null!;
	private HSlider _sldEmissionSpeed = null!;
	private Label _lblEmissionSpeed = null!;
	private HSlider _sldMinEmission = null!;
	private Label _lblMinEmission = null!;
	private HSlider _sldMaxEmission = null!;
	private Label _lblMaxEmission = null!;

	private CheckBox _chkAnimateScale = null!;
	private HSlider _sldScaleSpeed = null!;
	private Label _lblScaleSpeed = null!;
	private HSlider _sldMinScale = null!;
	private Label _lblMinScale = null!;
	private HSlider _sldMaxScale = null!;
	private Label _lblMaxScale = null!;

	private HSlider _sldUpperFade = null!;
	private Label _lblUpperFade = null!;
	private HSlider _sldLowerFade = null!;
	private Label _lblLowerFade = null!;

	private OptionButton _optPlacementMode = null!;
	private HSlider _sldProjectionSize = null!;
	private Label _lblProjectionSize = null!;
	private HSlider _sldProjectionHeight = null!;
	private Label _lblProjectionHeight = null!;
	private HSlider _sldGroundOffset = null!;
	private Label _lblGroundOffset = null!;
	private HSlider _sldNormalFade = null!;
	private Label _lblNormalFade = null!;
	private CheckBox _chkDistanceFade = null!;
	private HSlider _sldDistanceFadeBegin = null!;
	private Label _lblDistanceFadeBegin = null!;
	private HSlider _sldDistanceFadeEnd = null!;
	private Label _lblDistanceFadeEnd = null!;

	private double _previewAnimTime = 0.0;


	private readonly Dictionary<ulong, DecalNodeState> _originalDecalStates = new();

	private DecalSnapshot _initialSnapshot = null!;
	private string? _initialTemplateJson = null;
	private bool _templateExistedInitially = false;
	private Action<string, DecalMetadata> _onApplied = null!;

	private Label _lblDecalName = null!;
	private TextureRect _previewRect = null!;
	private Texture2D? _baseTexture;

	private HSlider _sldBrightness = null!;
	private Label _lblBrightness = null!;
	private ColorPickerButton _btnTint = null!;
	private HSlider _sldContrast = null!;
	private Label _lblContrast = null!;
	private HSlider _sldSaturation = null!;
	private Label _lblSaturation = null!;
	private HSlider _sldOpacity = null!;
	private Label _lblOpacity = null!;
	private HSlider _sldAlbedoMix = null!;
	private Label _lblAlbedoMix = null!;
	private HSlider _sldNormalStrength = null!;
	private Label _lblNormalStrength = null!;
	private HSlider _sldRoughness = null!;
	private Label _lblRoughness = null!;
	private HSlider _sldMetallic = null!;
	private Label _lblMetallic = null!;
	private OptionButton _optBlendMode = null!;

	public DecalSettingsDialog(MapEditorHUD hud)
		: base(hud, TranslationServer.Translate("Decal Rendering & Blending Properties"), new Vector2(480, 720))
	{
		BuildControls();
	}

	private void BuildControls()
	{
		var scrollBody = CreateScrollBody(600);
		var contentVBox = CreateExpandingContentColumn();
		scrollBody.AddChild(contentVBox);

		_lblDecalName = new Label();
		_lblDecalName.Name = "LblDecalName_Label";
		_lblDecalName.AddThemeFontSizeOverride("font_size", 12);
		_lblDecalName.AddThemeColorOverride("font_color", new Color(0.95f, 0.82f, 0.55f));
		_lblDecalName.HorizontalAlignment = HorizontalAlignment.Center;
		contentVBox.AddChild(_lblDecalName);

		BuildPreviewSection(contentVBox);
		BuildTextureAssetSection(contentVBox);
		BuildColorLightingSection(contentVBox);
		BuildBlendingMaterialSection(contentVBox);
		BuildPlacementSection(contentVBox);
		BuildPropertyAnimationSection(contentVBox);
	}


	private void ReloadBaseTexture()
	{
		string texKey = !string.IsNullOrWhiteSpace(_texturePath)
			? _texturePath
			: (!string.IsNullOrWhiteSpace(_decalKey) && _decalKey.EndsWith(".rtex", StringComparison.OrdinalIgnoreCase) ? _decalKey : string.Empty);

		if (string.IsNullOrWhiteSpace(texKey))
		{
			_baseTexture = null;
			return;
		}

		_baseTexture = GameContext.Host?.LoadDecalTexture(texKey);
		if (_baseTexture != null) return;

		string wsPath = MapWorkspaceService.GetActiveWorkspacePath();
		string filename = Path.GetFileName(texKey);
		string baseKey = Path.GetFileNameWithoutExtension(texKey);

		string[] candidates = new[]
		{
			Path.Combine(wsPath, "Assets", "decals", texKey),
			Path.Combine(wsPath, "Assets", "decals", filename),
			Path.Combine(wsPath, "Assets", "decals", $"{baseKey}.rtex"),
			Path.Combine(wsPath, "Assets", $"{baseKey}.rtex"),
			Path.Combine(wsPath, texKey)
		};

		foreach (var p in candidates)
		{
			if (TryLoadRtexTexture(p)) break;
		}
	}

	private bool TryLoadRtexTexture(string path)
	{
		if (!File.Exists(path) || !path.EndsWith(".rtex", StringComparison.OrdinalIgnoreCase)) return false;

		byte[] rtexBytes = File.ReadAllBytes(path);
		byte[]? webpBytes = RtexFile.GetLayer(rtexBytes, 0);
		if (webpBytes == null || webpBytes.Length == 0) return false;

		var img = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
		if (img.LoadWebpFromBuffer(webpBytes) == Error.Ok || img.LoadPngFromBuffer(webpBytes) == Error.Ok)
		{
			_baseTexture = ImageTexture.CreateFromImage(img);
			return true;
		}

		return false;
	}

	public static DecalMetadata ResolveDecalMetadata(string decalKey, DecalMetadata? providedData = null)
	{
		DecalMetadata? metadataEntry = FindMetadataEntry(decalKey);
		if (metadataEntry != null) return metadataEntry;

		var result = providedData ?? new DecalMetadata
		{
			AlbedoMix = 1.0f,
			Roughness = 1.0f,
			OpacityPulseSpeed = 1.0f,
			MinOpacity = 0.2f,
			MaxOpacity = 1.0f,
			EmissionPulseSpeed = 1.0f,
			MaxEmission = 2.0f,
			ScalePulseSpeed = 1.0f,
			MinScaleRatio = 0.8f,
			MaxScaleRatio = 1.2f,
			UpperFade = 0.3f,
			LowerFade = 0.3f
		};
		ResolveFromInWorldDecal(decalKey, result);
		return result;
	}

	private static DecalMetadata? FindMetadataEntry(string decalKey)
	{
		try
		{
			string wsPath = MapWorkspaceService.GetActiveWorkspacePath();
			MapMetadata metadata = MapFileService.LoadMetadata(wsPath);
			return EditorDecalMetadata.FindDecalMetadata(metadata, decalKey, Path.GetFileName(decalKey), Path.GetFileNameWithoutExtension(decalKey));
		}
		catch
		{
			return null;
		}
	}

	private static void ResolveFromInWorldDecal(string decalKey, DecalMetadata result)
	{
		if (GameContext.Host?.AllDecals == null) return;

		string baseKey = Path.GetFileNameWithoutExtension(decalKey);
		foreach (var decal in GameContext.Host.AllDecals)
		{
			if (!TryMatchDecal(decal, decalKey, baseKey, out Decal3D matched)) continue;

			ApplyDecalStateToResult(matched, result);
			return;
		}
	}

	private static bool TryMatchDecal(Decal? decal, string decalKey, string baseKey, out Decal3D matched)
	{
		matched = null!;
		if (decal == null || !GodotObject.IsInstanceValid(decal) || decal is not Decal3D placementDecal) return false;

		string decalId = placementDecal.DecalId;
		string decalBaseKey = Path.GetFileNameWithoutExtension(decalId);
		if (!decalId.Equals(decalKey, StringComparison.OrdinalIgnoreCase) && !decalBaseKey.Equals(baseKey, StringComparison.OrdinalIgnoreCase)) return false;

		matched = placementDecal;
		return true;
	}

	private static void ApplyDecalStateToResult(Decal3D decal, DecalMetadata result)
	{
		result.AlbedoMix = decal.AlbedoMix;
		result.Tint = $"#{decal.Modulate.ToHtml(false)}";
		result.Opacity = decal.Modulate.A;
		result.NormalStrength = decal.TextureNormal != null ? 1.0f : 0.0f;
		result.Roughness = 1.0f;
		result.Metallic = 0.0f;
		result.UpperFade = decal.UpperFade;
		result.LowerFade = decal.LowerFade;
		result.NormalFade = decal.NormalFade;
		result.DistanceFadeEnabled = decal.DistanceFadeEnabled;
		result.DistanceFadeBegin = decal.DistanceFadeBegin;
		result.DistanceFadeEnd = decal.DistanceFadeBegin + decal.DistanceFadeLength;
		result.ProjectionSize = decal.Size.X;
		result.ProjectionHeight = decal.Size.Z;
		result.PlacementMode = decal.GroundProjected ? VfxPlacementMode.GroundProjected : VfxPlacementMode.Free;
		result.GroundOffset = decal.GroundOffset;
		result.BlendMode = decal.TextureEmission != null ? (decal.AlbedoMix <= 0.01f ? "Additive" : "Screen") : "Mix";
		result.AnimateOpacity = decal.Animation.AnimateOpacity;
		result.OpacityPulseSpeed = decal.Animation.OpacityPulseSpeed;
		result.MinOpacity = decal.Animation.MinOpacity;
		result.MaxOpacity = decal.Animation.MaxOpacity;
		result.AnimateEmission = decal.Animation.AnimateEmission;
		result.EmissionPulseSpeed = decal.Animation.EmissionPulseSpeed;
		result.MinEmission = decal.Animation.MinEmission;
		result.MaxEmission = decal.Animation.MaxEmission;
		result.AnimateScale = decal.Animation.AnimateScale;
		result.ScalePulseSpeed = decal.Animation.ScalePulseSpeed;
		result.MinScaleRatio = decal.Animation.MinScaleRatio;
		result.MaxScaleRatio = decal.Animation.MaxScaleRatio;
	}

	public void OpenForDecal(string decalKey, DecalMetadata? decalData, Action<string, DecalMetadata> onApplied)
	{
		var (_, parsedSlug) = TemplateIDHelper.ParseTemplateID(decalKey);
		_slug = !string.IsNullOrWhiteSpace(parsedSlug) ? TemplateIDHelper.ToSnakeCase(parsedSlug) : TemplateIDHelper.ToSnakeCase(decalKey);
		_decalKey = TemplateIDHelper.NormalizeTemplateID("decal", _slug);
		_onApplied = onApplied;
		_lblDecalName.Text = TranslationServer.Translate("TemplateID:") + " " + _decalKey;

		DecalMetadata resolvedData = ResolveDecalMetadata(decalKey, decalData);

		_texturePath = ResolveTexturePath(decalKey, resolvedData);

		_brightness = resolvedData.Brightness;
		_contrast = resolvedData.Contrast;
		_saturation = resolvedData.Saturation;
		_opacity = resolvedData.Opacity;
		_albedoMix = resolvedData.AlbedoMix;
		_normalStrength = resolvedData.NormalStrength;
		_roughness = resolvedData.Roughness;
		_metallic = resolvedData.Metallic;
		_blendMode = string.IsNullOrWhiteSpace(resolvedData.BlendMode) ? "Mix" : resolvedData.BlendMode;

		_animateOpacity = resolvedData.AnimateOpacity;
		_opacityPulseSpeed = resolvedData.OpacityPulseSpeed;
		_minOpacity = resolvedData.MinOpacity;
		_maxOpacity = resolvedData.MaxOpacity;

		_animateEmission = resolvedData.AnimateEmission;
		_emissionPulseSpeed = resolvedData.EmissionPulseSpeed;
		_minEmission = resolvedData.MinEmission;
		_maxEmission = resolvedData.MaxEmission;

		_animateScale = resolvedData.AnimateScale;
		_scalePulseSpeed = resolvedData.ScalePulseSpeed;
		_minScaleRatio = resolvedData.MinScaleRatio;
		_maxScaleRatio = resolvedData.MaxScaleRatio;

		_upperFade = resolvedData.UpperFade;
		_lowerFade = resolvedData.LowerFade;

		_placementMode = resolvedData.PlacementMode;
		_projectionSize = resolvedData.ProjectionSize;
		_projectionHeight = resolvedData.ProjectionHeight;
		_groundOffset = resolvedData.GroundOffset;
		_normalFade = resolvedData.NormalFade;
		_distanceFadeEnabled = resolvedData.DistanceFadeEnabled;
		_distanceFadeBegin = resolvedData.DistanceFadeBegin;
		_distanceFadeEnd = resolvedData.DistanceFadeEnd;

		_tint = Colors.White;
		if (!string.IsNullOrWhiteSpace(resolvedData.Tint) && resolvedData.Tint.StartsWith('#')) _tint = Color.FromHtml(resolvedData.Tint);

		TrackOriginalDecalStates(decalKey);
		TakeInitialSnapshot();

		SyncControlsWithValues();
		ReloadBaseTexture();
		UpdateLivePreviewAndWorld();
		OpenDialog();
	}

	protected override string GetRandomizeTemplateSlug()
	{
		return !string.IsNullOrEmpty(_decalKey) ? _decalKey : $"decal/{_slug}";
	}

	protected override void OnAssetsRandomized()
	{
		string targetId = GetRandomizeTemplateSlug();
		string wsPath = MapWorkspaceService.GetActiveWorkspacePath();

		var metadata = MapFileService.LoadMetadata(wsPath);
		if (metadata?.Decals != null)
		{
			var (_, curSlug) = TemplateIDHelper.ParseTemplateID(targetId);
			Realm.Shared.Metadata.DecalMetadata? foundMeta = null;
			if (metadata.Decals.TryGetValue(targetId, out foundMeta) ||
			    (!string.IsNullOrEmpty(curSlug) && metadata.Decals.TryGetValue(curSlug, out foundMeta)) ||
			    (!string.IsNullOrEmpty(_texturePath) && metadata.Decals.TryGetValue(_texturePath, out foundMeta)))
			{
				if (foundMeta != null && !string.IsNullOrEmpty(foundMeta.TexturePath))
				{
					_texturePath = foundMeta.TexturePath;
				}
			}
		}

		SyncControlsWithValues();
		ReloadBaseTexture();
		UpdateLivePreviewAndWorld();
	}

	private string ResolveTexturePath(string decalKey, DecalMetadata resolvedData)
	{
		string rawTexturePath = resolvedData.TexturePath ?? string.Empty;

		if (string.IsNullOrWhiteSpace(rawTexturePath) && decalKey.EndsWith(".rtex", StringComparison.OrdinalIgnoreCase))
		{
			rawTexturePath = decalKey;
		}

		if (string.IsNullOrWhiteSpace(rawTexturePath))
		{
			rawTexturePath = ResolveFallbackTexturePath();
		}

		return rawTexturePath ?? string.Empty;
	}

	private string ResolveFallbackTexturePath()
	{
		string wsPath = MapWorkspaceService.GetActiveWorkspacePath();
		string candidate = $"{_slug}.rtex";

		if (File.Exists(Path.Combine(wsPath, "Assets", "decals", candidate)))
		{
			return candidate;
		}

		var candidates = ScanAvailableAssets("decals", true);
		string? candidateMatch = candidates.FirstOrDefault(c => string.Equals(c, candidate, StringComparison.OrdinalIgnoreCase))
		                        ?? candidates.FirstOrDefault(c => string.Equals(Path.GetFileNameWithoutExtension(c), _slug, StringComparison.OrdinalIgnoreCase));

		return !string.IsNullOrEmpty(candidateMatch) ? candidateMatch : string.Empty;
	}


	private void SyncControlsWithValues()
	{
		_isSyncingControls = true;
		try
		{
			SyncBaseControls();
			SyncMaterialControls();
			SyncAnimationControls();
			SyncFadeControls();
			SyncPlacementControls();
		}
		finally
		{
			_isSyncingControls = false;
		}
	}

	private void SyncBaseControls()
	{
		if (_txtSlug != null) _txtSlug.Text = _slug;
		_setTexturePathValue?.Invoke(_texturePath);

		SyncSlider(_sldBrightness, _lblBrightness, _brightness, "F2");
		if (_lblBrightness != null) _lblBrightness.Text += MultiplierSuffix;

		if (_btnTint != null) _btnTint.Color = _tint;

		SyncSlider(_sldContrast, _lblContrast, _contrast, "F2");
		if (_lblContrast != null) _lblContrast.Text += MultiplierSuffix;

		SyncSlider(_sldSaturation, _lblSaturation, _saturation, "F2");
		if (_lblSaturation != null) _lblSaturation.Text += MultiplierSuffix;

		SyncSlider(_sldOpacity, _lblOpacity, _opacity, "F2");
	}

	private void SyncSlider(HSlider? slider, Label? label, float value, string format)
	{
		if (slider != null) slider.Value = value;
		if (label != null) label.Text = value.ToString(format);
	}

	private void SyncMaterialControls()
	{
		SyncSlider(_sldAlbedoMix, _lblAlbedoMix, _albedoMix, "F2");

		SyncSlider(_sldNormalStrength, _lblNormalStrength, _normalStrength, "F2");
		if (_lblNormalStrength != null) _lblNormalStrength.Text += MultiplierSuffix;

		SyncSlider(_sldRoughness, _lblRoughness, _roughness, "F2");
		SyncSlider(_sldMetallic, _lblMetallic, _metallic, "F2");

		SyncBlendModeControl();
	}

	private void SyncBlendModeControl()
	{
		if (_optBlendMode == null) return;

		_optBlendMode.Selected = _blendMode switch
		{
			"Additive" => 1,
			"Multiply" => 2,
			"Screen" => 3,
			_ => 0
		};
	}

	private void SyncAnimationControls()
	{
		SyncOpacityAnimationControls();
		SyncEmissionAnimationControls();
		SyncScaleAnimationControls();
	}

	private void SyncOpacityAnimationControls()
	{
		if (_chkAnimateOpacity != null) _chkAnimateOpacity.ButtonPressed = _animateOpacity;

		SyncSlider(_sldOpacitySpeed, _lblOpacitySpeed, _opacityPulseSpeed, "F1");
		if (_lblOpacitySpeed != null) _lblOpacitySpeed.Text += MultiplierSuffix;

		SyncSlider(_sldMinOpacity, _lblMinOpacity, _minOpacity, "F2");
		SyncSlider(_sldMaxOpacity, _lblMaxOpacity, _maxOpacity, "F2");
	}

	private void SyncEmissionAnimationControls()
	{
		if (_chkAnimateEmission != null) _chkAnimateEmission.ButtonPressed = _animateEmission;

		SyncSlider(_sldEmissionSpeed, _lblEmissionSpeed, _emissionPulseSpeed, "F1");
		if (_lblEmissionSpeed != null) _lblEmissionSpeed.Text += MultiplierSuffix;

		SyncSlider(_sldMinEmission, _lblMinEmission, _minEmission, "F1");
		SyncSlider(_sldMaxEmission, _lblMaxEmission, _maxEmission, "F1");
	}

	private void SyncScaleAnimationControls()
	{
		if (_chkAnimateScale != null) _chkAnimateScale.ButtonPressed = _animateScale;

		SyncSlider(_sldScaleSpeed, _lblScaleSpeed, _scalePulseSpeed, "F1");
		if (_lblScaleSpeed != null) _lblScaleSpeed.Text += MultiplierSuffix;

		SyncSlider(_sldMinScale, _lblMinScale, _minScaleRatio, "F2");
		if (_lblMinScale != null) _lblMinScale.Text += MultiplierSuffix;

		SyncSlider(_sldMaxScale, _lblMaxScale, _maxScaleRatio, "F2");
		if (_lblMaxScale != null) _lblMaxScale.Text += MultiplierSuffix;
	}

	private void SyncFadeControls()
	{
		if (_sldUpperFade != null)
		{
			_sldUpperFade.Value = _upperFade;
			_lblUpperFade.Text = $"{_upperFade:F2}";
		}

		if (_sldLowerFade != null)
		{
			_sldLowerFade.Value = _lowerFade;
			_lblLowerFade.Text = $"{_lowerFade:F2}";
		}
	}

	private void SyncPlacementControls()
	{
		if (_optPlacementMode != null)
		{
			_optPlacementMode.Selected = _placementMode == VfxPlacementMode.GroundProjected ? 1 : 0;
		}

		SyncSlider(_sldProjectionSize, _lblProjectionSize, _projectionSize, "F1");
		SyncSlider(_sldProjectionHeight, _lblProjectionHeight, _projectionHeight, "F1");
		SyncSlider(_sldGroundOffset, _lblGroundOffset, _groundOffset, "F2");
		SyncSlider(_sldNormalFade, _lblNormalFade, _normalFade, "F2");

		if (_chkDistanceFade != null) _chkDistanceFade.ButtonPressed = _distanceFadeEnabled;
		SyncSlider(_sldDistanceFadeBegin, _lblDistanceFadeBegin, _distanceFadeBegin, "F0");
		SyncSlider(_sldDistanceFadeEnd, _lblDistanceFadeEnd, _distanceFadeEnd, "F0");
	}


}
