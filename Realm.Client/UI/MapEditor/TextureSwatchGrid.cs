using System;
using System.Collections.Generic;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.Utils;
using Realm.Shared.Services;
using Realm.Shared.Textures;
using static Godot.Control;

namespace Realm.Client.UI.MapEditor;

public sealed record SwatchGridHooks(
	Action<int, Button> SelectTerrain,
	Action<int, Button> SelectCliff,
	Func<bool> IsCliffApplyChecked,
	Func<bool> IsGroundApplyChecked,
	Func<int, Texture2D?> LoadTexture,
	Action AfterRebuild);

public sealed class TextureSwatchGrid
{
	private const int Columns = 6;
	private const int MaxVisibleBeforeScroll = 36;
	private const float RowHeight = 40f;

	private readonly SwatchGridHooks _hooks;
	private readonly Dictionary<int, Texture2D> _textureCache = new();
	private readonly List<Button> _buttons = new();

	private Control? _grid;
	private ScrollContainer? _scroll;
	private Panel? _highlightPanel;
	private Panel? _cliffHighlightPanel;
	private EditorService? _dataService;

	public TextureSwatchGrid(SwatchGridHooks hooks)
	{
		_hooks = hooks;
	}

	public bool IsDataStale => !ReferenceEquals(_dataService, GameContext.EditorService);

	public void RefreshData() => RefreshDataFromWorkspace();

	public void Attach(Control grid, ScrollContainer? scroll)
	{
		_grid = grid;
		_scroll = scroll;
	}

	public Button? GetButton(int slotIndex) =>
		slotIndex >= 0 && slotIndex < _buttons.Count ? _buttons[slotIndex] : null;

	public void InvalidateTextureCache() => _textureCache.Clear();

	public void ReleaseOrphanedHighlights()
	{
		if (GodotObject.IsInstanceValid(_highlightPanel) && _highlightPanel.GetParent() == null)
		{
			_highlightPanel.QueueFree();
		}

		if (GodotObject.IsInstanceValid(_cliffHighlightPanel) && _cliffHighlightPanel.GetParent() == null)
		{
			_cliffHighlightPanel.QueueFree();
		}
	}

	public void Setup(bool connectEvents = false)
	{
		InvalidateTextureCache();

		var slots = RefreshDataFromWorkspace();
		if (slots != null)
		{
			Rebuild(slots, connectEvents);
		}

		_hooks.AfterRebuild();
	}

	public void Highlight(Button? selectedSwatch)
	{
		_highlightPanel = MoveHighlightTo(_highlightPanel, selectedSwatch, "SwatchHighlightPanel", UIStyle.ColorCyanGlow);
	}

	public void HighlightCliff(Button? selectedSwatch)
	{
		_cliffHighlightPanel = MoveHighlightTo(_cliffHighlightPanel, selectedSwatch, "SwatchCliffHighlightPanel", new Color(0.9f, 0.45f, 0.1f));
	}

	private static Panel MoveHighlightTo(Panel? panel, Button? selectedSwatch, string name, Color borderColor)
	{
		if (!GodotObject.IsInstanceValid(panel))
		{
			panel = new Panel();
			panel.Name = name;
			panel.MouseFilter = MouseFilterEnum.Ignore;
			panel.SetAnchorsPreset(LayoutPreset.FullRect);
			panel.GrowHorizontal = GrowDirection.Both;
			panel.GrowVertical = GrowDirection.Both;

			panel.AddThemeStyleboxOverride("panel", UIStyle.CreateBorderPlate(borderColor, 3, null, 4));
		}

		if (selectedSwatch == null)
		{
			panel.Visible = false;
			return panel;
		}

		if (panel.GetParent() != selectedSwatch)
		{
			panel.GetParent()?.RemoveChild(panel);
			selectedSwatch.AddChild(panel);
		}

		panel.Visible = true;
		return panel;
	}

	private SwatchSlotInfo[]? RefreshDataFromWorkspace()
	{		_dataService = GameContext.EditorService;

		try
		{
				string wsPath = MapWorkspaceService.GetActiveWorkspacePath();
				var metadata = GameContext.MetadataService.LoadMetadata(wsPath);
				var slots = TextureSwatchSlots.ResolveSlots(metadata.Textures, wsPath);

				GameContext.EditorService.Swatches.Clear();
				GameContext.EditorService.Swatches.Populate(slots, wsPath);
				return slots;
			}
		catch (Exception ex)
		{
			GameLog.LogError($"[MapEditorHUD] Error in SetupTextureSwatches: {ex.Message}");
			return null;
		}
	}

	private void Rebuild(SwatchSlotInfo[] slots, bool connectEvents)
	{
		if (_grid == null) return;

		EnsureScrollContainerExists();
		ClearGrid();
		CreateButtons(slots, connectEvents);
	}

	private void EnsureScrollContainerExists()
	{
		if (_scroll != null || _grid == null) return;
		if (_grid.GetParent() is not VBoxContainer parentVBox) return;

		int gridIndex = _grid.GetIndex();
		parentVBox.RemoveChild(_grid);
		_scroll = new ScrollContainer();
		_scroll.Name = "ScrollSwatches";
		_scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
		_scroll.VerticalScrollMode = ScrollContainer.ScrollMode.Auto;
		_scroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_scroll.AddChild(_grid);
		parentVBox.AddChild(_scroll);
		parentVBox.MoveChild(_scroll, gridIndex);
	}

	private void ClearGrid()
	{
		if (_grid is GridContainer gridSwatchesContainer)
		{
			gridSwatchesContainer.Columns = Columns;
		}

		foreach (Node child in _grid!.GetChildren())
		{
			_grid.RemoveChild(child);
			child.QueueFree();
		}

		_buttons.Clear();
	}

	private void CreateButtons(SwatchSlotInfo[] slots, bool connectEvents)
	{
		int visibleCount = 0;
		for (int i = 0; i < TextureSwatchSlots.MaxSlots; i++)
		{
			var slot = slots[i];
			var btn = CreateButton(slot);

			if (!slot.IsFiller && !string.IsNullOrEmpty(slot.BaseName))
			{
				btn.Visible = true;
				visibleCount++;
				SetupVisuals(btn, slot.SlotIndex);
			}
			else
			{
				btn.Visible = false;
			}

			btn.GuiInput += (@event) => HandleInput(@event, slot.SlotIndex, btn);

			_buttons.Add(btn);
			_grid!.AddChild(btn);
		}

		UpdateScrollHeight(visibleCount);
	}

	private static Button CreateButton(SwatchSlotInfo slot)
	{
		var btn = new Button();
		btn.Name = $"Swatch{slot.SlotIndex + 1}";
		btn.Flat = false;
		btn.ExpandIcon = true;
		btn.FocusMode = FocusModeEnum.None;
		btn.CustomMinimumSize = new Vector2(40, 40);
		btn.Set("icon_max_width", 0);
		UIStyle.ApplyButtonStyleBoxes(btn);
		return btn;
	}

	private void SetupVisuals(Button btn, int slotIndex)
	{
		Texture2D? tex = GetTexture(slotIndex);
		if (tex != null)
		{
			var texRect = new TextureRect();
			texRect.Name = "TexRect_TextureRect";
			texRect.Texture = tex;
			texRect.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
			texRect.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;
			texRect.MouseFilter = MouseFilterEnum.Ignore;
			texRect.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
			texRect.GrowHorizontal = GrowDirection.Both;
			texRect.GrowVertical = GrowDirection.Both;
			btn.AddChild(texRect);
		}
		else
		{
			var colorBox = new ColorRect();
			colorBox.Name = "ColorBox_ColorRect";
			colorBox.Color = GameContext.EditorService.Swatches.Colors[slotIndex];
			colorBox.MouseFilter = MouseFilterEnum.Ignore;
			colorBox.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
			colorBox.GrowHorizontal = GrowDirection.Both;
			colorBox.GrowVertical = GrowDirection.Both;
			btn.AddChild(colorBox);
		}

		btn.TooltipText = $"{slotIndex}: {GameContext.EditorService.Swatches.DisplayNames[slotIndex]}";
	}

	private void HandleInput(InputEvent @event, int slotIndex, Button btn)
	{
		if (@event is not InputEventMouseButton mouseEvent || !mouseEvent.Pressed) return;

		if (mouseEvent.ButtonIndex == MouseButton.Right)
		{
			_hooks.SelectCliff(slotIndex, btn);
			return;
		}

		if (mouseEvent.ButtonIndex != MouseButton.Left) return;

		bool isShift = Input.IsKeyPressed(Godot.Key.Shift);
		bool cliffChecked = _hooks.IsCliffApplyChecked();
		bool groundChecked = _hooks.IsGroundApplyChecked();

		if (isShift || (cliffChecked && !groundChecked))
		{
			_hooks.SelectCliff(slotIndex, btn);
		}
		else
		{
			_hooks.SelectTerrain(slotIndex, btn);
		}
	}

	private void UpdateScrollHeight(int visibleCount)
	{
		if (_scroll == null) return;

		int numRows = (int)MathF.Ceiling((float)visibleCount / Columns);
		if (numRows < 1) numRows = 1;
		int maxRows = MaxVisibleBeforeScroll / Columns;
		int displayedRows = Math.Min(numRows, maxRows);

		float vSeparation = 6f;
		if (_grid is GridContainer grid && grid.HasThemeConstantOverride("v_separation"))
		{
			vSeparation = grid.GetThemeConstant("v_separation");
		}

		float targetHeight = displayedRows * RowHeight + Math.Max(0, displayedRows - 1) * vSeparation;

		_scroll.CustomMinimumSize = new Vector2(0, targetHeight);
		_scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
		_scroll.VerticalScrollMode = visibleCount > MaxVisibleBeforeScroll
			? ScrollContainer.ScrollMode.Auto
			: ScrollContainer.ScrollMode.Disabled;
	}

	private Texture2D? GetTexture(int slotIndex)
	{
		if (_textureCache.TryGetValue(slotIndex, out var cached) && cached != null && GodotObject.IsInstanceValid(cached))
		{
			return cached;
		}

		Texture2D? result = _hooks.LoadTexture(slotIndex);
		if (result != null)
		{
			_textureCache[slotIndex] = result;
		}

		return result;
	}
}
