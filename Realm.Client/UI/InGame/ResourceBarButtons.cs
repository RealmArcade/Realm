using Godot;
using Realm.Client.Services;
using System;
using System.Collections.Generic;

namespace Realm.Client.UI.InGame;

public sealed class ResourceBarButtons
{
	private readonly Button? _settings;
	private readonly Node _dialogHost;
	private readonly Func<List<InstructionsSection>> _sections;

	private InstructionsDialog? _instructionsDialog;

	public ResourceBarButtons(Button? settings, Node dialogHost, Func<List<InstructionsSection>> sections)
	{
		_settings = settings;
		_dialogHost = dialogHost;
		_sections = sections;
	}

	public Button? Instructions { get; private set; }

	public Button? PauseMatch { get; private set; }

	public Button? QuitMatch { get; private set; }

	public void Build()
	{
		if (_settings == null) return;

		SetupSettingsButton();
		SetupInstructionsButton();
		SetupPauseMatchButton();
		SetupQuitMatchButton();
	}

	public void RefreshPauseMatch()
	{
		if (PauseMatch == null || !GodotObject.IsInstanceValid(PauseMatch)) return;

		var network = GameContext.NetworkService;
		bool paused = network != null && network.IsPaused;

		PauseMatch.Text = paused ? UnicodeIcons.PLAY : UnicodeIcons.PAUSE;

		bool singlePlayer = GameContext.Host?.IsSinglePlayerMatch == true;
		PauseMatch.TooltipText = paused
			? TranslationServer.Translate("Resume Match")
			: singlePlayer
				? TranslationServer.Translate("Pause Match")
				: string.Format(TranslationServer.Translate("Pause Match - {0} pause(s) left this match"), network?.RemainingPauses ?? 0);

		PauseMatch.Disabled = !paused && !singlePlayer && network != null && network.RemainingPauses <= 0;
	}

	private void SetupSettingsButton()
	{
		if (_settings == null) return;

		_settings.ExpandIcon = true;
		_settings.Icon = UIStyle.LoadCrispIcon("res://Assets/UI/gear_icon.webp", 128);
		_settings.TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps;
		_settings.AddThemeConstantOverride("icon_max_width", 22);
		_settings.TooltipText = TranslationServer.Translate("Settings (F12)");
		UIStyle.ApplyHudButtonStyleboxes(_settings);
		_settings.AddThemeColorOverride("icon_normal_color", UIStyle.ColorGoldDull);
		_settings.AddThemeColorOverride("icon_hover_color", UIStyle.ColorGold);
		_settings.AddThemeColorOverride("icon_pressed_color", UIStyle.ColorCyanGlow);
		_settings.AddThemeColorOverride("icon_focus_color", UIStyle.ColorGoldDull);
		_settings.Pressed += () =>
		{
			GameContext.UserInterface?.PlayClickSound();
			GameContext.UserInterface?.OpenSettingsOverlay();
		};
	}

	public void SetInstructionsAvailable(bool available)
	{
		if (Instructions == null || !GodotObject.IsInstanceValid(Instructions)) return;
		Instructions.Visible = available;
	}

	public void RefreshOpenInstructions()
	{
		if (_instructionsDialog == null || !GodotObject.IsInstanceValid(_instructionsDialog) || !_instructionsDialog.Visible) return;
		_instructionsDialog.Refresh(_sections());
	}

	private void SetupInstructionsButton()
	{
		Instructions = new Button();
		Instructions.Name = "BtnInstructions";
		Instructions.Set("icon_max_width", 0);
		Instructions.Text = UnicodeIcons.HELP;
		Instructions.CustomMinimumSize = new Vector2(32, 32);
		Instructions.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
		Instructions.FocusMode = Control.FocusModeEnum.None;
		Instructions.Visible = _sections().Count > 0;
		Font instructionsIconFont = UIStyle.FontAwesome;
		if (instructionsIconFont != null)
		{
			Instructions.AddThemeFontOverride("font", instructionsIconFont);
		}

		StyleIconButton(Instructions);
		Instructions.TooltipText = TranslationServer.Translate("Instructions");
		Instructions.Pressed += OnInstructionsPressed;
		Instructions.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();

		InsertBeforeSettings(Instructions, _settings!.GetIndex());
	}

	private void OnInstructionsPressed()
	{
		GameContext.UserInterface?.PlayClickSound();

		if (_instructionsDialog != null && GodotObject.IsInstanceValid(_instructionsDialog))
		{
			_instructionsDialog.QueueFree();
		}

		_instructionsDialog = new InstructionsDialog { Name = "InstructionsDialog" };
		_dialogHost.AddChild(_instructionsDialog);
		_instructionsDialog.Open(_sections());
	}

	private void SetupPauseMatchButton()
	{
		PauseMatch = new Button();
		PauseMatch.Name = "BtnPauseMatch";
		PauseMatch.Set("icon_max_width", 0);
		PauseMatch.Text = UnicodeIcons.PAUSE;
		PauseMatch.CustomMinimumSize = new Vector2(32, 32);
		PauseMatch.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
		PauseMatch.FocusMode = Control.FocusModeEnum.None;
		Font pauseIconFont = UIStyle.FontAwesome;
		if (pauseIconFont != null)
		{
			PauseMatch.AddThemeFontOverride("font", pauseIconFont);
		}

		StyleIconButton(PauseMatch);
		PauseMatch.TooltipText = TranslationServer.Translate("Pause Match");
		PauseMatch.Pressed += OnPauseMatchButtonPressed;
		PauseMatch.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();

		InsertBeforeSettings(PauseMatch, _settings!.GetIndex());
	}

	private void OnPauseMatchButtonPressed()
	{
		GameContext.UserInterface?.PlayClickSound();

		if (GameContext.NetworkService?.IsPaused == true || GameContext.Host?.IsSinglePlayerMatch == true)
		{
			GameContext.Host?.TogglePauseRequest();
			return;
		}

		GameContext.UserInterface?.ShowConfirmationDialog(
			TranslationServer.Translate("Pause game for everyone?"),
			() => GameContext.Host?.TogglePauseRequest(),
			confirmText: TranslationServer.Translate("PAUSE"),
			cancelText: TranslationServer.Translate("CANCEL"));
	}

	private void SetupQuitMatchButton()
	{
		QuitMatch = new Button();
		QuitMatch.Name = "BtnQuitMatch";
		QuitMatch.Set("icon_max_width", 0);
		QuitMatch.Text = UnicodeIcons.SIGN_OUT;
		QuitMatch.TooltipText = TranslationServer.Translate("Quit Match");
		QuitMatch.CustomMinimumSize = new Vector2(32, 32);
		QuitMatch.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
		QuitMatch.FocusMode = Control.FocusModeEnum.None;
		Font quitIconFont = UIStyle.FontAwesome;
		if (quitIconFont != null)
		{
			QuitMatch.AddThemeFontOverride("font", quitIconFont);
		}

		StyleIconButton(QuitMatch);
		QuitMatch.Pressed += OnQuitMatchPressed;
		QuitMatch.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();

		InsertBeforeSettings(QuitMatch, _settings!.GetIndex() + 1);
	}

	private void OnQuitMatchPressed()
	{
		GameContext.UserInterface?.PlayClickSound();

		if (GameContext.SessionState.IsTestMode)
		{
			GameContext.UserInterface?.ShowConfirmationDialog(
				TranslationServer.Translate("Are you sure you want to quit the current match and return to the map editor?"),
				BackToEditorButton.Return,
				confirmText: TranslationServer.Translate("QUIT"),
				cancelText: TranslationServer.Translate("CANCEL"));
			return;
		}

		if (GameContext.Lobby is { HoldsLobby: true })
		{
			GameContext.UserInterface?.ShowConfirmationDialog(
				TranslationServer.Translate("Are you sure you want to quit the current match?"),
				QuitMatchToResults,
				confirmText: TranslationServer.Translate("QUIT"),
				cancelText: TranslationServer.Translate("CANCEL"));
			return;
		}

		GameContext.UserInterface?.ShowConfirmationDialog(
			TranslationServer.Translate("Are you sure you want to quit the current match and return to the main menu?"),
			QuitMatchToMainMenu,
			confirmText: TranslationServer.Translate("QUIT"),
			cancelText: TranslationServer.Translate("CANCEL"));
	}

	private static void QuitMatchToResults()
	{
		GameContext.SimulationService?.TriggerDefeatDomain();
		GameContext.UserInterface?.TransitionTo(GameScreen.GameOver, false);
	}

	private static void QuitMatchToMainMenu()
	{
		GameContext.SessionState.IsTestMode = false;
		GameContext.Lobby?.Disconnect();
		GameContext.UserInterface?.TransitionTo(GameScreen.MainMenu);
	}

	private static void StyleIconButton(Button button)
	{
		button.AddThemeFontSizeOverride("font_size", 16);
		button.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		button.AddThemeColorOverride("font_hover_color", UIStyle.ColorGold);
		button.AddThemeColorOverride("font_pressed_color", UIStyle.ColorCyanGlow);
		button.AddThemeColorOverride("font_focus_color", UIStyle.ColorGoldDull);
		UIStyle.ApplyHudButtonStyleboxes(button);
	}

	private void InsertBeforeSettings(Control button, int index)
	{
		Node resourceRow = _settings!.GetParent();
		resourceRow.AddChild(button);
		resourceRow.MoveChild(button, index);
	}
}
