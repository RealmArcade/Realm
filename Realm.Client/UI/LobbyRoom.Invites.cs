using System.Collections.Generic;
using Godot;
using Realm.Client.Network;
using Realm.Client.Services;

namespace Realm.Client.UI;

public partial class LobbyRoom
{
	private const int InviteDialogWidth = 620;
	private const int InviteDialogListHeight = 400;

	private Panel? _inviteDialog;
	private Label? _inviteDialogMessage;
	private readonly HashSet<ulong> _invitedFriendIds = new();
	private ulong _invitedFriendsLobbyId;

	private void OpenFriendInviteDialog()
	{
		if (Lobby.SteamLobbyId == 0) return;

		if (_invitedFriendsLobbyId != Lobby.SteamLobbyId)
		{
			_invitedFriendIds.Clear();
			_invitedFriendsLobbyId = Lobby.SteamLobbyId;
		}

		if (_inviteDialog != null && GodotObject.IsInstanceValid(_inviteDialog))
		{
			_inviteDialog.QueueFree();
			_inviteDialog = null;
		}

		_inviteDialog = new Panel { Name = "InviteFriendsDialog_Panel" };
		_inviteDialog.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		_inviteDialog.AddThemeStyleboxOverride("panel", UIStyle.CreateBgGradient());
		_inviteDialog.MouseFilter = MouseFilterEnum.Stop;
		_inviteDialog.ZIndex = 1150;
		AddChild(_inviteDialog);

		var center = new CenterContainer { Name = "InviteFriendsCenter_CenterContainer" };
		center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		_inviteDialog.AddChild(center);

		var card = new PanelContainer { Name = "InviteFriendsCard_PanelContainer" };
		card.CustomMinimumSize = new Vector2(InviteDialogWidth, 0);
		card.AddThemeStyleboxOverride("panel", UIStyle.CreateStonePanel(true));
		center.AddChild(card);

		var margin = new MarginContainer { Name = "InviteFriendsMargin_MarginContainer" };
		margin.AddThemeConstantOverride("margin_left", 30);
		margin.AddThemeConstantOverride("margin_right", 30);
		margin.AddThemeConstantOverride("margin_top", 24);
		margin.AddThemeConstantOverride("margin_bottom", 24);
		card.AddChild(margin);

		var column = new VBoxContainer { Name = "InviteFriendsColumn_VBoxContainer" };
		column.AddThemeConstantOverride("separation", 12);
		margin.AddChild(column);

		column.AddChild(BuildInviteDialogHeader());

		var friends = GameContext.Steam.GetFriends();
		column.AddChild(BuildInviteFriendList(friends));

		_inviteDialogMessage = new Label { Name = "InviteFriendsMessage_Label" };
		_inviteDialogMessage.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_inviteDialogMessage.CustomMinimumSize = new Vector2(InviteDialogWidth - 72, 0);
		_inviteDialogMessage.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_inviteDialogMessage.HorizontalAlignment = HorizontalAlignment.Center;
		_inviteDialogMessage.AddThemeFontSizeOverride("font_size", 13);
		_inviteDialogMessage.Visible = false;
		column.AddChild(_inviteDialogMessage);

		var footer = new HBoxContainer { Name = "InviteFriendsFooter_HBoxContainer" };
		footer.Alignment = BoxContainer.AlignmentMode.Center;
		column.AddChild(footer);

		Button close = UIStyle.CreateActionButton("InviteFriendsClose_Button", TranslationServer.Translate("CLOSE"), 15);
		close.CustomMinimumSize = new Vector2(210, 42);
		close.Pressed += () =>
		{
			GameContext.UserInterface?.PlayClickSound();
			CloseFriendInviteDialog();
		};
		close.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();
		footer.AddChild(close);
	}

	private Control BuildInviteDialogHeader()
	{
		var header = new VBoxContainer { Name = "InviteFriendsHeader_VBoxContainer" };
		header.AddThemeConstantOverride("separation", 6);

		var title = new Label { Name = "InviteFriendsTitle_Label" };
		UIStyle.ApplyTitle(title, TranslationServer.Translate("INVITE PLAYERS"), 24);
		title.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		title.HorizontalAlignment = HorizontalAlignment.Center;
		header.AddChild(title);

		var subtitle = new Label { Name = "InviteFriendsSubtitle_Label" };
		subtitle.Text = TranslationServer.Translate("Choose a Steam friend to invite.");
		subtitle.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		subtitle.CustomMinimumSize = new Vector2(InviteDialogWidth - 72, 0);
		subtitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		subtitle.HorizontalAlignment = HorizontalAlignment.Center;
		subtitle.AddThemeFontSizeOverride("font_size", 13);
		subtitle.AddThemeColorOverride("font_color", new Color(0.72f, 0.75f, 0.82f));
		header.AddChild(subtitle);

		header.AddChild(new HSeparator { Name = "InviteFriendsSeparator_HSeparator" });
		return header;
	}

	private Control BuildInviteFriendList(IReadOnlyList<SteamFriend> friends)
	{
		if (friends.Count == 0)
		{
			var empty = new Label { Name = "InviteFriendsEmpty_Label" };
			empty.Text = TranslationServer.Translate("No Steam friends found.");
			empty.HorizontalAlignment = HorizontalAlignment.Center;
			empty.VerticalAlignment = VerticalAlignment.Center;
			empty.CustomMinimumSize = new Vector2(InviteDialogWidth - 72, 160);
			empty.AddThemeFontSizeOverride("font_size", 14);
			empty.AddThemeColorOverride("font_color", new Color(0.72f, 0.75f, 0.82f));
			return empty;
		}

		var scroller = new ScrollContainer { Name = "InviteFriendsScroll_ScrollContainer" };
		scroller.CustomMinimumSize = new Vector2(InviteDialogWidth - 72, InviteDialogListHeight);
		scroller.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		scroller.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;

		var rows = new VBoxContainer { Name = "InviteFriendsRows_VBoxContainer" };
		rows.AddThemeConstantOverride("separation", 8);
		rows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		scroller.AddChild(rows);

		for (int index = 0; index < friends.Count; index++)
		{
			rows.AddChild(BuildInviteFriendRow(friends[index]));
		}

		return scroller;
	}

	private Control BuildInviteFriendRow(SteamFriend friend)
	{
		var row = new HBoxContainer { Name = $"InviteFriendRow_{friend.SteamId}" };
		row.AddThemeConstantOverride("separation", 12);
		row.CustomMinimumSize = new Vector2(0, 36);

		var nameLabel = new Label { Name = "FriendName_Label" };
		nameLabel.Text = friend.PersonaName;
		nameLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		nameLabel.VerticalAlignment = VerticalAlignment.Center;
		nameLabel.ClipText = true;
		nameLabel.AddThemeFontSizeOverride("font_size", 14);
		nameLabel.AddThemeColorOverride("font_color", friend.IsOnline
			? new Color(0.92f, 0.93f, 0.97f)
			: new Color(0.55f, 0.58f, 0.64f));
		row.AddChild(nameLabel);

		bool alreadyInvited = _invitedFriendIds.Contains(friend.SteamId);
		Button invite = UIStyle.CreateActionButton($"InviteFriendButton_{friend.SteamId}", alreadyInvited ? TranslationServer.Translate("Invited") : TranslationServer.Translate("Invite"), 13);
		invite.CustomMinimumSize = new Vector2(130, 34);
		invite.FocusMode = FocusModeEnum.None;
		invite.Disabled = alreadyInvited;
		if (!alreadyInvited)
		{
			ulong friendSteamId = friend.SteamId;
			invite.Pressed += () => InviteFriendToLobby(friendSteamId, invite);
			invite.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();
		}
		row.AddChild(invite);
		return row;
	}

	private void InviteFriendToLobby(ulong friendSteamId, Button button)
	{
		GameContext.UserInterface?.PlayClickSound();
		if (Lobby.SteamLobbyId == 0) return;

		if (!SteamLobbyDirectory.InviteUserToLobby(Lobby.SteamLobbyId, friendSteamId))
		{
			GameContext.UserInterface?.PlayWarningSound();
			SetInviteDialogMessage(TranslationServer.Translate("Steam did not accept the invitation."), isError: true);
			return;
		}

		_invitedFriendIds.Add(friendSteamId);
		button.Text = TranslationServer.Translate("Invited");
		button.Disabled = true;
		OnFriendInvitesSent(_invitedFriendIds.Count);
	}

	private void OnFriendInvitesSent(int sentCount)
	{
		string text = sentCount == 1
			? TranslationServer.Translate("Invited 1 friend.")
			: string.Format(TranslationServer.Translate("Invited {0} friends."), sentCount);
		ShowInviteFeedback(text);
		SetInviteDialogMessage(text, isError: false);
	}

	private void SetInviteDialogMessage(string text, bool isError)
	{
		if (_inviteDialogMessage == null || !GodotObject.IsInstanceValid(_inviteDialogMessage)) return;

		_inviteDialogMessage.Text = text;
		_inviteDialogMessage.AddThemeColorOverride("font_color", isError
			? new Color(1f, 0.4f, 0.35f)
			: new Color(0.4f, 0.85f, 0.7f));
		_inviteDialogMessage.Visible = !string.IsNullOrEmpty(text);
	}

	private void CloseFriendInviteDialog()
	{
		if (_inviteDialog != null && GodotObject.IsInstanceValid(_inviteDialog)) _inviteDialog.QueueFree();
		_inviteDialog = null;
		_inviteDialogMessage = null;
	}
}
