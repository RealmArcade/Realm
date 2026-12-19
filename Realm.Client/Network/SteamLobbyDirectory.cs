using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Services;
using Realm.Shared;
using Steamworks;

namespace Realm.Client.Network;

public static class SteamLobbyDirectory
{
	public const string MapKey = "map";

	public const string MapVersionKey = "mapVersion";

	public const string MapHashKey = "mapHash";

	public const string MapWorkshopIdKey = "mapWorkshopId";

	public const string EngineGenerationKey = "generation";

	public const string GameBuildKey = "build";

	public const string ModeKey = "mode";

	public const string TagsKey = "tags";

	public const string SeatsKey = "seats";

	public const string HostSteamIdKey = "hostSteamId";

	public const string RequiresCodeKey = "requiresCode";

	public const int MaximumSteamLobbyMembers = 250;

	public const int CodeGatedHeadroom = 2;

	private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

	private static CallResult<LobbyCreated_t>? _createResult;

	private static CallResult<LobbyEnter_t>? _enterResult;

	private static CallResult<LobbyMatchList_t>? _listResult;

	private static TaskCompletionSource<ulong>? _createPending;

	private static TaskCompletionSource<bool>? _enterPending;

	private static TaskCompletionSource<bool>? _listPending;

	private static int _listedLobbyCount;

	private static Callback<LobbyChatUpdate_t>? _chatUpdateCallback;

	private static Callback<LobbyChatMsg_t>? _chatMessageCallback;

	private static Callback<LobbyDataUpdate_t>? _dataUpdateCallback;

	public static event Action<SteamLobbyMembershipChange>? MembershipChanged;

	public static event Action<SteamLobbyChatEntry>? ChatMessageReceived;

	public static event Action? LobbyClosed;

	public static bool IsAvailable => GameContext.Steam.IsAvailable;

	public static async Task<ulong> CreateAsync(ELobbyType visibility, int seatCount, bool requiresCode)
	{
		if (!IsAvailable) return 0;

		EnsureCallbacks();

		int memberLimit = Math.Clamp(seatCount + (requiresCode ? CodeGatedHeadroom : 0), 2, MaximumSteamLobbyMembers);

		var pending = new TaskCompletionSource<ulong>(TaskCreationOptions.RunContinuationsAsynchronously);
		_createPending = pending;

		_createResult?.Dispose();
		_createResult = CallResult<LobbyCreated_t>.Create(OnLobbyCreated);

		try
		{
			SteamAPICall_t call = SteamMatchmaking.CreateLobby(visibility, memberLimit);
			_createResult.Set(call);
		}
		catch (Exception exception)
		{
			_createPending = null;
			GameLog.LogError($"[SteamLobby] a lobby could not be created: {exception.Message}");
			return 0;
		}

		Task finished = await Task.WhenAny(pending.Task, Task.Delay(RequestTimeout)).ConfigureAwait(true);
		if (finished != pending.Task)
		{
			_createPending = null;
			GameLog.LogError("[SteamLobby] Steam did not answer the lobby creation in time");
			return 0;
		}

		return await pending.Task.ConfigureAwait(true);
	}

	private static void OnLobbyCreated(LobbyCreated_t created, bool ioFailure)
	{
		TaskCompletionSource<ulong>? pending = _createPending;
		_createPending = null;

		if (ioFailure || created.m_eResult != EResult.k_EResultOK || created.m_ulSteamIDLobby == 0)
		{
			pending?.TrySetResult(0);
			return;
		}

		pending?.TrySetResult(created.m_ulSteamIDLobby);
	}

	public static async Task<string> JoinAsync(ulong lobbyId)
	{
		if (!IsAvailable) return GameContext.Steam.UnavailableExplanation;
		if (lobbyId == 0) return TranslationServer.Translate("This lobby no longer exists.");

		EnsureCallbacks();

		var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		_enterPending = pending;

		_enterResult?.Dispose();
		_enterResult = CallResult<LobbyEnter_t>.Create((entered, ioFailure) =>
		{
			TaskCompletionSource<bool>? waiting = _enterPending;
			_enterPending = null;

			if (ioFailure || (int)entered.m_EChatRoomEnterResponse != (int)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
			{
				waiting?.TrySetResult(false);
				return;
			}

			waiting?.TrySetResult(true);
		});

		try
		{
			SteamAPICall_t call = SteamMatchmaking.JoinLobby(new CSteamID(lobbyId));
			_enterResult.Set(call);
		}
		catch (Exception exception)
		{
			_enterPending = null;
			return string.Format(TranslationServer.Translate("Steam could not enter this lobby: {0}"), exception.Message);
		}

		Task finished = await Task.WhenAny(pending.Task, Task.Delay(RequestTimeout)).ConfigureAwait(true);
		if (finished != pending.Task)
		{
			_enterPending = null;
			return TranslationServer.Translate("Steam did not answer in time. The lobby may have closed.");
		}

		bool enteredLobby = await pending.Task.ConfigureAwait(true);
		return enteredLobby ? string.Empty : DescribeEnterFailure(lobbyId);
	}

	private static string DescribeEnterFailure(ulong lobbyId)
	{
		try
		{
			if (SteamMatchmaking.GetLobbyData(new CSteamID(lobbyId), GameBuildKey) is { Length: > 0 } build
			    && build != RealmVersion.GameBuildNumber)
			{
				return TranslationServer.Translate("This lobby was made with a different game version.");
			}
		}
		catch (Exception)
		{
		}

		return TranslationServer.Translate("This lobby could not be entered. It may be full, friends-only or closed.");
	}

	public static async Task<IReadOnlyList<ulong>> BrowseAsync()
	{
		if (!IsAvailable) return Array.Empty<ulong>();

		EnsureCallbacks();

		var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		_listPending = pending;

		_listResult?.Dispose();
		_listResult = CallResult<LobbyMatchList_t>.Create((list, ioFailure) =>
		{
			_listedLobbyCount = ioFailure ? 0 : (int)list.m_nLobbiesMatching;
			TaskCompletionSource<bool>? waiting = _listPending;
			_listPending = null;
			waiting?.TrySetResult(!ioFailure);
		});

		try
		{
			SteamMatchmaking.AddRequestLobbyListStringFilter(GameBuildKey, RealmVersion.GameBuildNumber, ELobbyComparison.k_ELobbyComparisonEqual);
			SteamAPICall_t call = SteamMatchmaking.RequestLobbyList();
			_listResult.Set(call);
		}
		catch (Exception exception)
		{
			_listPending = null;
			GameLog.LogError($"[SteamLobby] the lobby list could not be requested: {exception.Message}");
			return Array.Empty<ulong>();
		}

		Task finished = await Task.WhenAny(pending.Task, Task.Delay(RequestTimeout)).ConfigureAwait(true);
		if (finished != pending.Task)
		{
			_listPending = null;
			return Array.Empty<ulong>();
		}

		if (!await pending.Task.ConfigureAwait(true)) return Array.Empty<ulong>();

		var lobbyIds = new List<ulong>();
		try
		{
			for (int index = 0; index < _listedLobbyCount; index++)
			{
				ulong lobbyId = SteamMatchmaking.GetLobbyByIndex(index).m_SteamID;
				if (lobbyId != 0) lobbyIds.Add(lobbyId);
			}
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamLobby] the lobby list could not be read: {exception.Message}");
		}

		return lobbyIds;
	}

	public static void Leave(ulong lobbyId)
	{
		if (!IsAvailable) return;

		ulong target = lobbyId;
		if (target == 0)
		{
			try
			{
				target = SteamMatchmaking.GetLobbyByIndex(0).m_SteamID;
			}
			catch (Exception)
			{
				return;
			}
		}

		if (target == 0) return;

		try
		{
			SteamMatchmaking.LeaveLobby(new CSteamID(target));
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamLobby] the lobby could not be left: {exception.Message}");
		}
	}

	public static void SetData(ulong lobbyId, string key, string value)
	{
		if (!IsAvailable || lobbyId == 0) return;

		try
		{
			SteamMatchmaking.SetLobbyData(new CSteamID(lobbyId), key, value ?? string.Empty);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamLobby] '{key}' could not be written to the lobby: {exception.Message}");
		}
	}

	public static string GetData(ulong lobbyId, string key)
	{
		if (!IsAvailable || lobbyId == 0) return string.Empty;

		try
		{
			return SteamMatchmaking.GetLobbyData(new CSteamID(lobbyId), key);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamLobby] '{key}' could not be read from the lobby: {exception.Message}");
			return string.Empty;
		}
	}

	public static int GetMemberCount(ulong lobbyId)
	{
		if (!IsAvailable || lobbyId == 0) return 0;

		try
		{
			return SteamMatchmaking.GetNumLobbyMembers(new CSteamID(lobbyId));
		}
		catch (Exception)
		{
			return 0;
		}
	}

	public static ulong GetOwnerSteamId(ulong lobbyId)
	{
		if (!IsAvailable || lobbyId == 0) return 0;

		try
		{
			return SteamMatchmaking.GetLobbyOwner(new CSteamID(lobbyId)).m_SteamID;
		}
		catch (Exception)
		{
			return 0;
		}
	}

	public static IReadOnlyList<ulong> GetMembers(ulong lobbyId)
	{
		if (!IsAvailable || lobbyId == 0) return Array.Empty<ulong>();

		var members = new List<ulong>();
		try
		{
			var lobby = new CSteamID(lobbyId);
			int count = SteamMatchmaking.GetNumLobbyMembers(lobby);
			for (int index = 0; index < count; index++)
			{
				ulong member = SteamMatchmaking.GetLobbyMemberByIndex(lobby, index).m_SteamID;
				if (member != 0) members.Add(member);
			}
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamLobby] the lobby's members could not be read: {exception.Message}");
		}

		return members;
	}

	public static void SetVisibility(ulong lobbyId, ELobbyType visibility)
	{
		if (!IsAvailable || lobbyId == 0) return;

		try
		{
			SteamMatchmaking.SetLobbyType(new CSteamID(lobbyId), visibility);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamLobby] the lobby's visibility could not be set: {exception.Message}");
		}
	}

	public static void SetJoinable(ulong lobbyId, bool joinable)
	{
		if (!IsAvailable || lobbyId == 0) return;

		try
		{
			SteamMatchmaking.SetLobbyJoinable(new CSteamID(lobbyId), joinable);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamLobby] the lobby's joinability could not be set: {exception.Message}");
		}
	}

	public static void SendChat(string message)
	{
		if (!IsAvailable || string.IsNullOrEmpty(message)) return;

		try
		{
			byte[] body = Encoding.UTF8.GetBytes(message);
			SteamMatchmaking.SendLobbyChatMsg(GetCurrentLobby(), body, body.Length);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamLobby] a chat line could not be sent: {exception.Message}");
		}
	}

	public static bool OpenInviteDialog(ulong lobbyId)
	{
		if (!IsAvailable || lobbyId == 0) return false;

		try
		{
			SteamFriends.ActivateGameOverlayInviteDialog(new CSteamID(lobbyId));
			return true;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamLobby] Steam's invite dialog could not be opened: {exception.Message}");
			return false;
		}
	}

	public static bool InviteUserToLobby(ulong lobbyId, ulong friendSteamId)
	{
		if (!IsAvailable || lobbyId == 0 || friendSteamId == 0) return false;

		try
		{
			bool invited = SteamMatchmaking.InviteUserToLobby(new CSteamID(lobbyId), new CSteamID(friendSteamId));
			if (!invited) GameLog.LogError($"[SteamLobby] Steam did not accept the invite for {friendSteamId} to lobby {lobbyId}");
			return invited;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamLobby] the invite for {friendSteamId} to lobby {lobbyId} could not be sent: {exception.Message}");
			return false;
		}
	}

	private static CSteamID GetCurrentLobby()
	{
		return SteamMatchmaking.GetLobbyByIndex(0);
	}

	private static void EnsureCallbacks()
	{
		_chatUpdateCallback ??= Callback<LobbyChatUpdate_t>.Create(OnLobbyChatUpdate);
		_chatMessageCallback ??= Callback<LobbyChatMsg_t>.Create(OnLobbyChatMessage);
		_dataUpdateCallback ??= Callback<LobbyDataUpdate_t>.Create(OnLobbyDataUpdate);
	}

	private static void OnLobbyChatUpdate(LobbyChatUpdate_t update)
	{
		ulong changed = update.m_ulSteamIDUserChanged;
		if (changed == 0) return;

		var change = new SteamLobbyMembershipChange(
			update.m_ulSteamIDLobby,
			changed,
			update.m_rgfChatMemberStateChange);

		MembershipChanged?.Invoke(change);

		if (SteamMatchmaking.GetNumLobbyMembers(new CSteamID(update.m_ulSteamIDLobby)) == 0) LobbyClosed?.Invoke();
	}

	private static void OnLobbyChatMessage(LobbyChatMsg_t message)
	{
		try
		{
			var buffer = new byte[4096];
			if (SteamMatchmaking.GetLobbyChatEntry(new CSteamID(message.m_ulSteamIDLobby), (int)message.m_iChatID, out CSteamID sender, buffer, buffer.Length, out _) <= 0) return;

			string text = Encoding.UTF8.GetString(buffer).TrimEnd('\0');
			if (text.Length == 0) return;

			string persona = TryReadPersona(sender.m_SteamID);
			ChatMessageReceived?.Invoke(new SteamLobbyChatEntry(message.m_ulSteamIDLobby, sender.m_SteamID, persona, text));
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamLobby] a chat line could not be read: {exception.Message}");
		}
	}

	private static void OnLobbyDataUpdate(LobbyDataUpdate_t update)
	{
		if (update.m_bSuccess == 0) return;

		try
		{
			var lobby = new CSteamID(update.m_ulSteamIDLobby);
			if (SteamMatchmaking.GetLobbyOwner(lobby).m_SteamID != 0 && GetData(update.m_ulSteamIDLobby, RequiresCodeKey) == "1" && GetMemberCount(update.m_ulSteamIDLobby) == 0)
			{
				LobbyClosed?.Invoke();
			}
		}
		catch (Exception)
		{
		}
	}

	private static string TryReadPersona(ulong steamId)
	{
		try
		{
			return SteamFriends.GetFriendPersonaName(new CSteamID(steamId));
		}
		catch (Exception)
		{
			return string.Empty;
		}
	}
}

public readonly record struct SteamLobbyMembershipChange(ulong LobbyId, ulong SteamId, uint StateChangeFlags)
{
	public bool Entered => (StateChangeFlags & (uint)EChatMemberStateChange.k_EChatMemberStateChangeEntered) != 0;

	public bool Left => !Entered;
}

public readonly record struct SteamLobbyChatEntry(ulong LobbyId, ulong SteamId, string PersonaName, string Text);
