using System;
using System.Collections.Generic;
using System.Text;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.Utils;

namespace Realm.Client.UI;

[GlobalClass]
public partial class VoiceCallPanel : PanelContainer
{
	private const float RefreshInterval = 0.25f;

	private const float FriendsRefreshInterval = 5.0f;

	private SteamVoiceCallService Service => GameContext.VoiceCalls;

	private HBoxContainer _headerRow = null!;
	private Label _headerIcon = null!;
	private Button _headerButton = null!;
	private VBoxContainer _body = null!;
	private Label _unavailableLabel = null!;
	private VBoxContainer _incomingBox = null!;
	private Label _incomingLabel = null!;
	private VBoxContainer _activeBox = null!;
	private Label _statusLabel = null!;
	private VBoxContainer _participantsBox = null!;
	private HBoxContainer _callButtonsRow = null!;
	private Button _muteButton = null!;
	private Button _endButton = null!;
	private Label _friendsTitle = null!;
	private ScrollContainer _friendsScroll = null!;
	private VBoxContainer _friendsContainer = null!;
	private Label _emptyFriendsLabel = null!;

	private bool _expanded;
	private float _refreshAccumulator = RefreshInterval;
	private float _friendsRefreshAccumulator = FriendsRefreshInterval;
	private string _participantsSignature = string.Empty;
	private string _lastIncomingCallId = string.Empty;
	private IReadOnlyList<SteamFriend> _friends = Array.Empty<SteamFriend>();

	public static VoiceCallPanel Create(Control parent, float topOffset, float rightOffset = 12f, bool anchored = true)
	{
		var panel = new VoiceCallPanel
		{
			Name = "VoiceCallPanel"
		};
		panel.Build(topOffset, rightOffset, anchored);
		parent.AddChild(panel);
		return panel;
	}

	public override void _Ready()
	{
		if (!Service.IsAvailable) return;
		RefreshState();
		RefreshFriends(force: true);
	}

	private void Build(float topOffset, float rightOffset, bool anchored)
	{
		if (anchored)
		{
			AnchorLeft = 1.0f;
			AnchorRight = 1.0f;
			AnchorTop = 0.0f;
			AnchorBottom = 0.0f;
			OffsetLeft = -(rightOffset + 272.0f);
			OffsetRight = -rightOffset;
			OffsetTop = topOffset;
			OffsetBottom = topOffset;
			GrowHorizontal = GrowDirection.Begin;
			GrowVertical = GrowDirection.End;
		}
		else
		{
			SizeFlagsHorizontal = SizeFlags.ExpandFill;
		}

		ZIndex = 500;
		MouseFilter = MouseFilterEnum.Stop;
		AddThemeStyleboxOverride("panel", UIStyle.CreateCardPlate(new Color(0.10f, 0.11f, 0.14f, 0.92f), new Color(0.55f, 0.45f, 0.28f, 0.95f), 1, 6, 10, 10, 8, 8));

		var root = new VBoxContainer { Name = "VoiceCallRoot" };
		root.AddThemeConstantOverride("separation", 6);
		AddChild(root);

		_headerRow = new HBoxContainer { Name = "VoiceCallHeaderRow" };
		_headerRow.AddThemeConstantOverride("separation", 6);
		root.AddChild(_headerRow);

		_headerIcon = new Label
		{
			Name = "VoiceCallHeaderIcon",
			Text = UnicodeIcons.PHONE,
			MouseFilter = MouseFilterEnum.Ignore,
			VerticalAlignment = VerticalAlignment.Center
		};
		if (UIStyle.FontAwesome != null) _headerIcon.AddThemeFontOverride("font", UIStyle.FontAwesome);
		_headerIcon.AddThemeFontSizeOverride("font_size", 12);
		_headerIcon.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		_headerRow.AddChild(_headerIcon);

		_headerButton = new Button
		{
			Name = "VoiceCallToggleButton",
			Flat = true,
			Alignment = HorizontalAlignment.Left,
			FocusMode = FocusModeEnum.None,
			SizeFlagsHorizontal = SizeFlags.ExpandFill
		};
		_headerButton.Set("icon_max_width", 0);
		_headerButton.AddThemeFontSizeOverride("font_size", 12);
		_headerButton.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		_headerButton.AddThemeColorOverride("font_hover_color", new Color(1f, 0.95f, 0.8f));
		_headerButton.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
		LocalizedText.Bind(_headerButton, RenderHeaderText);
		_headerButton.Pressed += ToggleExpanded;
		_headerRow.AddChild(_headerButton);

		_body = new VBoxContainer { Name = "VoiceCallBody", Visible = false };
		_body.AddThemeConstantOverride("separation", 6);
		root.AddChild(_body);

		_unavailableLabel = new Label
		{
			Name = "VoiceCallUnavailableLabel",
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			CustomMinimumSize = new Vector2(240, 0),
			SizeFlagsHorizontal = SizeFlags.ExpandFill
		};
		_unavailableLabel.AddThemeFontSizeOverride("font_size", 11);
		_unavailableLabel.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		_body.AddChild(_unavailableLabel);

		_incomingBox = new VBoxContainer { Name = "VoiceCallIncomingBox", Visible = false };
		_incomingBox.AddThemeConstantOverride("separation", 4);
		_body.AddChild(_incomingBox);

		_incomingLabel = new Label
		{
			Name = "VoiceCallIncomingLabel",
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			CustomMinimumSize = new Vector2(240, 0),
			SizeFlagsHorizontal = SizeFlags.ExpandFill
		};
		_incomingLabel.AddThemeFontSizeOverride("font_size", 12);
		_incomingLabel.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		LocalizedText.Bind(_incomingLabel, RenderIncomingText);
		_incomingBox.AddChild(_incomingLabel);

		var incomingButtons = new HBoxContainer { Name = "VoiceCallIncomingButtons" };
		incomingButtons.AddThemeConstantOverride("separation", 6);
		_incomingBox.AddChild(incomingButtons);

		Button acceptButton = CreateTextButton("VoiceCallAcceptButton", "ACCEPT", 11, new Color(0.55f, 0.9f, 0.55f), Service.AcceptIncomingCall);
		acceptButton.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		incomingButtons.AddChild(acceptButton);

		Button declineButton = CreateTextButton("VoiceCallDeclineButton", "DECLINE", 11, new Color(0.95f, 0.45f, 0.4f), Service.DeclineIncomingCall);
		declineButton.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		incomingButtons.AddChild(declineButton);

		_activeBox = new VBoxContainer { Name = "VoiceCallActiveBox", Visible = false };
		_activeBox.AddThemeConstantOverride("separation", 4);
		_body.AddChild(_activeBox);

		_statusLabel = new Label
		{
			Name = "VoiceCallStatusLabel",
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			CustomMinimumSize = new Vector2(240, 0),
			SizeFlagsHorizontal = SizeFlags.ExpandFill
		};
		_statusLabel.AddThemeFontSizeOverride("font_size", 11);
		_statusLabel.AddThemeColorOverride("font_color", new Color(0.9f, 0.9f, 0.95f));
		LocalizedText.Bind(_statusLabel, RenderStatusText);
		_activeBox.AddChild(_statusLabel);

		_participantsBox = new VBoxContainer { Name = "VoiceCallParticipantsBox" };
		_participantsBox.AddThemeConstantOverride("separation", 2);
		_activeBox.AddChild(_participantsBox);

		_callButtonsRow = new HBoxContainer { Name = "VoiceCallButtonsRow" };
		_callButtonsRow.AddThemeConstantOverride("separation", 6);
		_activeBox.AddChild(_callButtonsRow);

		_muteButton = CreateGlyphButton("VoiceCallMuteButton", UnicodeIcons.MICROPHONE, "Mute microphone", ToggleMute);
		LocalizedText.BindTooltip(_muteButton, () => Service.IsMuted ? TranslationServer.Translate("Unmute microphone") : TranslationServer.Translate("Mute microphone"));
		_callButtonsRow.AddChild(_muteButton);

		_endButton = CreateTextButton("VoiceCallEndButton", "END CALL", 11, new Color(0.95f, 0.45f, 0.4f), Service.EndCall);
		_endButton.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		LocalizedText.Bind(_endButton, () => Service.State == VoiceCallState.Calling ? TranslationServer.Translate("CANCEL CALL") : TranslationServer.Translate("END CALL"));
		_callButtonsRow.AddChild(_endButton);

		_friendsTitle = new Label { Name = "VoiceCallFriendsTitle" };
		LocalizedText.SetUppercase(_friendsTitle, "FRIENDS", string.Empty);
		_friendsTitle.AddThemeFontSizeOverride("font_size", 10);
		_friendsTitle.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		_body.AddChild(_friendsTitle);

		_friendsScroll = new ScrollContainer
		{
			Name = "VoiceCallFriendsScroll",
			CustomMinimumSize = new Vector2(240, 140),
			HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
			SizeFlagsHorizontal = SizeFlags.ExpandFill
		};
		_body.AddChild(_friendsScroll);

		_friendsContainer = new VBoxContainer
		{
			Name = "VoiceCallFriendsContainer",
			SizeFlagsHorizontal = SizeFlags.ExpandFill
		};
		_friendsContainer.AddThemeConstantOverride("separation", 3);
		_friendsScroll.AddChild(_friendsContainer);

		_emptyFriendsLabel = new Label
		{
			Name = "VoiceCallEmptyFriendsLabel",
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			CustomMinimumSize = new Vector2(240, 0),
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			Visible = false
		};
		_emptyFriendsLabel.AddThemeFontSizeOverride("font_size", 11);
		_emptyFriendsLabel.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		LocalizedText.Set(_emptyFriendsLabel, "No Steam friends are online.");
		_body.AddChild(_emptyFriendsLabel);
	}

	public override void _Process(double delta)
	{
		_refreshAccumulator += (float)delta;
		if (_refreshAccumulator >= RefreshInterval)
		{
			_refreshAccumulator = 0f;
			RefreshState();
		}

		_friendsRefreshAccumulator += (float)delta;
		if (_expanded && _friendsRefreshAccumulator >= FriendsRefreshInterval)
		{
			_friendsRefreshAccumulator = 0f;
			RefreshFriends(force: true);
		}
	}

	private void ToggleExpanded()
	{
		_expanded = !_expanded;
		_body.Visible = _expanded;
		if (_expanded)
		{
			RefreshState();
			RefreshFriends(force: true);
		}
	}

	private void Expand()
	{
		if (_expanded) return;
		_expanded = true;
		_body.Visible = true;
		RefreshState();
		RefreshFriends(force: true);
	}

	private void ToggleMute()
	{
		Service.SetMuted(!Service.IsMuted);
		RefreshState();
	}

	private void RefreshState()
	{
		SteamVoiceCallService service = Service;
		bool available = service.IsAvailable;

		_unavailableLabel.Visible = !available;
		_friendsScroll.Visible = available;
		_friendsTitle.Visible = available;
		_emptyFriendsLabel.Visible = available && _friends.Count == 0;

		if (!available)
		{
			_unavailableLabel.Text = GameContext.Steam.UnavailableExplanation;
			_incomingBox.Visible = false;
			_activeBox.Visible = false;
			_headerButton.Text = RenderHeaderText();
			return;
		}

		VoiceCallInvite? invite = service.PendingIncomingCall;
		_incomingBox.Visible = invite != null;
		if (invite != null)
		{
			_incomingLabel.Text = RenderIncomingText();
			if (!string.Equals(_lastIncomingCallId, invite.CallId, StringComparison.Ordinal))
			{
				_lastIncomingCallId = invite.CallId;
				Expand();
			}
		}
		else
		{
			_lastIncomingCallId = string.Empty;
		}

		bool active = service.IsInCall;
		_activeBox.Visible = active;
		if (active)
		{
			_statusLabel.Text = RenderStatusText();
			_muteButton.Text = service.IsMuted ? UnicodeIcons.MICROPHONE_SLASH : UnicodeIcons.MICROPHONE;
			_muteButton.AddThemeColorOverride("font_color", service.IsMuted ? new Color(0.95f, 0.45f, 0.4f) : UIStyle.ColorGold);
			_endButton.Text = service.State == VoiceCallState.Calling ? TranslationServer.Translate("CANCEL CALL") : TranslationServer.Translate("END CALL");
			RefreshParticipants(service);
		}

		_headerButton.Text = RenderHeaderText();
	}

	private void RefreshParticipants(SteamVoiceCallService service)
	{
		List<VoiceCallParticipant> participants = service.GetParticipants();
		var signature = new StringBuilder();
		foreach (VoiceCallParticipant participant in participants)
		{
			signature.Append(participant.SteamId).Append('|').Append(participant.Name).Append('|').Append(participant.IsLocal ? '1' : '0').Append('|').Append(participant.IsSpeaking ? '1' : '0').Append('|').Append(participant.IsLocal && service.IsMuted ? '1' : '0').Append(';');
		}

		string currentSignature = signature.ToString();
		if (string.Equals(currentSignature, _participantsSignature, StringComparison.Ordinal)) return;
		_participantsSignature = currentSignature;

		foreach (Node child in _participantsBox.GetChildren())
		{
			child.QueueFree();
		}

		foreach (VoiceCallParticipant participant in participants)
		{
			var row = new HBoxContainer { Name = "VoiceCallParticipantRow" };
			row.AddThemeConstantOverride("separation", 6);
			_participantsBox.AddChild(row);

			bool speaking = participant.IsSpeaking;
			bool muted = participant.IsLocal && service.IsMuted;
			var indicator = new Label
			{
				Name = "VoiceCallParticipantIndicator",
				Text = muted ? UnicodeIcons.MICROPHONE_SLASH : UnicodeIcons.CIRCLE,
				CustomMinimumSize = new Vector2(16, 0),
				HorizontalAlignment = HorizontalAlignment.Center,
				MouseFilter = MouseFilterEnum.Ignore
			};
			if (UIStyle.FontAwesome != null) indicator.AddThemeFontOverride("font", UIStyle.FontAwesome);
			indicator.AddThemeFontSizeOverride("font_size", 10);
			indicator.AddThemeColorOverride("font_color", muted ? new Color(0.95f, 0.45f, 0.4f) : speaking ? new Color(0.45f, 0.9f, 0.5f) : UIStyle.ColorGoldDull);
			row.AddChild(indicator);

			var nameLabel = new Label
			{
				Name = "VoiceCallParticipantName",
				Text = participant.IsLocal ? $"{participant.Name} ({TranslationServer.Translate("you")})" : participant.Name,
				ClipText = true,
				SizeFlagsHorizontal = SizeFlags.ExpandFill,
				MouseFilter = MouseFilterEnum.Ignore
			};
			nameLabel.AddThemeFontSizeOverride("font_size", 11);
			nameLabel.AddThemeColorOverride("font_color", speaking ? new Color(0.75f, 1f, 0.8f) : new Color(0.9f, 0.9f, 0.95f));
			row.AddChild(nameLabel);
		}
	}

	private void RefreshFriends(bool force)
	{
		if (!force && _friends.Count > 0) return;

		_friends = Service.IsAvailable ? Service.GetFriends() : Array.Empty<SteamFriend>();
		_emptyFriendsLabel.Visible = Service.IsAvailable && _friends.Count == 0;

		foreach (Node child in _friendsContainer.GetChildren())
		{
			child.QueueFree();
		}

		int activeFriends = 0;
		foreach (SteamFriend friend in _friends)
		{
			if (friend.IsOnline) activeFriends++;

			var row = new HBoxContainer { Name = "VoiceCallFriendRow" };
			row.AddThemeConstantOverride("separation", 6);
			_friendsContainer.AddChild(row);

			var statusIndicator = new Label
			{
				Name = "VoiceCallFriendStatus",
				Text = UnicodeIcons.CIRCLE,
				CustomMinimumSize = new Vector2(12, 0),
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center,
				MouseFilter = MouseFilterEnum.Ignore
			};
			if (UIStyle.FontAwesome != null) statusIndicator.AddThemeFontOverride("font", UIStyle.FontAwesome);
			statusIndicator.AddThemeFontSizeOverride("font_size", 8);
			statusIndicator.AddThemeColorOverride("font_color", friend.IsPlayingRealm ? new Color(0.45f, 0.9f, 0.5f) : friend.IsOnline ? UIStyle.ColorGold : new Color(0.45f, 0.45f, 0.5f));
			row.AddChild(statusIndicator);

			var nameLabel = new Label
			{
				Name = "VoiceCallFriendName",
				Text = friend.PersonaName,
				ClipText = true,
				SizeFlagsHorizontal = SizeFlags.ExpandFill,
				VerticalAlignment = VerticalAlignment.Center,
				TooltipText = friend.IsPlayingRealm ? TranslationServer.Translate("Playing Realm") : friend.IsOnline ? TranslationServer.Translate("Online") : TranslationServer.Translate("Offline"),
				MouseFilter = MouseFilterEnum.Ignore
			};
			nameLabel.AddThemeFontSizeOverride("font_size", 11);
			nameLabel.AddThemeColorOverride("font_color", friend.IsOnline ? new Color(0.9f, 0.9f, 0.95f) : new Color(0.55f, 0.55f, 0.6f));
			row.AddChild(nameLabel);

			ulong friendId = friend.SteamId;
			bool alreadyInCall = IsParticipant(friendId);
			Button callButton = CreateGlyphButton("VoiceCallFriendButton", UnicodeIcons.PHONE, "Call friend", () => CallFriend(friendId));
			callButton.Disabled = !friend.IsOnline || alreadyInCall || !Service.IsAvailable;
			LocalizedText.BindTooltip(callButton, () => alreadyInCall ? TranslationServer.Translate("Already in this call") : string.Format(TranslationServer.Translate("Start a voice call with {0}"), friend.PersonaName));
			row.AddChild(callButton);
		}
	}

	private bool IsParticipant(ulong steamId)
	{
		foreach (VoiceCallParticipant participant in Service.GetParticipants())
		{
			if (participant.SteamId == steamId) return true;
		}

		return false;
	}

	private void CallFriend(ulong steamId)
	{
		Service.StartCall(steamId);
		RefreshState();
	}

	private string RenderHeaderText()
	{
		SteamVoiceCallService service = Service;
		string baseText = TranslationServer.Translate("VOICE");
		if (!_expanded) return $"{baseText}  [+]";

		if (!service.IsAvailable) return $"{baseText}  <->";
		if (service.PendingIncomingCall != null) return $"{baseText}  ({TranslationServer.Translate("incoming call")})  [-]";
		if (service.State == VoiceCallState.Calling) return $"{baseText}  ({TranslationServer.Translate("calling")})  [-]";
		if (service.IsInCall) return $"{baseText}  ({string.Format(TranslationServer.Translate("{0} in call"), service.GetParticipants().Count)})  [-]";
		return $"{baseText}  [-]";
	}

	private string RenderIncomingText()
	{
		VoiceCallInvite? invite = Service.PendingIncomingCall;
		if (invite == null) return string.Empty;
		return string.Format(TranslationServer.Translate("{0} is calling you."), invite.SenderName);
	}

	private string RenderStatusText()
	{
		SteamVoiceCallService service = Service;
		if (service.State == VoiceCallState.Calling) return string.Format(TranslationServer.Translate("Calling {0}..."), service.OutgoingTargetName);
		int others = service.GetParticipants().Count - 1;
		return string.Format(TranslationServer.Translate("In call with {0} player(s)."), Math.Max(0, others));
	}

	private Button CreateTextButton(string nodeName, string translationKey, int fontSize, Color fontColor, Action onPressed)
	{
		var button = new Button
		{
			Name = nodeName,
			CustomMinimumSize = new Vector2(0, 26),
			FocusMode = FocusModeEnum.None
		};
		button.Set("icon_max_width", 0);
		LocalizedText.Set(button, translationKey);
		UIStyle.ApplyButtonStyleBoxesClearingFocus(button);
		button.AddThemeFontSizeOverride("font_size", fontSize);
		button.AddThemeColorOverride("font_color", fontColor);
		button.AddThemeColorOverride("font_hover_color", UIStyle.ColorGold);
		button.Pressed += () =>
		{
			GameContext.UserInterface?.PlayClickSound();
			onPressed();
		};
		return button;
	}

	private static Button CreateGlyphButton(string nodeName, string glyph, string tooltip, Action onPressed)
	{
		var button = new Button
		{
			Name = nodeName,
			Text = glyph,
			TooltipText = tooltip,
			CustomMinimumSize = new Vector2(28, 26),
			FocusMode = FocusModeEnum.None
		};
		button.Set("icon_max_width", 0);
		if (UIStyle.FontAwesome != null) button.AddThemeFontOverride("font", UIStyle.FontAwesome);
		button.AddThemeFontSizeOverride("font_size", 11);
		button.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		button.AddThemeColorOverride("font_hover_color", UIStyle.ColorGold);
		button.AddThemeColorOverride("font_pressed_color", UIStyle.ColorGold);
		button.AddThemeColorOverride("font_disabled_color", new Color(0.4f, 0.4f, 0.45f));
		UIStyle.ApplyButtonStyleBoxesClearingFocus(button);
		button.Pressed += () =>
		{
			GameContext.UserInterface?.PlayClickSound();
			onPressed();
		};
		return button;
	}
}
