using System;
using Godot;
using Realm.Client.Services;
using Realm.Shared.Network;

namespace Realm.Client.Network;

public partial class LobbyManager
{
	private void AttachSteamLobbyEvents()
	{
		SteamLobbyDirectory.MembershipChanged -= OnSteamMembershipChanged;
		SteamLobbyDirectory.MembershipChanged += OnSteamMembershipChanged;
		SteamLobbyDirectory.ChatMessageReceived -= OnSteamChatMessage;
		SteamLobbyDirectory.ChatMessageReceived += OnSteamChatMessage;
		SteamLobbyDirectory.LobbyClosed -= OnSteamLobbyClosed;
		SteamLobbyDirectory.LobbyClosed += OnSteamLobbyClosed;
	}

	private void DetachSteamLobbyEvents()
	{
		SteamLobbyDirectory.MembershipChanged -= OnSteamMembershipChanged;
		SteamLobbyDirectory.ChatMessageReceived -= OnSteamChatMessage;
		SteamLobbyDirectory.LobbyClosed -= OnSteamLobbyClosed;
	}

	private void OnSteamLobbyClosed()
	{
		if (SteamLobbyId == 0) return;

		SteamLobbyId = 0;
		Disconnect();
		ConnectionFailed?.Invoke(TranslationServer.Translate("This lobby closed."));
	}

	private void OnSteamMembershipChanged(SteamLobbyMembershipChange change)
	{
		if (change.LobbyId != SteamLobbyId) return;
		if (!change.Left) return;

		PlayerInfo? departed = PlayerList.Find(player => player.SteamId == change.SteamId);
		if (departed == null) return;

		if (departed.SteamId == SteamLobbyDirectory.GetOwnerSteamId(change.LobbyId) && !IsSinglePlayer)
		{
			NotifyHostLine(TranslationServer.Translate("The host left the lobby."));
			SteamLobbyId = 0;
			Disconnect();
			return;
		}

		PlayerList.Remove(departed);
		PlayerListUpdated?.Invoke();
	}

	private void OnSteamChatMessage(SteamLobbyChatEntry entry)
	{
		if (entry.LobbyId != SteamLobbyId) return;
		if (entry.SteamId == GameContext.Steam.SteamId) return;
		if (IsGameStarted) return;

		string sender = string.IsNullOrWhiteSpace(entry.PersonaName)
			? LobbyLimits.SanitizeDisplayName(entry.SteamId.ToString())
			: LobbyLimits.SanitizeDisplayName(entry.PersonaName);

		ChatReceived?.Invoke(sender, entry.Text, false, DateTime.UtcNow.Ticks);
	}
}
