using System;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Services;
using Realm.Client.Services.Steam;
using Realm.Client.Utils;

namespace Realm.Client.UI;

public class WorkshopMapRatingBar
{
	private readonly VBoxContainer _root;
	private readonly Button _voteUpButton;
	private readonly Button _voteDownButton;
	private readonly Label _statusLabel;
	private readonly ulong _publishedFileId;
	private bool _votedUp;
	private bool _votedDown;
	private bool _busy;

	private WorkshopMapRatingBar(ulong publishedFileId)
	{
		_publishedFileId = publishedFileId;

		_root = new VBoxContainer { Name = "WorkshopRatingBox" };
		_root.AnchorLeft = 0.5f;
		_root.AnchorTop = 1.0f;
		_root.AnchorRight = 0.5f;
		_root.AnchorBottom = 1.0f;
		_root.OffsetLeft = -470f;
		_root.OffsetTop = -200f;
		_root.OffsetRight = 470f;
		_root.OffsetBottom = -128f;
		_root.AddThemeConstantOverride("separation", 4);
		_root.Alignment = BoxContainer.AlignmentMode.Center;

		var voteRow = new HBoxContainer { Name = "WorkshopRatingRow" };
		voteRow.Alignment = BoxContainer.AlignmentMode.Center;
		voteRow.AddThemeConstantOverride("separation", 10);
		_root.AddChild(voteRow);

		var promptLabel = new Label { Name = "WorkshopRatingPrompt_Label" };
		promptLabel.Text = TranslationServer.Translate("RATE THIS MAP ON THE STEAM WORKSHOP");
		promptLabel.VerticalAlignment = VerticalAlignment.Center;
		promptLabel.AddThemeFontSizeOverride("font_size", 13);
		promptLabel.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		voteRow.AddChild(promptLabel);

		_voteUpButton = CreateVoteButton("WorkshopVoteUpButton", UnicodeIcons.THUMBS_UP, TranslationServer.Translate("Vote up on the Steam Workshop"));
		_voteUpButton.Pressed += () => OnVotePressed(true);
		voteRow.AddChild(_voteUpButton);

		_voteDownButton = CreateVoteButton("WorkshopVoteDownButton", UnicodeIcons.THUMBS_DOWN, TranslationServer.Translate("Vote down on the Steam Workshop"));
		_voteDownButton.Pressed += () => OnVotePressed(false);
		voteRow.AddChild(_voteDownButton);

		_statusLabel = new Label { Name = "WorkshopRatingStatus_Label" };
		_statusLabel.Text = string.Empty;
		_statusLabel.HorizontalAlignment = HorizontalAlignment.Center;
		_statusLabel.AddThemeFontSizeOverride("font_size", 11);
		_statusLabel.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		_root.AddChild(_statusLabel);

		UpdateButtonsEnabled();
		ApplySelectionState();
	}

	public Control Root => _root;

	public static WorkshopMapRatingBar Create(ulong publishedFileId) => new(publishedFileId);

	public async void RefreshVote()
	{
		_busy = true;
		UpdateButtonsEnabled();

		try
		{
			WorkshopUserVote? vote = await SteamWorkshopService.GetUserVoteAsync(_publishedFileId, CancellationToken.None);
			if (!GodotObject.IsInstanceValid(_root) || !_root.IsInsideTree()) return;

			if (vote is { } state)
			{
				_votedUp = state.VotedUp;
				_votedDown = state.VotedDown;
				_statusLabel.Text = _votedUp
					? TranslationServer.Translate("You voted up for this map.")
					: _votedDown
						? TranslationServer.Translate("You voted down for this map.")
						: string.Empty;
			}
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[WorkshopRating] the vote for item {_publishedFileId} could not be read: {exception.Message}");
		}

		_busy = false;
		if (!GodotObject.IsInstanceValid(_root) || !_root.IsInsideTree()) return;

		ApplySelectionState();
		UpdateButtonsEnabled();
	}

	private void OnVotePressed(bool voteUp)
	{
		GameContext.UserInterface?.PlayClickSound();
		if (_busy) return;
		if (voteUp ? _votedUp : _votedDown) return;

		_ = SubmitVoteAsync(voteUp);
	}

	private async Task SubmitVoteAsync(bool voteUp)
	{
		_busy = true;
		UpdateButtonsEnabled();

		bool saved;
		try
		{
			saved = await SteamWorkshopService.SetUserVoteAsync(_publishedFileId, voteUp, CancellationToken.None);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[WorkshopRating] the vote on item {_publishedFileId} could not be saved: {exception.Message}");
			saved = false;
		}

		_busy = false;
		if (!GodotObject.IsInstanceValid(_root) || !_root.IsInsideTree()) return;

		if (saved)
		{
			_votedUp = voteUp;
			_votedDown = !voteUp;
			_statusLabel.Text = TranslationServer.Translate("Thanks for rating this map!");
		}
		else
		{
			GameContext.UserInterface?.PlayWarningSound();
			_statusLabel.Text = TranslationServer.Translate("Steam could not save your vote. Try again later.");
		}

		ApplySelectionState();
		UpdateButtonsEnabled();
	}

	private void UpdateButtonsEnabled()
	{
		_voteUpButton.Disabled = _busy;
		_voteDownButton.Disabled = _busy;
	}

	private void ApplySelectionState()
	{
		ApplySelectionColor(_voteUpButton, _votedUp);
		ApplySelectionColor(_voteDownButton, _votedDown);
	}

	private static void ApplySelectionColor(Button button, bool selected)
	{
		button.AddThemeColorOverride("font_color", selected ? UIStyle.ColorCyanGlow : UIStyle.ColorGoldDull);
		button.AddThemeColorOverride("font_hover_color", UIStyle.ColorGold);
		button.AddThemeColorOverride("font_pressed_color", selected ? UIStyle.ColorCyanGlow : UIStyle.ColorGold);
		button.AddThemeColorOverride("font_disabled_color", selected ? UIStyle.ColorCyanGlow : UIStyle.ColorGoldDull);
	}

	private static Button CreateVoteButton(string name, string glyph, string tooltip)
	{
		var button = new Button
		{
			Name = name,
			Text = glyph,
			TooltipText = tooltip,
			CustomMinimumSize = new Vector2(46, 32),
			Disabled = true
		};

		button.Set("icon_max_width", 0);
		button.FocusMode = Control.FocusModeEnum.None;
		if (UIStyle.FontAwesome != null) button.AddThemeFontOverride("font", UIStyle.FontAwesome);
		button.AddThemeFontSizeOverride("font_size", 16);
		UIStyle.ApplyButtonStyleBoxesClearingFocus(button);
		button.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();
		return button;
	}
}
