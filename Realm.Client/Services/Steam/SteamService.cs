using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Steamworks;

namespace Realm.Client.Services;

public partial class SteamService
{
	private const string NativeLibraryName = "steam_api64";

	private const string DevelopmentAppIdPath = "res://steam_appid.txt";

	private const string SteamApplicationIdVariable = "SteamAppId";

	private const string SteamGameIdVariable = "SteamGameId";

	private const string FriendDialogAddFriend = "friendadd";


	private bool _initialized;

	private bool _stopped;

	private string _initializationMessage = string.Empty;

	private Texture2D? _avatarTexture;

	private ulong _avatarTextureSteamId;

	private readonly Dictionary<ulong, Texture2D?> _personaAvatars = new();



	private Callback<LobbyEnter_t>? _lobbyEnterCallback;

	private CallResult<LobbyEnter_t>? _lobbyEnterCallResult;

	private Callback<GameLobbyJoinRequested_t>? _gameLobbyJoinRequestedCallback;






	private ulong _pendingJoinedLobbySteamId;

	private string _pendingInviterName = string.Empty;

	public event Action<SteamLobbyInvite>? LobbyInviteAccepted;

	public SteamUnavailableReason UnavailableReason { get; private set; } = SteamUnavailableReason.NotStarted;

	public bool IsAvailable => _initialized;

	public bool StartedWithoutSteam { get; private set; }

	public string InitializationMessage => _initializationMessage;

	public bool CanOpenStorePage => _initialized && SteamApplicationIds.FullGameAppId != 0;

	public uint AppId => _initialized ? SteamUtils.GetAppID().m_AppId : 0;

	public void Start()
	{
		if (_initialized || _stopped) return;

		ApplyDevelopmentAppId();

		try
		{
			ESteamAPIInitResult result = SteamAPI.InitEx(out string message);
			if (result != ESteamAPIInitResult.k_ESteamAPIInitResult_OK)
			{
				UnavailableReason = DescribeUnavailableReason(result);
				_initializationMessage = string.IsNullOrWhiteSpace(message) ? result.ToString() : message;
				GameLog.LogToConsole($"[Steam] Steamworks stays off: {UnavailableReason} ({result}) {_initializationMessage}");
				return;
			}

			_initialized = true;
			UnavailableReason = SteamUnavailableReason.Available;
			_initializationMessage = string.Empty;
			StartedWithoutSteam = false;
			RegisterLobbyCallbacks();
			RequestLifetimeStats();
			GameLog.LogToConsole($"[Steam] running as application {SteamUtils.GetAppID().m_AppId}, player {SteamUser.GetSteamID().m_SteamID}");
		}
		catch (Exception exception) when (IsMissingNativeLibrary(exception))
		{
			UnavailableReason = SteamUnavailableReason.NativeLibraryMissing;
			_initializationMessage = exception.Message;
			GameLog.LogToConsole($"[Steam] {NativeLibraryName} is not shipped with this build, so Steamworks stays off and this installation can only play locally");
		}
		catch (Exception exception) when (IsMismatchedNativeLibrary(exception))
		{
			UnavailableReason = SteamUnavailableReason.NativeLibraryMismatch;
			_initializationMessage = exception.Message;
			GameLog.LogError($"[Steam] the {NativeLibraryName} shipped with this build does not match Steamworks.NET: {exception.Message}");
		}
		catch (Exception exception)
		{
			UnavailableReason = SteamUnavailableReason.InitializationFailed;
			_initializationMessage = exception.Message;
			GameLog.LogError($"[Steam] Steamworks is not usable in this build: {exception.Message}");
		}
	}

	public bool Retry()
	{
		if (_stopped || _initialized) return _initialized;

		Start();
		return _initialized;
	}

	public void ContinueWithoutSteam()
	{
		if (_initialized) return;
		StartedWithoutSteam = true;
	}

	private static void ApplyDevelopmentAppId()
	{
		if (OS.HasFeature("template")) return;
		if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable(SteamApplicationIdVariable))) return;

		string path = ProjectSettings.GlobalizePath(DevelopmentAppIdPath);

		try
		{
			if (!File.Exists(path)) return;

			if (!uint.TryParse(File.ReadAllText(path).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint appId) || appId == 0)
			{
				GameLog.LogError($"[Steam] {path} does not state a Steam application id, so this run leaves the choice to Steamworks");
				return;
			}

			string value = appId.ToString(CultureInfo.InvariantCulture);
			System.Environment.SetEnvironmentVariable(SteamApplicationIdVariable, value);
			System.Environment.SetEnvironmentVariable(SteamGameIdVariable, value);
			GameLog.LogToConsole($"[Steam] this development run is Steam application {value}, read from {path}");
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			GameLog.LogError($"[Steam] the development application id file could not be read: {exception.Message}");
		}
	}

	private static bool IsMissingNativeLibrary(Exception exception)
	{
		return exception is DllNotFoundException
		       || (exception is TypeInitializationException && exception.InnerException is DllNotFoundException);
	}

	private static bool IsMismatchedNativeLibrary(Exception exception)
	{
		return exception is EntryPointNotFoundException or BadImageFormatException
		       || (exception is TypeInitializationException && exception.InnerException is EntryPointNotFoundException or BadImageFormatException);
	}

	private static SteamUnavailableReason DescribeUnavailableReason(ESteamAPIInitResult result)
	{
		return result switch
		{
			ESteamAPIInitResult.k_ESteamAPIInitResult_NoSteamClient => SteamUnavailableReason.SteamClientNotRunning,
			ESteamAPIInitResult.k_ESteamAPIInitResult_VersionMismatch => SteamUnavailableReason.NativeLibraryMismatch,
			ESteamAPIInitResult.k_ESteamAPIInitResult_OK => SteamUnavailableReason.Available,
			_ => SteamUnavailableReason.SteamRejectedThisProcess
		};
	}

	public void Pump()
	{
		if (!_initialized || _stopped) return;

		try
		{
			SteamAPI.RunCallbacks();
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] callbacks stopped: {exception.Message}");
			_initialized = false;
			UnavailableReason = SteamUnavailableReason.InitializationFailed;
		}
	}

	public void Stop()
	{
		if (!_initialized || _stopped) return;

		_stopped = true;
		try
		{
			SteamAPI.Shutdown();
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] shutdown failed: {exception.Message}");
		}

		_initialized = false;
	}

	private void RegisterLobbyCallbacks()
	{
		_lobbyEnterCallback ??= new Callback<LobbyEnter_t>(entered => HandleLobbyEnter(entered));
		_gameLobbyJoinRequestedCallback ??= new Callback<GameLobbyJoinRequested_t>(OnGameLobbyJoinRequested);
	}

	public IReadOnlyList<SteamFriend> GetFriends()
	{
		if (!_initialized) return Array.Empty<SteamFriend>();

		var friends = new List<SteamFriend>();

		try
		{
			int friendCount = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
			for (int index = 0; index < friendCount; index++)
			{
				CSteamID friendId = SteamFriends.GetFriendByIndex(index, EFriendFlags.k_EFriendFlagImmediate);
				if (friendId.m_SteamID == 0) continue;

				string personaName = SteamFriends.GetFriendPersonaName(friendId);
				if (string.IsNullOrWhiteSpace(personaName)) continue;

				bool isOnline = SteamFriends.GetFriendPersonaState(friendId) != EPersonaState.k_EPersonaStateOffline;
				friends.Add(new SteamFriend(friendId.m_SteamID, personaName, isOnline, IsFriendInRealm(friendId)));
			}
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] the friends list could not be read: {exception.Message}");
			return Array.Empty<SteamFriend>();
		}

		friends.Sort(static (first, second) =>
		{
			int firstRank = Rank(first);
			int secondRank = Rank(second);
			return firstRank != secondRank ? firstRank.CompareTo(secondRank) : string.Compare(first.PersonaName, second.PersonaName, StringComparison.OrdinalIgnoreCase);
		});

		return friends;

		static int Rank(SteamFriend friend)
		{
			if (friend.IsPlayingRealm) return 0;
			return friend.IsOnline ? 1 : 2;
		}
	}

	private bool IsFriendInRealm(CSteamID friendId)
	{
		try
		{
			if (!SteamFriends.GetFriendGamePlayed(friendId, out FriendGameInfo_t gameInfo)) return false;
			return gameInfo.m_gameID.AppID() == SteamUtils.GetAppID();
		}
		catch (Exception)
		{
			return false;
		}
	}

	private void OnGameLobbyJoinRequested(GameLobbyJoinRequested_t requested)
	{
		if (requested.m_steamIDLobby.m_SteamID == 0) return;

		_pendingJoinedLobbySteamId = requested.m_steamIDLobby.m_SteamID;

		try
		{
			_pendingInviterName = SteamFriends.GetFriendPersonaName(requested.m_steamIDFriend);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] the inviter's name could not be read: {exception.Message}");
			_pendingInviterName = string.Empty;
		}

		try
		{
			SteamAPICall_t joinCall = SteamMatchmaking.JoinLobby(requested.m_steamIDLobby);
			_lobbyEnterCallResult?.Dispose();
			_lobbyEnterCallResult = CallResult<LobbyEnter_t>.Create((entered, _) => HandleLobbyEnter(entered));
			_lobbyEnterCallResult.Set(joinCall);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] the invited lobby could not be joined: {exception.Message}");
			_pendingJoinedLobbySteamId = 0;
		}
	}

	private void HandleLobbyEnter(LobbyEnter_t entered)
	{
		if (_pendingJoinedLobbySteamId == 0 || entered.m_ulSteamIDLobby != _pendingJoinedLobbySteamId) return;

		ulong joinedLobbySteamId = _pendingJoinedLobbySteamId;
		_pendingJoinedLobbySteamId = 0;

		string inviterName = _pendingInviterName;
		_pendingInviterName = string.Empty;

		if ((int)entered.m_EChatRoomEnterResponse != (int)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
		{
			GameLog.LogError("[Steam] the invited lobby refused the entry, so the invitation names no lobby this screen can join");
			return;
		}

		string lobbyId = joinedLobbySteamId.ToString(System.Globalization.CultureInfo.InvariantCulture);

		GameLog.LogToConsole($"[Steam] an invitation was accepted for Steam lobby {lobbyId}");
		LobbyInviteAccepted?.Invoke(new SteamLobbyInvite(lobbyId, inviterName));
	}

	public string UnavailableExplanation
	{
		get
		{
			if (_initialized) return string.Empty;

			return UnavailableReason switch
			{
				SteamUnavailableReason.SteamClientNotRunning => TranslationServer.Translate("Steam is not running, so Realm cannot use your Steam account or invite friends. Start the Steam client and reopen the game."),
				SteamUnavailableReason.NativeLibraryMissing => TranslationServer.Translate("This build does not include the Steamworks library, so Steam features are unavailable. Start a Steam build."),
				SteamUnavailableReason.NativeLibraryMismatch => TranslationServer.Translate("The Steamworks library in this build does not match the game, so Steam features are unavailable. Start a current Steam build."),
				SteamUnavailableReason.SteamRejectedThisProcess => TranslationServer.Translate("Steam did not accept this copy of the game, so Steam features are unavailable. Start the game from your Steam library."),
				_ => TranslationServer.Translate("Steamworks is not available in this build, so Steam features are unavailable. Start the game through Steam.")
			};
		}
	}

	public string UserName
	{
		get
		{
			if (!_initialized) return string.Empty;

			try
			{
				return SteamFriends.GetPersonaName();
			}
			catch (Exception exception)
			{
				GameLog.LogError($"[Steam] the persona name could not be read: {exception.Message}");
				return string.Empty;
			}
		}
	}

	public bool HasSupporterFlair
	{
		get
		{
			if (!_initialized) return false;

			uint cosmeticAppId = SteamApplicationIds.SupporterFlairDlcAppId;
			if (cosmeticAppId == 0) return false;

			try
			{
				return SteamApps.BIsSubscribedApp(new AppId_t(cosmeticAppId));
			}
			catch (Exception exception)
			{
				GameLog.LogError($"[Steam] the supporter flair's ownership could not be read: {exception.Message}");
				return false;
			}
		}
	}

	public ulong SteamId
	{
		get
		{
			if (!_initialized) return 0;

			try
			{
				return SteamUser.GetSteamID().m_SteamID;
			}
			catch (Exception exception)
			{
				GameLog.LogError($"[Steam] this player's Steam id could not be read: {exception.Message}");
				return 0;
			}
		}
	}

	public Texture2D? PlayerAvatar
	{
		get
		{
			if (!_initialized) return null;

			ulong steamId = SteamId;
			if (steamId == 0) return null;
			if (_avatarTexture != null && _avatarTextureSteamId == steamId) return _avatarTexture;

			try
			{
				int avatarHandle = SteamFriends.GetLargeFriendAvatar(new CSteamID(steamId));
				if (avatarHandle <= 0) return _avatarTexture;
				if (!SteamUtils.GetImageSize(avatarHandle, out uint width, out uint height) || width == 0 || height == 0) return _avatarTexture;

				var pixels = new byte[width * height * 4];
				if (!SteamUtils.GetImageRGBA(avatarHandle, pixels, pixels.Length)) return _avatarTexture;

				var image = Image.CreateFromData((int)width, (int)height, false, Image.Format.Rgba8, pixels);
				_avatarTexture = ImageTexture.CreateFromImage(image);
				_avatarTextureSteamId = steamId;
				return _avatarTexture;
			}
			catch (Exception exception)
			{
				GameLog.LogError($"[Steam] this player's avatar could not be read: {exception.Message}");
				return _avatarTexture;
			}
		}
	}

	public Texture2D? GetAvatar(ulong steamId)
	{
		if (!_initialized || steamId == 0) return null;
		if (_personaAvatars.TryGetValue(steamId, out Texture2D? cachedAvatar)) return cachedAvatar;

		try
		{
			int avatarHandle = SteamFriends.GetLargeFriendAvatar(new CSteamID(steamId));
			if (avatarHandle <= 0) return null;
			if (!SteamUtils.GetImageSize(avatarHandle, out uint width, out uint height) || width == 0 || height == 0) return null;

			var pixels = new byte[width * height * 4];
			if (!SteamUtils.GetImageRGBA(avatarHandle, pixels, pixels.Length)) return null;

			var image = Image.CreateFromData((int)width, (int)height, false, Image.Format.Rgba8, pixels);
			var texture = ImageTexture.CreateFromImage(image);
			_personaAvatars[steamId] = texture;
			return texture;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] the avatar for {steamId} could not be read: {exception.Message}");
			return null;
		}
	}

	public bool IsFriend(ulong steamId)
	{
		if (!_initialized || steamId == 0) return false;

		try
		{
			return SteamFriends.HasFriend(new CSteamID(steamId), EFriendFlags.k_EFriendFlagImmediate);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] whether {steamId} is a friend could not be read: {exception.Message}");
			return false;
		}
	}

	public bool OpenAddFriendDialog(ulong steamId)
	{
		if (!_initialized || steamId == 0) return false;

		ulong ownSteamId = SteamId;
		if (ownSteamId != 0 && ownSteamId == steamId) return false;

		try
		{
			if (!SteamUtils.IsOverlayEnabled())
			{
				GameLog.LogError("[Steam] the Steam overlay is disabled for this game, so the add-friend dialog will not be shown");
			}

			SteamFriends.ActivateGameOverlayToUser(FriendDialogAddFriend, new CSteamID(steamId));
			GameLog.LogToConsole($"[Steam] asked Steam to add {steamId} as a friend");
			return true;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] Steam's add-friend dialog for {steamId} could not be opened: {exception.Message}");
			return false;
		}
	}

	public bool OpenFullGameStorePage()
	{
		if (!CanOpenStorePage) return false;

		try
		{
			SteamFriends.ActivateGameOverlayToStore(new AppId_t(SteamApplicationIds.FullGameAppId), EOverlayToStoreFlag.k_EOverlayToStoreFlag_None);
			return true;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] the store overlay could not be opened: {exception.Message}");
			return false;
		}
	}

	public bool OpenSteamPage(string? url)
	{
		if (string.IsNullOrWhiteSpace(url)) return false;

		if (IsSteamUrl(url) && TryOpenInSteamClient(url)) return true;

		return TryOpenInBrowser(url);
	}

	private static bool IsSteamUrl(string url)
	{
		if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return false;

		string host = uri.Host;
		return host.Equals("steamcommunity.com", StringComparison.OrdinalIgnoreCase)
		       || host.EndsWith(".steamcommunity.com", StringComparison.OrdinalIgnoreCase)
		       || host.Equals("steampowered.com", StringComparison.OrdinalIgnoreCase)
		       || host.EndsWith(".steampowered.com", StringComparison.OrdinalIgnoreCase);
	}

	private bool TryOpenInSteamClient(string url)
	{
		if (!_initialized) return false;

		try
		{
			if (SteamUtils.IsOverlayEnabled())
			{
				SteamFriends.ActivateGameOverlayToWebPage(url, EActivateGameOverlayToWebPageMode.k_EActivateGameOverlayToWebPageMode_Default);
				return true;
			}
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] the overlay could not open {url}: {exception.Message}");
		}

		try
		{
			Error error = OS.ShellOpen($"steam://openurl/{url}");
			if (error == Error.Ok) return true;

			GameLog.LogError($"[Steam] the Steam client could not open {url} through the steam:// protocol: {error}");
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] the Steam client could not open {url} through the steam:// protocol: {exception.Message}");
		}

		return false;
	}

	private static bool TryOpenInBrowser(string url)
	{
		try
		{
			Error error = OS.ShellOpen(url);
			if (error == Error.Ok) return true;

			GameLog.LogError($"[Steam] {url} could not be opened in the system browser: {error}");
			return false;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] {url} could not be opened in the system browser: {exception.Message}");
			return false;
		}
	}
}
