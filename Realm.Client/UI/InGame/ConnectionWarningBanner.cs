using Godot;

namespace Realm.Client.UI.InGame;

public static class ConnectionWarningBanner
{
	public static Label Create()
	{
		var banner = new Label();
		banner.Name = "ConnectionWarningLabel";
		banner.Text = TranslationServer.Translate("Connection to host lost ... Reconnecting");
		banner.HorizontalAlignment = HorizontalAlignment.Center;
		banner.VerticalAlignment = VerticalAlignment.Center;
		banner.AddThemeColorOverride("font_color", new Color(0.95f, 0.2f, 0.2f));
		banner.AddThemeFontSizeOverride("font_size", 22);

		var style = UIStyle.CreateCardPlate(new Color(0.12f, 0.05f, 0.05f, 0.7f), new Color(0.8f, 0.2f, 0.2f, 0.5f), 2, 0, 20, 20, 8, 8);
		banner.AddThemeStyleboxOverride("normal", style);

		banner.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
		banner.GrowHorizontal = Control.GrowDirection.Both;
		banner.OffsetTop = 20;
		banner.OffsetLeft = -250;
		banner.OffsetRight = 250;
		banner.Visible = false;
		return banner;
	}
}
