using Godot;
using Realm.Client.Services;

namespace Realm.Client.UI.InGame;

public static class BackToEditorButton
{
	public static Button Create()
	{
		var button = new Button();
		button.Name = "BtnBackToEditor";
		button.Text = TranslationServer.Translate("Back to Editor");
		button.Set("icon_max_width", 0);
		UIStyle.ApplyButtonStyleBoxes(button);
		button.AddThemeColorOverride("font_color", UIStyle.ColorCyanGlow);
		button.AddThemeFontSizeOverride("font_size", 13);
		button.CustomMinimumSize = new Vector2(160, 40);
		button.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
		button.OffsetLeft = 20;
		button.OffsetTop = 20;
		button.Pressed += OnPressed;
		return button;
	}

	private static void OnPressed()
	{
		GameContext.UserInterface?.PlayClickSound();
		Return();
	}

	public static void Return()
	{
		GameContext.SessionState.IsTestMode = false;
		GameContext.SessionState.ReturningFromTest = true;
		if (GameContext.Lobby != null)
		{
			GameContext.Lobby.Disconnect();
		}

		GameContext.UserInterface?.TransitionTo(GameScreen.MapEditorHUD);
	}
}
