using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.Utils;
using System;

namespace Realm.Client.UI.InGame;

public static class CommandCardButtons
{
	public static void Wire(Button move, Button stop, Button hold, Button build,
		Action<string, Color> feedback, Action enterBuildMenu)
	{
		Style(move, "res://Assets/UI/move_speed.webp", TranslationServer.Translate("[M] Move / Right-Click Ground"),
			() => GameContext.Host?.EnterCommandTargeting("move"));

		Style(stop, "res://Assets/UI/cancel_button_2.webp", TranslationServer.Translate("[S] Stop Selected Units"), () =>
		{
			feedback(TranslationServer.Translate("Command: Stop Current Action"), new Color(0.9f, 0.2f, 0.2f));
			GameContext.Host?.StopSelectedUnits();
		});

		Style(hold, "res://Assets/UI/magic_upgrade_arrow.webp",
			TranslationServer.Translate("[H] Hold Position — Unit stays put and attacks in place"), () =>
			{
				feedback(TranslationServer.Translate("Command: Hold Position"), new Color(0.9f, 0.8f, 0.1f));
				GameContext.Host?.HoldSelectedUnits();
			});

		Style(build, "res://Assets/UI/golden_hammers.webp", TranslationServer.Translate("[B] Build Structure"),
			enterBuildMenu);
	}

	public static void Style(Button btn, string iconPath, string tooltip, Action onClick)
	{
		btn.Flat = false;
		btn.Text = "";
		btn.ExpandIcon = true;
		btn.Icon = TrimmedTextureLoader.LoadTrimmedTexture(iconPath);
		string trans = TranslationServer.Translate(tooltip);
		btn.TooltipText = string.IsNullOrEmpty(trans) ? tooltip : trans;
		btn.CustomMinimumSize = new Vector2(48, 48);
		btn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		btn.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
		btn.FocusMode = Control.FocusModeEnum.None;
		UIStyle.SetupHUDButton(btn, tooltip);

		UIStyle.ApplyHudButtonStyleboxes(btn);
		ButtonPressFeedback.Attach(btn);

		btn.Pressed += () => onClick?.Invoke();
	}
}
