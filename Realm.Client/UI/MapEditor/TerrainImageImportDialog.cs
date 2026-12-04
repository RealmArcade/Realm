using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Realm.Client.Services;
using Realm.Client.Services.MapGeneration;
using Realm.MapGeneration;

namespace Realm.Client.UI.MapEditor;

[GlobalClass]
public partial class TerrainImageImportDialog : FloatingDialogBase
{
	private const int PreviewIntervalMilliseconds = 150;
	private const int MaximumWorkingEdge = 320;

	private string _imagePath = string.Empty;
	private readonly MinimapImageFilterSettings _filters = new();
	private readonly List<(HSlider Slider, float InitialValue)> _sliderDefaults = new();
	private readonly List<Control> _filterControls = new();
	private readonly TerrainImageImporter _importer = new();
	private MinimapImage? _sourceImage;
	private MapStateSnapshot? _undoSnapshot;
	private TextureRect _previewTexture = null!;
	private Label _statusLabel = null!;
	private Label _imageNameLabel = null!;
	private CheckBox _autoLevelsCheck = null!;
	private bool _previewPending;
	private bool _previewScheduled;
	private bool _isGenerating;
	private ulong _previewFrame;
	private ulong _lastPreviewTicks;

	public TerrainImageImportDialog() : base()
	{
	}

	public TerrainImageImportDialog(MapEditorHUD hud, string imagePath)
		: base(hud, TranslationServer.Translate("Import Terrain From Image"), new Vector2(560, 700))
	{
		_imagePath = imagePath;
		BuildDialogUi();
		LoadSourceImage();
		_previewPending = true;
	}

	public override void OpenDialog()
	{
		base.OpenDialog();
		SetPreviewActive(true);
		SetProcess(true);
		SchedulePreview();
	}

	public override void CloseDialog()
	{
		SetPreviewActive(false);
		base.CloseDialog();
	}

	private void SetPreviewActive(bool active)
	{
		if (Hud != null && GodotObject.IsInstanceValid(Hud))
		{
			Hud.SetEditorOverlaySuppression(active);
		}
	}

	public override void _Process(double delta)
	{
		if (!IsOpen || _sourceImage == null || _isGenerating)
		{
			return;
		}

		if (_previewScheduled)
		{
			if (Engine.GetProcessFrames() < _previewFrame)
			{
				return;
			}

			_previewScheduled = false;
			RunPreview();
			return;
		}

		if (!_previewPending)
		{
			return;
		}

		if (Time.GetTicksMsec() - _lastPreviewTicks < PreviewIntervalMilliseconds)
		{
			return;
		}

		_previewPending = false;
		_previewScheduled = true;
		_previewFrame = Engine.GetProcessFrames() + 1;
		SetBusy(true);
		SetStatus(TranslationServer.Translate("Regenerating the map..."));
	}

	public override void ApplyAndClose()
	{
		_previewPending = false;
		_previewScheduled = false;
		if (_sourceImage == null)
		{
			return;
		}

		_undoSnapshot ??= MapStateSnapshot.CreateSnapshot();
		if (_undoSnapshot == null)
		{
			SetStatus(TranslationServer.Translate("The editor has no map open to import into."));
			return;
		}

		TerrainImageImportResult result;
		SetBusy(true);
		try
		{
			MinimapImage filtered = MinimapImageFilters.Apply(_sourceImage, _filters);
			result = GameContext.MapGenerationService.ImportTerrainImage(_importer, filtered, _imagePath, false);
		}
		finally
		{
			SetBusy(false);
		}

		if (!result.Success)
		{
			SetStatus(result.Message);
			return;
		}

		CommitPendingInputFocus();
		MapStateSnapshot? after = MapStateSnapshot.CreateSnapshot();
		if (after != null && _undoSnapshot != null)
		{
			EditorHistoryManager.RecordAction(new MapSnapshotAction(_undoSnapshot, after));
		}

		_undoSnapshot = null;
		string message = string.IsNullOrWhiteSpace(result.Message)
			? TranslationServer.Translate("Terrain imported from minimap image successfully!")
			: result.Message;
		GameContext.MapEditorHud?.ShowFeedback(message);
		CloseDialog();
	}

	public override void CancelAndClose()
	{
		RestoreUndoSnapshot();
		CloseDialog();
	}

	private void RestoreUndoSnapshot()
	{
		if (_undoSnapshot == null)
		{
			return;
		}

		MapStateSnapshot.Restore(_undoSnapshot, false);
		_undoSnapshot = null;
		GameContext.MapEditorHud?.ShowFeedback(TranslationServer.Translate("Image import cancelled. The map was restored."));
	}

	private void PickNewImage()
	{
		if (Hud == null || !GodotObject.IsInstanceValid(Hud))
		{
			return;
		}

		Hud.PickTerrainImage(ReplaceSourceImage);
	}

	private void ReplaceSourceImage(string imagePath)
	{
		if (!TerrainImageImporter.TryLoad(imagePath, out MinimapImage? image, out string error) || image == null)
		{
			SetStatus(error);
			return;
		}

		_imagePath = imagePath;
		_sourceImage = image.Downsample(MaximumWorkingEdge);
		ApplyButton.Disabled = false;
		_imageNameLabel.Text = Path.GetFileName(_imagePath);
		UpdatePreviewTexture(_sourceImage);
		SchedulePreview();
	}

	private void LoadSourceImage()
	{
		if (!TerrainImageImporter.TryLoad(_imagePath, out MinimapImage? image, out string error) || image == null)
		{
			_previewPending = false;
			ApplyButton.Disabled = true;
			SetStatus(error);
			return;
		}

		_sourceImage = image.Downsample(MaximumWorkingEdge);
		UpdatePreviewTexture(_sourceImage);
	}

	private void RunPreview()
	{
		_isGenerating = true;
		_lastPreviewTicks = Time.GetTicksMsec();
		try
		{
			if (_sourceImage == null)
			{
				return;
			}

			if (_undoSnapshot == null)
			{
				_undoSnapshot = MapStateSnapshot.CreateSnapshot();
				if (_undoSnapshot == null)
				{
					SetStatus(TranslationServer.Translate("The editor has no map open to import into."));
					return;
				}
			}

			MinimapImage filtered = MinimapImageFilters.Apply(_sourceImage, _filters);
			UpdatePreviewTexture(filtered);

			TerrainImageImportResult result = GameContext.MapGenerationService.PreviewTerrainImage(_importer, filtered, _imagePath);
			SetStatus(string.IsNullOrWhiteSpace(result.Message) ? TranslationServer.Translate("Preview updated.") : result.Message);
		}
		finally
		{
			_isGenerating = false;
			SetBusy(false);
		}
	}

	private void SchedulePreview()
	{
		if (_sourceImage == null)
		{
			return;
		}

		_previewPending = true;
	}

	private void SetBusy(bool busy)
	{
		foreach (Control control in _filterControls)
		{
			switch (control)
			{
				case HSlider slider:
					slider.Editable = !busy;
					slider.MouseFilter = busy ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop;
					break;
				case BaseButton button:
					button.Disabled = busy;
					break;
			}
		}

		ApplyButton.Disabled = busy;
	}

	private void UpdatePreviewTexture(MinimapImage image)
	{
		Godot.Image texture = Godot.Image.CreateFromData(image.Width, image.Height, false, Godot.Image.Format.Rgba8, image.ToRgbaBytes());
		_previewTexture.Texture = ImageTexture.CreateFromImage(texture);
	}

	private void SetStatus(string message)
	{
		_statusLabel.Text = message;
	}

	private void ResetFilters()
	{
		_filters.Reset();
		foreach ((HSlider slider, float initialValue) in _sliderDefaults)
		{
			slider.Value = initialValue;
		}

		_autoLevelsCheck.ButtonPressed = _filters.AutoLevels;
		SchedulePreview();
	}

	private void BuildDialogUi()
	{
		AddDescription(BodyContainer, TranslationServer.Translate("Filter the source image before it is classified into terrain. Every change rebuilds the map behind this dialog; Apply keeps the result and Cancel restores the map you started with."));

		var scroll = new ScrollContainer();
		scroll.Name = "FiltersScroll_ScrollContainer";
		scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
		scroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
		BodyContainer.AddChild(scroll);

		var content = new VBoxContainer();
		content.Name = "FiltersVBox_VBoxContainer";
		content.AddThemeConstantOverride("separation", 6);
		content.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		scroll.AddChild(content);

		AddSectionHeader(content, TranslationServer.Translate("Source Image"));

		var previewRow = new HBoxContainer();
		previewRow.Name = "PreviewRow_HBoxContainer";
		previewRow.AddThemeConstantOverride("separation", 10);
		previewRow.Alignment = BoxContainer.AlignmentMode.Center;
		previewRow.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		content.AddChild(previewRow);

		Button pickImageButton = AddButton(previewRow, UnicodeIcons.FOLDER_OPEN, PickNewImage, TranslationServer.Translate("Choose a different image to preview"), 14, new Vector2(34, 34));
		pickImageButton.Name = "BtnPickImage_Button";
		pickImageButton.Set("icon_max_width", 0);

		_previewTexture = new TextureRect();
		_previewTexture.Name = "PreviewTexture_TextureRect";
		_previewTexture.CustomMinimumSize = new Vector2(220, 180);
		_previewTexture.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
		_previewTexture.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
		_previewTexture.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
		previewRow.AddChild(_previewTexture);

		Button generateImageButton = UIStyle.CreateWebAiButton(AiAssetGenerationUrls.Image);
		generateImageButton.Name = "BtnGenerateAiImage_Button";
		generateImageButton.TooltipText = TranslationServer.Translate("Generate an image in your browser");
		generateImageButton.CustomMinimumSize = new Vector2(34, 34);
		previewRow.AddChild(generateImageButton);

		_imageNameLabel = AddLabel(content, Path.GetFileName(_imagePath), 11, UIStyle.ColorGoldDull);

		_statusLabel = AddDescription(content, TranslationServer.Translate("Loading the image..."));
		_statusLabel.Name = "Status_Label";

		AddSectionHeader(content, TranslationServer.Translate("Denoise"));
		AddFilterSlider(content, TranslationServer.Translate("Median Denoise"), 0f, 4f, 1f, _filters.DenoiseRadius, value =>
		{
			_filters.DenoiseRadius = (int)MathF.Round(value);
			SchedulePreview();
		}, "0");
		AddFilterSlider(content, TranslationServer.Translate("Gaussian Blur"), 0f, 8f, 0.5f, _filters.BlurRadius, value =>
		{
			_filters.BlurRadius = value;
			SchedulePreview();
		}, "0.0");

		AddSectionHeader(content, TranslationServer.Translate("Tone"));
		_autoLevelsCheck = AddCheckBox(content, TranslationServer.Translate("Auto Levels"), _filters.AutoLevels, pressed =>
		{
			_filters.AutoLevels = pressed;
			SchedulePreview();
		});
		AddFilterSlider(content, TranslationServer.Translate("Black Point"), 0f, 0.5f, 0.01f, _filters.BlackPoint, value =>
		{
			_filters.BlackPoint = value;
			SchedulePreview();
		});
		AddFilterSlider(content, TranslationServer.Translate("White Point"), 0.5f, 1f, 0.01f, _filters.WhitePoint, value =>
		{
			_filters.WhitePoint = value;
			SchedulePreview();
		});
		AddFilterSlider(content, TranslationServer.Translate("Exposure (stops)"), -2f, 2f, 0.05f, _filters.ExposureStops, value =>
		{
			_filters.ExposureStops = value;
			SchedulePreview();
		});
		AddFilterSlider(content, TranslationServer.Translate("Contrast"), 0.5f, 2f, 0.01f, _filters.Contrast, value =>
		{
			_filters.Contrast = value;
			SchedulePreview();
		});
		AddFilterSlider(content, TranslationServer.Translate("Gamma"), 0.3f, 3f, 0.01f, _filters.Gamma, value =>
		{
			_filters.Gamma = value;
			SchedulePreview();
		});

		AddSectionHeader(content, TranslationServer.Translate("Colour"));
		AddFilterSlider(content, TranslationServer.Translate("Saturation"), 0f, 3f, 0.01f, _filters.Saturation, value =>
		{
			_filters.Saturation = value;
			SchedulePreview();
		});
		AddFilterSlider(content, TranslationServer.Translate("Vibrance"), 0f, 2f, 0.01f, _filters.Vibrance, value =>
		{
			_filters.Vibrance = value;
			SchedulePreview();
		});
		AddFilterSlider(content, TranslationServer.Translate("Hue Shift"), -180f, 180f, 1f, _filters.HueShiftDegrees, value =>
		{
			_filters.HueShiftDegrees = value;
			SchedulePreview();
		}, "0");
		AddFilterSlider(content, TranslationServer.Translate("Temperature"), -1f, 1f, 0.01f, _filters.Temperature, value =>
		{
			_filters.Temperature = value;
			SchedulePreview();
		});
		AddFilterSlider(content, TranslationServer.Translate("Tint"), -1f, 1f, 0.01f, _filters.Tint, value =>
		{
			_filters.Tint = value;
			SchedulePreview();
		});

		AddSectionHeader(content, TranslationServer.Translate("Detail"));
		AddFilterSlider(content, TranslationServer.Translate("Local Contrast"), 0f, 3f, 0.01f, _filters.LocalContrast, value =>
		{
			_filters.LocalContrast = value;
			SchedulePreview();
		});
		AddFilterSlider(content, TranslationServer.Translate("Sharpen"), 0f, 3f, 0.01f, _filters.Sharpness, value =>
		{
			_filters.Sharpness = value;
			SchedulePreview();
		});
		AddFilterSlider(content, TranslationServer.Translate("Chroma Detail"), 0f, 3f, 0.01f, _filters.ChromaDetail, value =>
		{
			_filters.ChromaDetail = value;
			SchedulePreview();
		});

		AddSectionHeader(content, TranslationServer.Translate("Quantise"));
		AddFilterSlider(content, TranslationServer.Translate("Posterize Levels"), 0f, 16f, 1f, _filters.PosterizeLevels, value =>
		{
			_filters.PosterizeLevels = (int)MathF.Round(value);
			SchedulePreview();
		}, "0");

		Button resetButton = AddButton(content, UnicodeIcons.UNDO + " " + TranslationServer.Translate("Reset Filters"), ResetFilters);
		_filterControls.Add(resetButton);
	}

	private void AddFilterSlider(VBoxContainer parent, string labelText, float min, float max, float step, float initialValue, Action<float> onChanged, string format = "0.00")
	{
		(HSlider slider, _) = AddSlider(parent, labelText, min, max, step, initialValue, onChanged, format);
		_sliderDefaults.Add((slider, initialValue));
		_filterControls.Add(slider);
	}

	private CheckBox AddCheckBox(Control parent, string text, bool initialValue, Action<bool> onToggled)
	{
		var row = UIStyle.CreateRowContainer();
		var label = new Label();
		label.Text = text;
		label.CustomMinimumSize = new Vector2(110, 0);
		label.AddThemeFontSizeOverride("font_size", 11);
		row.AddChild(label);

		var check = new CheckBox();
		check.Name = "CheckBox_CheckBox";
		check.Text = string.Empty;
		check.ButtonPressed = initialValue;
		check.FocusMode = FocusModeEnum.None;
		check.Toggled += pressed => onToggled(pressed);
		row.AddChild(check);
		parent.AddChild(row);
		_filterControls.Add(check);
		return check;
	}
}
