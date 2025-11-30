using Godot;

namespace Realm.Client.UI;

public static partial class UIStyle
{
	public static void ApplyCustomLobbyStartGameButton(Button button)
	{
		button.AddThemeStyleboxOverride("normal", CreateCustomLobbyStartGameButton(false, false));
		button.AddThemeStyleboxOverride("hover", CreateCustomLobbyStartGameButton(true, false));
		button.AddThemeStyleboxOverride("pressed", CreateCustomLobbyStartGameButton(false, true));
		button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
	}

	public static void ApplyCustomLobbyBackButton(Button button)
	{
		button.AddThemeStyleboxOverride("normal", CreateCustomLobbyBackButton(false, false));
		button.AddThemeStyleboxOverride("hover", CreateCustomLobbyBackButton(true, false));
		button.AddThemeStyleboxOverride("pressed", CreateCustomLobbyBackButton(false, true));
		button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
	}

	public static void ApplyCustomLobbyRechargeButton(Button button)
	{
		button.AddThemeStyleboxOverride("normal", CreateCustomLobbyRechargeButton(false, false));
		button.AddThemeStyleboxOverride("hover", CreateCustomLobbyRechargeButton(true, false));
		button.AddThemeStyleboxOverride("pressed", CreateCustomLobbyRechargeButton(false, true));
		button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
	}

	public static void ApplyCustomLobbyDropdown(Button button)
	{
		button.AddThemeStyleboxOverride("normal", CreateDropdownStyle(false, false));
		button.AddThemeStyleboxOverride("hover", CreateDropdownStyle(true, false));
		button.AddThemeStyleboxOverride("pressed", CreateDropdownStyle(false, true));
		button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
	}

	public static void ApplyCustomLobbySearchInput(LineEdit edit)
	{
		edit.AddThemeStyleboxOverride("normal", CreateCustomLobbySearchInput(false));
		edit.AddThemeStyleboxOverride("focus", CreateCustomLobbySearchInput(true));
	}

	public static StyleBoxFlat CreateLobbyBrowserRowPlate(bool isHovered) => isHovered
		? CreateCardPlate(new Color(0.95f, 0.82f, 0.55f, 0.12f), ColorGold, 1, 0, 12, 24, 0, 0)
		: CreateCardPlate(new Color(0.12f, 0.13f, 0.16f, 0.3f), new Color(0.25f, 0.25f, 0.3f, 0.2f), 1, 0, 12, 24, 0, 0);
}
