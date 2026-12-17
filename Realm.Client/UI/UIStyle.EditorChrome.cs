using Godot;

namespace Realm.Client.UI;

public static partial class UIStyle
{
	public static StyleBoxFlat CreateEditorAccordionHeader()
	{
		var style = new StyleBoxFlat();
		style.BgColor = new Color(0.18f, 0.16f, 0.14f, 0.95f);
		style.BorderColor = new Color(0.40f, 0.34f, 0.24f, 0.9f);
		style.SetBorderWidthAll(1);
		style.CornerRadiusTopLeft = 4;
		style.CornerRadiusTopRight = 4;
		style.CornerRadiusBottomLeft = 2;
		style.CornerRadiusBottomRight = 2;
		style.ContentMarginLeft = 10;
		style.ContentMarginRight = 10;
		return style;
	}

	public static StyleBoxFlat CreateEditorIconButtonNormal()
	{
		var style = new StyleBoxFlat();
		style.BgColor = new Color(0.16f, 0.15f, 0.13f, 0.85f);
		style.BorderColor = new Color(0.38f, 0.32f, 0.24f, 0.7f);
		style.SetBorderWidthAll(1);
		style.SetCornerRadiusAll(4);
		return style;
	}

	public static StyleBoxFlat CreateEditorIconButtonHover()
	{
		var style = new StyleBoxFlat();
		style.BgColor = new Color(0.28f, 0.25f, 0.19f, 0.95f);
		style.BorderColor = ColorGold;
		style.SetBorderWidthAll(1);
		style.SetCornerRadiusAll(4);
		return style;
	}

	public static StyleBoxFlat CreateEditorIconButtonPressed()
	{
		var style = new StyleBoxFlat();
		style.BgColor = new Color(0.35f, 0.30f, 0.22f, 0.98f);
		style.BorderColor = ColorGold;
		style.SetBorderWidthAll(1);
		return style;
	}

	public static StyleBoxFlat CreateEditorCardHeaderPlate() =>
		CreateCardPlate(new Color(0.12f, 0.11f, 0.10f, 0.94f), new Color(0.38f, 0.32f, 0.22f, 0.85f), 1, 5, 8, 8, 6, 8);

	public static StyleBoxFlat CreateEditorCardBodyPlate()
	{
		var style = CreateCardPlate(new Color(0.10f, 0.09f, 0.08f, 0.95f), new Color(0.38f, 0.32f, 0.22f, 0.85f), 1, 0, 6, 6, 6, 8);
		style.BorderWidthTop = 0;
		style.CornerRadiusBottomLeft = 4;
		style.CornerRadiusBottomRight = 4;
		return style;
	}

	public static StyleBoxFlat CreateEditorSubPanel()
	{
		var style = new StyleBoxFlat();
		style.BgColor = new Color(0.13f, 0.12f, 0.10f, 0.7f);
		style.BorderColor = new Color(0.32f, 0.27f, 0.20f, 0.6f);
		style.SetBorderWidthAll(1);
		style.SetCornerRadiusAll(4);
		style.ContentMarginLeft = 10;
		style.ContentMarginRight = 14;
		style.ContentMarginTop = 6;
		style.ContentMarginBottom = 6;
		return style;
	}

	public static StyleBoxFlat CreateEditorValueBadge()
	{
		var style = new StyleBoxFlat();
		style.BgColor = new Color(0.18f, 0.16f, 0.13f, 0.95f);
		style.BorderColor = ColorGold;
		style.SetBorderWidthAll(1);
		style.SetCornerRadiusAll(3);
		style.ContentMarginLeft = 6;
		style.ContentMarginRight = 6;
		style.ContentMarginTop = 2;
		style.ContentMarginBottom = 2;
		return style;
	}

	public static StyleBoxFlat CreateEditorToolButtonPlate(Color bgColor, Color borderColor, int contentMargin)
	{
		var style = new StyleBoxFlat();
		style.BgColor = bgColor;
		style.BorderColor = borderColor;
		style.SetBorderWidthAll(2);
		style.SetCornerRadiusAll(6);

		if (contentMargin >= 0)
		{
			style.ContentMarginLeft = contentMargin;
			style.ContentMarginRight = contentMargin;
			style.ContentMarginTop = contentMargin;
			style.ContentMarginBottom = contentMargin;
		}

		return style;
	}

	public static void ApplyEditorSuggestionRow(Button row)
	{
		row.AddThemeStyleboxOverride("normal", CreateCardPlate(new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 3, 5, 5, 1, 1));
		row.AddThemeStyleboxOverride("hover", CreateEditorSuggestionRowHover());
		row.AddThemeStyleboxOverride("pressed", CreateEditorSuggestionRowHover());
		row.AddThemeStyleboxOverride("disabled", CreateCardPlate(new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 3, 5, 5, 1, 1));
		row.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
	}

	private static StyleBoxFlat CreateEditorSuggestionRowHover()
	{
		return CreateCardPlate(new Color(0.16f, 0.18f, 0.22f, 0.95f), ColorGold, 1, 3, 5, 5, 1, 1);
	}

	public static StyleBoxFlat CreateEditorPaletteCategoryActive()
	{
		var style = new StyleBoxFlat();
		style.BgColor = new Color(0.15f, 0.45f, 0.7f, 0.8f);
		style.BorderColor = ColorCyanGlow;
		style.SetBorderWidthAll(2);
		style.SetCornerRadiusAll(4);
		return style;
	}

	public static StyleBoxFlat CreateEditorPopupPanel(int contentMargin = -1)
	{
		var style = new StyleBoxFlat();
		style.BgColor = new Color(0.14f, 0.13f, 0.11f, 0.98f);
		style.BorderColor = ColorGold;
		style.SetBorderWidthAll(1);
		style.SetCornerRadiusAll(4);

		if (contentMargin >= 0)
		{
			style.SetContentMarginAll(contentMargin);
		}
		else
		{
			style.ContentMarginLeft = 8;
			style.ContentMarginRight = 8;
			style.ContentMarginTop = 6;
			style.ContentMarginBottom = 6;
		}

		return style;
	}

	public static StyleBoxFlat CreateEditorRowButtonNormal()
	{
		var style = new StyleBoxFlat();
		style.BgColor = new Color(0.14f, 0.13f, 0.11f, 0.4f);
		style.BorderColor = new Color(0.24f, 0.21f, 0.17f, 0.5f);
		style.BorderWidthBottom = 1;
		style.ContentMarginLeft = 10;
		style.ContentMarginRight = 10;
		return style;
	}

	public static StyleBoxFlat CreateEditorRowButtonHover()
	{
		var style = new StyleBoxFlat();
		style.BgColor = new Color(0.25f, 0.22f, 0.18f, 0.9f);
		style.BorderColor = ColorGold;
		style.BorderWidthBottom = 1;
		style.ContentMarginLeft = 10;
		style.ContentMarginRight = 10;
		return style;
	}

	public static StyleBoxFlat CreateEditorRowButtonPressed()
	{
		var style = new StyleBoxFlat();
		style.BgColor = new Color(0.30f, 0.26f, 0.20f, 0.95f);
		style.BorderColor = ColorGold;
		style.SetBorderWidthAll(1);
		style.ContentMarginLeft = 10;
		style.ContentMarginRight = 10;
		return style;
	}

	public static StyleBoxFlat CreateEditorRowPlate(Color bgColor, Color borderColor)
	{
		var style = new StyleBoxFlat();
		style.BgColor = bgColor;
		style.BorderColor = borderColor;
		style.SetBorderWidthAll(1);
		style.SetCornerRadiusAll(4);
		style.ContentMarginLeft = 8;
		style.ContentMarginRight = 8;
		style.ContentMarginTop = 4;
		style.ContentMarginBottom = 4;
		return style;
	}
}
