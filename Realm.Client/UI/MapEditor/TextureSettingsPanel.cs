using System;
using Godot;
using Realm.Client.Services;
using Realm.Client.Utils;
using static Godot.Control;

namespace Realm.Client.UI.MapEditor;

public sealed record TextureSettingsHooks(
	Action<Button, string, Action, int, string> SetupOptionButton,
	Action RefreshLabels,
	Action OpenReplaceTextureDialog);

public sealed class TextureSettingsPanel
{
	private readonly TextureSettingsHooks _hooks;

	public TextureSettingsPanel(TextureSettingsHooks hooks)
	{
		_hooks = hooks;
	}

	public Label TerrainLabel { get; private set; } = null!;
	public Label CliffLabel { get; private set; } = null!;
	public CheckBox GroundApply { get; private set; } = null!;
	public CheckBox CliffApply { get; private set; } = null!;
	public HBoxContainer GroundRow { get; private set; } = null!;
	public HBoxContainer CliffRow { get; private set; } = null!;
	public ScrollContainer? SwatchesScroll { get; private set; }
	public Control? SwatchesGrid { get; private set; }
	public Button ReplaceButton { get; private set; } = null!;

	public void Build(VBoxContainer container)
	{
		TerrainLabel = container.GetNode<Label>("LblTerrainTexture");
		CliffLabel = container.GetNode<Label>("LblCliffTexture");

		BuildApplyToggles();

		LayoutTextureRows(container);

		BuildSwapButton(container);

		WrapSwatchGridInScrollContainer(container);

		ReplaceButton = new Button();
		ReplaceButton.Name = "BtnReplaceTexture";
		ReplaceButton.Set("icon_max_width", 0);
		_hooks.SetupOptionButton(ReplaceButton, $"{UnicodeIcons.UPLOAD} REPLACE TEXTURE", _hooks.OpenReplaceTextureDialog, 11,
			"Replace all instances of a texture with another texture across the map");
		container.AddChild(ReplaceButton);
	}

	private void BuildApplyToggles()
	{
		GroundApply = new CheckBox();
		GroundApply.Name = "ChkApplyGroundTexture";
		GroundApply.Text = TranslationServer.Translate("Ground (Q) [shift]");
		GroundApply.ButtonPressed = true;
		GroundApply.FocusMode = FocusModeEnum.None;
		GroundApply.AddThemeFontSizeOverride("font_size", 10);
		UIStyle.ApplyCheckboxStyle(GroundApply);

		CliffApply = new CheckBox();
		CliffApply.Name = "ChkApplyCliffTexture";
		CliffApply.Text = TranslationServer.Translate("Cliff (Q) [control]");
		CliffApply.ButtonPressed = true;
		CliffApply.FocusMode = FocusModeEnum.None;
		CliffApply.AddThemeFontSizeOverride("font_size", 10);
		UIStyle.ApplyCheckboxStyle(CliffApply);

		GroundApply.Toggled += toggled =>
		{
			if (!toggled && (CliffApply == null || !CliffApply.ButtonPressed))
			{
				CliffApply?.SetPressedNoSignal(true);
			}

			_hooks.RefreshLabels();
		};

		CliffApply.Toggled += toggled =>
		{
			if (!toggled && (GroundApply == null || !GroundApply.ButtonPressed))
			{
				GroundApply?.SetPressedNoSignal(true);
			}

			_hooks.RefreshLabels();
		};
	}

	private void LayoutTextureRows(VBoxContainer container)
	{
		GroundRow = BuildRow(container, TerrainLabel, GroundApply, "RowGroundTexture");
		CliffRow = BuildRow(container, CliffLabel, CliffApply, "RowCliffTexture");
	}

	private static HBoxContainer BuildRow(VBoxContainer container, Label label, CheckBox checkBox, string rowName)
	{
		var row = new HBoxContainer();
		row.Name = rowName;
		row.AddThemeConstantOverride("separation", 6);

		int labelIndex = label.GetIndex();
		container.RemoveChild(label);
		row.AddChild(label);
		label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		label.ClipText = true;
		label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		row.AddChild(checkBox);
		container.AddChild(row);
		container.MoveChild(row, labelIndex);
		return row;
	}

	private void BuildSwapButton(VBoxContainer container)
	{
		var btnTextureSwap = container.GetNode<Button>("BtnTextureSwap");
		_hooks.SetupOptionButton(btnTextureSwap, $"{UnicodeIcons.REFRESH} SWAP TEXTURES (GLOBAL)", () =>
		{
			if (GameContext.Host != null)
			{
				GameContext.Host.SwapTexturesExternal(GameContext.EditorService.Tools.PaintTextureIndex, GameContext.EditorService.Tools.CliffPaintTextureIndex);
			}
		}, 11, "Globally swap grass/dirt texture assignment indices (X)");
	}

	private void WrapSwatchGridInScrollContainer(VBoxContainer container)
	{
		SwatchesScroll = container.GetNodeOrNull<ScrollContainer>("ScrollSwatches");
		SwatchesGrid = container.GetNodeOrNull<Control>("ScrollSwatches/GridSwatches")
		               ?? container.GetNodeOrNull<Control>("GridSwatches");

		if (SwatchesGrid != null && SwatchesScroll == null && SwatchesGrid.GetParent() is VBoxContainer parentVBox)
		{
			int gridIndex = SwatchesGrid.GetIndex();
			parentVBox.RemoveChild(SwatchesGrid);
			SwatchesScroll = new ScrollContainer();
			SwatchesScroll.Name = "ScrollSwatches";
			SwatchesScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
			SwatchesScroll.VerticalScrollMode = ScrollContainer.ScrollMode.Auto;
			SwatchesScroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			SwatchesScroll.AddChild(SwatchesGrid);
			parentVBox.AddChild(SwatchesScroll);
			parentVBox.MoveChild(SwatchesScroll, gridIndex);
		}
	}
}
