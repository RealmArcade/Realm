using Godot;
using Realm.Client.Utils;
using static Godot.Control;

namespace Realm.Client.UI.MapEditor;

public static class MapEditorChromeTheme
{
	private const float ScrollSideMargin = 10f;
	private const float DefaultScrollbarWidth = 14f;
	private const float MaximumViewportFraction = 0.5f;

	public static void SidebarColumns(Node owner, Panel? leftPanel, Panel? rightPanel)
	{
		ClearPlate(leftPanel);
		ClearPlate(rightPanel);

		IgnoreMouse(leftPanel);
		IgnoreMouse(rightPanel);

		MakeScrollable(owner.GetNodeOrNull<ScrollContainer>("LeftSlidePanel/LeftScroll"));
		MakeScrollable(owner.GetNodeOrNull<ScrollContainer>("RightSlidePanel/RightScroll"));

		var leftVBox = owner.GetNodeOrNull<VBoxContainer>("LeftSlidePanel/LeftScroll/LeftVBox");
		if (leftVBox != null)
		{
			leftVBox.MouseFilter = MouseFilterEnum.Ignore;
			leftVBox.AddThemeConstantOverride("separation", 14);
		}

		var rightVBox = owner.GetNodeOrNull<VBoxContainer>("RightSlidePanel/RightScroll/AccordionContainer");
		if (rightVBox != null)
		{
			rightVBox.MouseFilter = MouseFilterEnum.Ignore;
			rightVBox.AddThemeConstantOverride("separation", 14);
		}
	}

	private static void IgnoreMouse(Control? control)
	{
		if (control != null) control.MouseFilter = MouseFilterEnum.Ignore;
	}

	private static void MakeScrollable(ScrollContainer? scroller)
	{
		if (scroller == null) return;

		scroller.HorizontalScrollMode = ScrollContainer.ScrollMode.Auto;
		scroller.VerticalScrollMode = ScrollContainer.ScrollMode.Auto;
	}

	public static float MeasureColumnWidth(Control? column, ScrollContainer? scroller, float minimumWidth, float viewportWidth)
	{
		if (column == null) return minimumWidth;

		float scrollbarWidth = scroller?.GetVScrollBar()?.GetCombinedMinimumSize().X ?? 0f;
		if (scrollbarWidth < 1f) scrollbarWidth = DefaultScrollbarWidth;

		float width = Mathf.Max(minimumWidth, column.GetCombinedMinimumSize().X + ScrollSideMargin * 2f + scrollbarWidth);
		float maximumWidth = viewportWidth * MaximumViewportFraction;

		return maximumWidth > minimumWidth ? Mathf.Min(width, maximumWidth) : width;
	}

	public static void ApplyColumnWidth(Panel? panel, bool anchoredRight, bool expanded, float width)
	{
		if (panel == null) return;

		panel.CustomMinimumSize = expanded ? new Vector2(width, 0f) : Vector2.Zero;
		if (!expanded) return;

		if (anchoredRight)
		{
			panel.OffsetLeft = -width;
			panel.OffsetRight = 0f;
			return;
		}

		panel.OffsetLeft = 0f;
		panel.OffsetRight = width;
	}

	private static void ClearPlate(Panel? panel)
	{
		if (panel != null) panel.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
	}

	public static void TopBar(Node owner, PanelContainer? topBar, Control? measurementPanel)
	{
		var titleLbl = topBar?.GetNodeOrNull<Label>("HBox/TitleLabel") ?? owner.GetNodeOrNull<Label>("BottomCenterBar/TopBar/HBox/TitleLabel");
		if (titleLbl != null) titleLbl.Visible = false;

		StyleBox barStyle = CreateTopBarStylebox();

		if (topBar != null)
		{
			topBar.AddThemeStyleboxOverride("panel", barStyle);
		}

		if (measurementPanel != null)
		{
			measurementPanel.AddThemeStyleboxOverride("panel", barStyle);
		}

		var hBox = topBar?.GetNodeOrNull<HBoxContainer>("HBox") ?? owner.GetNodeOrNull<HBoxContainer>("BottomCenterBar/TopBar/HBox");
		if (hBox != null)
		{
			hBox.Alignment = BoxContainer.AlignmentMode.Center;
		}
	}

	private static StyleBox CreateTopBarStylebox()
	{
		var posTexture = TrimmedTextureLoader.LoadTrimmedTexture("res://Assets/UI/map_editor_pos.webp");
		if (posTexture != null)
		{
			var posStyle = new StyleBoxTexture();
			posStyle.Texture = posTexture;
			posStyle.TextureMarginLeft = 0;
			posStyle.TextureMarginRight = 0;
			posStyle.TextureMarginTop = 0;
			posStyle.TextureMarginBottom = 0;
			posStyle.ContentMarginLeft = 16;
			posStyle.ContentMarginRight = 16;
			posStyle.ContentMarginTop = 6;
			posStyle.ContentMarginBottom = 6;
			return posStyle;
		}

		return UIStyle.CreateCardPlate(new Color(0.12f, 0.14f, 0.18f, 0.75f), UIStyle.ColorGold, 1, 6, 16, 16, 6, 6);
	}

	public static void StatusLabels(Label? status, Label? measurement, Label? feedback, Font? font)
	{
		ApplyReadoutStyle(status, font);
		ApplyReadoutStyle(measurement, font);

		if (feedback != null) UIStyle.ApplyTitle(feedback, "", 24);
	}

	private static void ApplyReadoutStyle(Label? label, Font? font)
	{
		if (label == null) return;

		label.HorizontalAlignment = HorizontalAlignment.Left;
		label.VerticalAlignment = VerticalAlignment.Center;
		label.AddThemeFontSizeOverride("font_size", 13);
		label.AddThemeColorOverride("font_color", UIStyle.ColorGold);

		if (font != null)
		{
			label.AddThemeFontOverride("font", font);
		}
	}
}
