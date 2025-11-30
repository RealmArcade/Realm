using System;
using System.Collections.Generic;
using Godot;
using Realm.Client.Utils;

namespace Realm.Client.UI.InGame;

public partial class RichSelectButton : Button
{
	private readonly RichTextLabel _selectedLabel;
	private readonly Label _arrowLabel;
	private readonly PopupPanel _popup;
	private readonly VBoxContainer _itemsContainer;
	private readonly List<string> _items = new();
	private int _selectedIndex = -1;
	private float _maxItemWidth;

	public event Action<long>? ItemSelected;

	public RichSelectButton()
	{
		Text = string.Empty;
		FocusMode = Control.FocusModeEnum.All;

		_selectedLabel = RichTooltip.CreateContentLabel("SelectedLabel_RichTextLabel", 12, UIStyle.ColorGoldDull);
		_selectedLabel.ClipContents = true;
		_selectedLabel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		_selectedLabel.OffsetLeft = 24;
		_selectedLabel.OffsetRight = -24;
		_selectedLabel.OffsetTop = 2;
		_selectedLabel.OffsetBottom = -2;
		AddChild(_selectedLabel);

		_arrowLabel = new Label();
		_arrowLabel.Name = "Arrow_Label";
		_arrowLabel.Text = UnicodeIcons.CARET_DOWN;
		_arrowLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
		_arrowLabel.HorizontalAlignment = HorizontalAlignment.Center;
		_arrowLabel.VerticalAlignment = VerticalAlignment.Center;
		_arrowLabel.AddThemeFontSizeOverride("font_size", 10);
		_arrowLabel.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		if (UIStyle.FontAwesome != null)
		{
			_arrowLabel.AddThemeFontOverride("font", UIStyle.FontAwesome);
		}

		_arrowLabel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		_arrowLabel.OffsetLeft = -24;
		_arrowLabel.OffsetRight = -6;
		_arrowLabel.OffsetTop = 0;
		_arrowLabel.OffsetBottom = 0;
		AddChild(_arrowLabel);

		_popup = new PopupPanel();
		_popup.Name = "SelectPopup_PopupPanel";
		_popup.AddThemeStyleboxOverride("panel", UIStyle.CreateCardPlate(new Color(0.12f, 0.12f, 0.14f, 0.98f), UIStyle.ColorBronze, 1, 4, 0, 0, 0, 0));
		_popup.CloseRequested += () => _popup.Hide();
		AddChild(_popup);

		var margin = new MarginContainer();
		margin.Name = "SelectPopupMargin_MarginContainer";
		margin.AddThemeConstantOverride("margin_left", 6);
		margin.AddThemeConstantOverride("margin_right", 6);
		margin.AddThemeConstantOverride("margin_top", 6);
		margin.AddThemeConstantOverride("margin_bottom", 6);
		_popup.AddChild(margin);

		_itemsContainer = new VBoxContainer();
		_itemsContainer.Name = "SelectItems_VBoxContainer";
		_itemsContainer.AddThemeConstantOverride("separation", 2);
		margin.AddChild(_itemsContainer);

		Pressed += TogglePopup;
		MouseEntered += OnMouseEntered;
		MouseExited += OnMouseExited;
		FocusEntered += OnFocusEntered;
		FocusExited += OnFocusExited;
	}

	public void Clear()
	{
		_items.Clear();
		_selectedIndex = -1;
		HidePopup();
		ClearPopupItems();
		UpdateSelectedDisplay();
	}

	public void AddItem(string text)
	{
		_items.Add(text ?? string.Empty);
	}

	public void Select(int index)
	{
		_selectedIndex = index >= 0 && index < _items.Count ? index : -1;
		UpdateSelectedDisplay();
	}

	public void HidePopup()
	{
		if (_popup == null || !GodotObject.IsInstanceValid(_popup)) return;
		_popup.Hide();
	}

	private void TogglePopup()
	{
		if (_items.Count == 0) return;

		if (_popup.Visible)
		{
			_popup.Hide();
			return;
		}

		ShowPopup();
	}

	private void ShowPopup()
	{
		RebuildPopupItems();

		Vector2 contentSize = _itemsContainer.GetCombinedMinimumSize();
		const int padding = 12;
		Vector2 buttonScreen = GetScreenPosition();
		Vector2 buttonSize = Size;
		Vector2 viewportSize = GetViewportRect().Size;

		float desiredWidth = MathF.Max(contentSize.X, _maxItemWidth + 16f);
		int width = Math.Max((int)buttonSize.X, (int)MathF.Ceiling(desiredWidth) + padding);
		width = Math.Min(width, Math.Max(1, (int)viewportSize.X));
		int height = Math.Max(1, (int)MathF.Ceiling(contentSize.Y) + padding);

		int x = (int)buttonScreen.X;
		int y = (int)(buttonScreen.Y + buttonSize.Y + 2f);
		if (y + height > viewportSize.Y)
		{
			y = (int)(buttonScreen.Y - height - 2f);
		}

		x = Math.Clamp(x, 0, Math.Max(0, (int)viewportSize.X - width));
		y = Math.Clamp(y, 0, Math.Max(0, (int)viewportSize.Y - height));

		_popup.Popup(new Rect2I(x, y, width, height));
	}

	private void RebuildPopupItems()
	{
		ClearPopupItems();
		_maxItemWidth = 0f;

		StyleBox normalStyle = new StyleBoxEmpty();
		StyleBox hoverStyle = UIStyle.CreateCardPlate(new Color(0.24f, 0.21f, 0.15f, 0.98f), UIStyle.ColorGold, 1, 3, 0, 0, 0, 0);
		StyleBox pressedStyle = UIStyle.CreateCardPlate(new Color(0.30f, 0.25f, 0.16f, 1f), UIStyle.ColorGold, 1, 3, 0, 0, 0, 0);
		StyleBox selectedStyle = UIStyle.CreateCardPlate(new Color(0.18f, 0.15f, 0.11f, 0.95f), UIStyle.ColorGold, 1, 3, 0, 0, 0, 0);

		for (int i = 0; i < _items.Count; i++)
		{
			int index = i;
			bool selected = i == _selectedIndex;

			var button = new Button();
			button.Name = $"SelectItem{i}_Button";
			button.Text = string.Empty;
			button.CustomMinimumSize = new Vector2(0, 24);
			button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
			button.FocusMode = Control.FocusModeEnum.None;
			button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
			button.AddThemeStyleboxOverride("normal", selected ? selectedStyle : normalStyle);
			button.AddThemeStyleboxOverride("hover", hoverStyle);
			button.AddThemeStyleboxOverride("pressed", pressedStyle);
			button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
			button.Pressed += () => OnItemPressed(index);

			var content = new HBoxContainer();
			content.MouseFilter = Control.MouseFilterEnum.Ignore;
			content.AddThemeConstantOverride("separation", 0);
			button.AddChild(content);
			content.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
			content.OffsetLeft = 8;
			content.OffsetRight = -8;
			content.OffsetTop = 2;
			content.OffsetBottom = -2;

			var label = RichTooltip.CreateContentLabel("ItemLabel_RichTextLabel", 12, selected ? UIStyle.ColorGold : Colors.White);
			label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
			label.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
			label.ClipContents = true;
			content.AddChild(label);
			RichTooltip.ApplyContent(label, _items[i]);
			_maxItemWidth = MathF.Max(_maxItemWidth, label.GetCombinedMinimumSize().X);

			_itemsContainer.AddChild(button);
		}
	}

	private void ClearPopupItems()
	{
		foreach (Node child in _itemsContainer.GetChildren())
		{
			_itemsContainer.RemoveChild(child);
			child.QueueFree();
		}
	}

	private void OnItemPressed(int index)
	{
		if (index < 0 || index >= _items.Count) return;

		_popup.Hide();
		Select(index);
		ItemSelected?.Invoke(index);
	}

	private void UpdateSelectedDisplay()
	{
		string text = _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : string.Empty;
		RichTooltip.ApplyContent(_selectedLabel, text);
	}

	private void OnMouseEntered() => SetSelectedColor(UIStyle.ColorGold);

	private void OnMouseExited() => SetSelectedColor(HasFocus() ? UIStyle.ColorCyanGlow : UIStyle.ColorGoldDull);

	private void OnFocusEntered() => SetSelectedColor(UIStyle.ColorCyanGlow);

	private void OnFocusExited() => SetSelectedColor(IsHovered() ? UIStyle.ColorGold : UIStyle.ColorGoldDull);

	private void SetSelectedColor(Color color)
	{
		_selectedLabel.AddThemeColorOverride("default_color", color);
		_arrowLabel.AddThemeColorOverride("font_color", color);
	}
}
