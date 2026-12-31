using System;
using Godot;
using Realm.Client.Services;
using Realm.Client.Utils;

namespace Realm.Client.UI.MapEditor;

public sealed record PasteSettingsHooks(
	Node Owner,
	Action<Button, string, Action?, int, string> SetupOptionButton,
	Action<OptionButton, string> SetupMirrorDropdown,
	Action CycleReflection,
	Action CycleAnchor,
	Action<bool> BrushShapeBroadcast,
	Action<string> Feedback,
	Action<bool> SetSliderDragging);

public sealed class PasteSettingsPanel
{
	private const string ContainerPath =
		"RightSlidePanel/RightScroll/AccordionContainer/ToolSettingsAccordion/ContentToolSettings/ContainerPaste";

	public VBoxContainer Container { get; private set; } = null!;
	public Label RotationLabel { get; private set; } = null!;
	public HSlider RotationSlider { get; private set; } = null!;
	public Button ClipboardBrushShape { get; private set; } = null!;
	public OptionButton ClipboardMirrorMode { get; private set; } = null!;
	public Button PasteReflection { get; private set; } = null!;
	public Button PasteAnchor { get; private set; } = null!;
	public Label Telemetry { get; private set; } = null!;
	private CheckBox PasteHeightsCheck { get; set; } = null!;
	private CheckBox PasteWaterCheck { get; set; } = null!;
	private CheckBox PasteTexturesCheck { get; set; } = null!;
	private CheckBox PasteEntitiesCheck { get; set; } = null!;
	private CheckBox PastePathingCheck { get; set; } = null!;

	public void SetLayerToggles(bool heights, bool water, bool textures, bool entities, bool pathing)
	{
		PasteHeightsCheck?.SetPressedNoSignal(heights);
		PasteWaterCheck?.SetPressedNoSignal(water);
		PasteTexturesCheck?.SetPressedNoSignal(textures);
		PasteEntitiesCheck?.SetPressedNoSignal(entities);
		PastePathingCheck?.SetPressedNoSignal(pathing);
	}

	public void Build(PasteSettingsHooks hooks)
	{
		BuildLayerToggles(hooks);
		BuildRotationAndClipboardControls(hooks);
		AssembleOptionsBox();
	}

	private void BuildLayerToggles(PasteSettingsHooks hooks)
	{
		Container = hooks.Owner.GetNode<VBoxContainer>(ContainerPath);
		var chkPasteHeights = hooks.Owner.GetNode<CheckBox>(ContainerPath + "/PasteOptionsBox/ChkPasteHeights");
		PasteHeightsCheck = chkPasteHeights;
		chkPasteHeights.Text = TranslationServer.Translate("HeightMap");
		chkPasteHeights.ButtonPressed = true;
		var chkPasteWater = hooks.Owner.GetNode<CheckBox>(ContainerPath + "/PasteOptionsBox/ChkPasteWater");
		PasteWaterCheck = chkPasteWater;
		chkPasteWater.Text = TranslationServer.Translate("Water");
		chkPasteWater.ButtonPressed = true;
		var chkPasteTextures = hooks.Owner.GetNode<CheckBox>(ContainerPath + "/PasteOptionsBox/ChkPasteTextures");
		PasteTexturesCheck = chkPasteTextures;
		chkPasteTextures.Text = TranslationServer.Translate("Textures");
		chkPasteTextures.ButtonPressed = true;
		var chkPasteEntities = hooks.Owner.GetNode<CheckBox>(ContainerPath + "/PasteOptionsBox/ChkPasteEntities");
		PasteEntitiesCheck = chkPasteEntities;
		chkPasteEntities.Text = TranslationServer.Translate("Objects");
		chkPasteEntities.ButtonPressed = true;
		var chkPastePathing = hooks.Owner.GetNode<CheckBox>(ContainerPath + "/PasteOptionsBox/ChkPastePathing");
		PastePathingCheck = chkPastePathing;
		chkPastePathing.Text = TranslationServer.Translate("Pathing");
		chkPastePathing.ButtonPressed = true;

		chkPasteTextures.Toggled += (toggled) =>
		{
			if (GameContext.Host != null) GameContext.EditorService.Tools.PasteTextures = toggled;
		};
		chkPasteHeights.Toggled += (toggled) =>
		{
			if (GameContext.Host != null) GameContext.EditorService.Tools.PasteHeights = toggled;
		};
		chkPasteEntities.Toggled += (toggled) =>
		{
			if (GameContext.Host != null) GameContext.EditorService.Tools.PasteEntities = toggled;
		};
		chkPasteWater.Toggled += (toggled) =>
		{
			if (GameContext.Host != null) GameContext.EditorService.Tools.PasteWater = toggled;
		};
		chkPastePathing.Toggled += (toggled) =>
		{
			if (GameContext.Host != null) GameContext.Host.PasteOptionPathing = toggled;
		};
	}

	private void BuildRotationAndClipboardControls(PasteSettingsHooks hooks)
	{
		RotationLabel = hooks.Owner.GetNode<Label>(ContainerPath + "/PasteOptionsBox/PasteRotationBox/Header/LblPasteRotationValue");
		RotationSlider = hooks.Owner.GetNode<HSlider>(ContainerPath + "/PasteOptionsBox/PasteRotationBox/SldPasteRotation");
		RotationSlider.ValueChanged += (val) =>
		{
			float fVal = (float)val;
			RotationLabel.Text = fVal.ToString("F0") + "°";
			if (GameContext.Host != null)
			{
				GameContext.EditorService.Tools.PasteRotation = fVal;
			}
		};
		RotationSlider.DragStarted += () => hooks.SetSliderDragging(true);
		RotationSlider.DragEnded += (valueChanged) => hooks.SetSliderDragging(false);

		ClipboardBrushShape = new Button();
		ClipboardBrushShape.Name = "BtnClipboardBrushShape";
		ClipboardBrushShape.Set("icon_max_width", 0);
		hooks.SetupOptionButton(ClipboardBrushShape, GameContext.Host != null && !GameContext.Host.EditorBrushIsSquare ? $"{UnicodeIcons.CIRCLE} BRUSH: CIRCLE" : $"{UnicodeIcons.SQUARE} BRUSH: SQUARE", () =>
		{
			if (GameContext.Host != null)
			{
				GameContext.Host.EditorBrushIsSquare = !GameContext.Host.EditorBrushIsSquare;
				hooks.BrushShapeBroadcast(GameContext.Host.EditorBrushIsSquare);
				hooks.Feedback(GameContext.Host.EditorBrushIsSquare ? TranslationServer.Translate("Brush Shape: SQUARE") : TranslationServer.Translate("Brush Shape: CIRCLE"));
			}
		}, 10, "Toggle square / circular selection and clipboard brush shape");

		ClipboardMirrorMode = new OptionButton();
		ClipboardMirrorMode.Name = "OptClipboardMirrorMode";
		ClipboardMirrorMode.Set("icon_max_width", 0);
		hooks.SetupMirrorDropdown(ClipboardMirrorMode, "Select terrain, clipboard and object mirroring symmetry mode");

		PasteReflection = new Button();
		PasteReflection.Name = "BtnPasteReflection";
		PasteReflection.Set("icon_max_width", 0);
		hooks.SetupOptionButton(PasteReflection, $"{UnicodeIcons.ARROWS_H} REFLECT: NONE", hooks.CycleReflection, 11, "Cycle reflection mode for paste operation (None, Horizontal, Vertical)");

		PasteAnchor = new Button();
		PasteAnchor.Name = "BtnPasteAnchor";
		PasteAnchor.Set("icon_max_width", 0);
		hooks.SetupOptionButton(PasteAnchor, $"{UnicodeIcons.MOUSE_POINTER} ANCHOR: CENTER", hooks.CycleAnchor, 11, "Cycle pivot / anchor tile used to align pasted selection (Center, Corners)");
	}

	private void AssembleOptionsBox()
	{
		Telemetry = new Label();
		Telemetry.Name = "LblPasteTelemetry";
		Telemetry.AddThemeFontSizeOverride("font_size", 10);
		Telemetry.AddThemeColorOverride("font_color", new Color(0.3f, 0.85f, 1.0f));
		Telemetry.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		Telemetry.CustomMinimumSize = new Vector2(200, 0);
		Telemetry.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		Telemetry.Text = "";

		var pasteOptionsBox = Container.GetNodeOrNull<VBoxContainer>("PasteOptionsBox");
		if (pasteOptionsBox != null)
		{
			var shapeMirrorGrid = new GridContainer();
			shapeMirrorGrid.Name = "ClipboardShapeMirrorGrid";
			shapeMirrorGrid.Columns = 2;
			shapeMirrorGrid.AddThemeConstantOverride("h_separation", 6);
			shapeMirrorGrid.AddThemeConstantOverride("v_separation", 4);
			shapeMirrorGrid.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
			shapeMirrorGrid.AddChild(ClipboardBrushShape);
			shapeMirrorGrid.AddChild(ClipboardMirrorMode);
			pasteOptionsBox.AddChild(shapeMirrorGrid);

			pasteOptionsBox.AddChild(PasteReflection);
			pasteOptionsBox.AddChild(PasteAnchor);
			pasteOptionsBox.AddChild(Telemetry);
		}
	}

	public void StyleOptions()
	{
		if (Container != null)
		{
			MapEditorStyle.SubContainer(Container, "Paste Options");
			MapEditorStyle.ValueBadge(RotationLabel);

			if (ClipboardBrushShape != null)
			{
				ClipboardBrushShape.CustomMinimumSize = new Vector2(0, 30);
				ClipboardBrushShape.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
				ClipboardBrushShape.AddThemeFontSizeOverride("font_size", 10);
			}

			if (ClipboardMirrorMode != null)
			{
				ClipboardMirrorMode.CustomMinimumSize = new Vector2(0, 30);
				ClipboardMirrorMode.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
				ClipboardMirrorMode.AddThemeFontSizeOverride("font_size", 10);
			}

			if (PasteReflection != null)
			{
				PasteReflection.CustomMinimumSize = new Vector2(0, 30);
				PasteReflection.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
			}

			if (PasteAnchor != null)
			{
				PasteAnchor.CustomMinimumSize = new Vector2(0, 30);
				PasteAnchor.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
			}
		}
	}
}
