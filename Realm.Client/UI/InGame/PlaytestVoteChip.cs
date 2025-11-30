using System;
using Godot;
using Realm.Client.Services;
using Realm.Client.Utils;
using Realm.Shared.Network;
using Realm.Shared.Steam;

namespace Realm.Client.UI.InGame;

public sealed class PlaytestVoteChip
{
	private const int MinimumSecondsBeforeVote = 300;

	private readonly Control _root;
	private readonly Button _playtestedButton;
	private readonly Button _notReadyButton;
	private readonly Label _statusLabel;
	private readonly Button _copyButton;
	private readonly HBoxContainer _voteRow;

	private string _code = string.Empty;
	private bool _voted;
	private bool _lockedNoticeShown;
	private bool _shownByCommand;
	private bool _hostRequested;

	private PlaytestVoteChip()
	{
		_root = new Control { Name = "PlaytestVoteChip" };
		_root.SetAnchorsPreset(Control.LayoutPreset.TopRight);
		_root.OffsetLeft = -312;
		_root.OffsetTop = 136;
		_root.OffsetRight = -12;
		_root.OffsetBottom = 276;
		_root.MouseFilter = Control.MouseFilterEnum.Pass;
		_root.Visible = false;

		var column = new VBoxContainer { Name = "PlaytestVoteColumn" };
		column.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		column.AddThemeConstantOverride("separation", 4);
		column.Alignment = BoxContainer.AlignmentMode.Begin;
		_root.AddChild(column);

		var title = new Label { Name = "PlaytestVoteTitle_Label" };
		title.Text = TranslationServer.Translate("PLAYTESTED?");
		title.HorizontalAlignment = HorizontalAlignment.Right;
		title.AddThemeFontSizeOverride("font_size", 12);
		title.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		column.AddChild(title);

		_voteRow = new HBoxContainer { Name = "PlaytestVoteRow" };
		_voteRow.Alignment = BoxContainer.AlignmentMode.End;
		_voteRow.AddThemeConstantOverride("separation", 6);
		column.AddChild(_voteRow);

		_playtestedButton = CreateVoteButton("PlaytestedButton", UnicodeIcons.THUMBS_UP, TranslationServer.Translate("Playtested - this map is ready for other players"));
		_playtestedButton.Pressed += () => Cast(PlaytestVote.Playtested);
		_voteRow.AddChild(_playtestedButton);

		_notReadyButton = CreateVoteButton("NotReadyButton", UnicodeIcons.THUMBS_DOWN, TranslationServer.Translate("Not ready - other players would find problems"));
		_notReadyButton.Pressed += () => Cast(PlaytestVote.NotReady);
		_voteRow.AddChild(_notReadyButton);

		_statusLabel = new Label { Name = "PlaytestVoteStatus_Label" };
		_statusLabel.Text = string.Empty;
		_statusLabel.HorizontalAlignment = HorizontalAlignment.Right;
		_statusLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_statusLabel.CustomMinimumSize = new Vector2(300, 0);
		_statusLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		_statusLabel.AddThemeFontSizeOverride("font_size", 11);
		_statusLabel.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		column.AddChild(_statusLabel);

		_copyButton = new Button { Name = "PlaytestCodeCopyButton" };
		_copyButton.Text = TranslationServer.Translate("COPY CODE");
		_copyButton.Set("icon_max_width", 0);
		_copyButton.AddThemeFontSizeOverride("font_size", 11);
		UIStyle.ApplyButtonStyleBoxesClearingFocus(_copyButton);
		_copyButton.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
		_copyButton.Visible = false;
		_copyButton.Pressed += CopyCode;
		column.AddChild(_copyButton);

		ClientServerSession? session = GameContext.ServerSession;
		if (session != null)
		{
			session.PlaytestVoteAnswered += OnVoteAnswered;
			session.PlaytestVoteRecorded += OnVoteRecorded;
		}

		SetLockedState();
	}

	public Control Root => _root;

	public static PlaytestVoteChip Create() => new();

	public void ShowFromCommand()
	{
		_shownByCommand = true;
		ApplyVisibility();
	}

	public void Update(float gameElapsedSeconds, bool hostRequested)
	{
		if (_hostRequested != hostRequested)
		{
			_hostRequested = hostRequested;
			ApplyVisibility();
		}

		if (_voted) return;

		if (gameElapsedSeconds >= MinimumSecondsBeforeVote)
		{
			if (!_playtestedButton.Disabled) return;

			_playtestedButton.Disabled = false;
			_notReadyButton.Disabled = false;
			_statusLabel.Text = TranslationServer.Translate("Vote if the author should publish the map.");
			return;
		}

		SetLockedState();
	}

	public void Dispose()
	{
		ClientServerSession? session = GameContext.ServerSession;
		if (session == null) return;

		session.PlaytestVoteAnswered -= OnVoteAnswered;
		session.PlaytestVoteRecorded -= OnVoteRecorded;
	}

	private void ApplyVisibility() => _root.Visible = _shownByCommand || _hostRequested;

	private void SetLockedState()
	{
		_playtestedButton.Disabled = true;
		_notReadyButton.Disabled = true;

		if (_lockedNoticeShown) return;
		_lockedNoticeShown = true;
		_statusLabel.Text = string.Format(
			TranslationServer.Translate("Play {0} minutes of this match before voting."),
			MinimumSecondsBeforeVote / 60);
	}

	private static Button CreateVoteButton(string name, string glyph, string tooltip)
	{
		var button = new Button
		{
			Name = name,
			Text = glyph,
			TooltipText = tooltip,
			CustomMinimumSize = new Vector2(38, 30)
		};

		button.Set("icon_max_width", 0);
		button.FocusMode = Control.FocusModeEnum.None;
		if (UIStyle.FontAwesome != null) button.AddThemeFontOverride("font", UIStyle.FontAwesome);
		button.AddThemeFontSizeOverride("font_size", 13);
		button.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		button.AddThemeColorOverride("font_hover_color", UIStyle.ColorGold);
		button.AddThemeColorOverride("font_pressed_color", UIStyle.ColorGold);
		button.AddThemeColorOverride("font_disabled_color", UIStyle.ColorGoldDull);
		UIStyle.ApplyButtonStyleBoxesClearingFocus(button);
		return button;
	}

	private void Cast(PlaytestVote vote)
	{
		GameContext.UserInterface?.PlayClickSound();

		if (GameContext.ServerSession?.SendPlaytestVote(vote) != true)
		{
			_statusLabel.Text = TranslationServer.Translate("This match is no longer taking answers.");
			return;
		}

		_playtestedButton.Disabled = true;
		_notReadyButton.Disabled = true;
		_statusLabel.Text = TranslationServer.Translate("Sending your answer...");
	}

	private void OnVoteAnswered(PlaytestVoteAnswerMessage answer)
	{
		if (!answer.Accepted)
		{
			_statusLabel.Text = answer.Failure;
			_playtestedButton.Disabled = false;
			_notReadyButton.Disabled = false;
			return;
		}

		_voted = true;
		_code = answer.Code;
		_playtestedButton.Disabled = false;
		_notReadyButton.Disabled = false;
		_statusLabel.Text = string.Format(
			TranslationServer.Translate("Send this code to the map author. They need {0} votes before they can publish."),
			PlaytestGreenlightRules.TesterThreshold);
		_copyButton.Visible = true;
	}

	private void OnVoteRecorded(PlaytestVoteRecordMessage record)
	{
		if (GameContext.Lobby is not { IsHost: true } && !GameContext.SessionState.IsSinglePlayerLobbyMode) return;

		string ledgerKey = PlaytestStore.BuildMapKey(record.MapTitle, GameContext.Steam.SteamId, record.MapVersion);
		GameContext.Playtest.TryAppendCode(ledgerKey, record.MapKey, record.Code, replaceExistingAnswer: true, out string failure);
		if (failure.Length > 0) GameLog.LogError($"[Playtest] {failure}");
	}

	private void CopyCode()
	{
		if (_code.Length == 0) return;

		DisplayServer.ClipboardSet(_code);
		GameContext.UserInterface?.PlayClickSound();
		_statusLabel.Text = TranslationServer.Translate("Code copied.");
	}
}
