using System;
using Godot;
using Steamworks;

namespace Realm.Client.Services;

public readonly record struct SteamLifetimeRecord(int MatchesPlayed, int MatchesWon, int MatchesLost);

public readonly record struct SteamLeaderboardRow(ulong SteamId, int Rank, int Score, bool IsLocalPlayer);

public readonly record struct SteamLeaderboardPage(SteamLeaderboardRow[] Rows, int LocalPlayerRank, bool FriendsOnly);

public partial class SteamService
{
	public const string GameStatPrefix = "realm_";

	public const string MatchesPlayedStat = GameStatPrefix + "matches_played";

	public const string MatchesWonStat = GameStatPrefix + "matches_won";

	public const string MatchesLostStat = GameStatPrefix + "matches_lost";

	public const string WinsLeaderboardName = GameStatPrefix + "lifetime_wins";

	private const int MaximumLeaderboardRows = 25;

	private SteamAPICall_t _winsLeaderboardCall;

	private CallResult<LeaderboardFindResult_t>? _winsLeaderboardFindResult;

	private Action<SteamLeaderboardPage?>? _pendingLeaderboardReply;

	private bool _pendingLeaderboardFriendsOnly;

	private SteamLeaderboard_t _winsLeaderboard;

	private bool _winsLeaderboardFound;

	private bool _leaderboardUploadRequested;

	private CallResult<LeaderboardScoreUploaded_t>? _leaderboardUploadResult;

	private CallResult<LeaderboardScoresDownloaded_t>? _leaderboardEntriesResult;

	private SteamLeaderboardEntries_t _downloadedEntries;

	private int _downloadedEntryCount;

	private int _downloadedLocalRank;

	private readonly SteamLeaderboardRow[] _downloadedRows = new SteamLeaderboardRow[MaximumLeaderboardRows];

	public bool IsLifetimeRecordAvailable => _initialized && _lifetimeRecordLoaded;

	private bool _lifetimeRecordLoaded;

	private bool _lifetimeRecordAnswered;

	private void RequestLifetimeStats()
	{
		if (!_initialized || _lifetimeRecordAnswered) return;

		_lifetimeRecordAnswered = true;

		try
		{
			if (!SteamUserStats.RequestCurrentStats())
			{
				GameLog.LogToConsole("[Steam] this player's stats could not be requested yet; they are read again on the next session");
				return;
			}

			_lifetimeRecordLoaded = true;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] this player's stats could not be requested: {exception.Message}");
		}
	}

	public bool RecordMatchResult(bool victory)
	{
		if (!_initialized) return false;

		RequestLifetimeStats();

		try
		{
			if (!SteamUserStats.GetStat(MatchesPlayedStat, out int played))
			{
				GameLog.LogToConsole($"[Steam] this player's match record could not be read, so the result was not stored");
				return false;
			}

			SteamUserStats.GetStat(MatchesWonStat, out int won);
			SteamUserStats.GetStat(MatchesLostStat, out int lost);

			if (!SteamUserStats.SetStat(MatchesPlayedStat, played + 1)) return false;
			if (!SteamUserStats.SetStat(victory ? MatchesWonStat : MatchesLostStat, (victory ? won : lost) + 1)) return false;

			if (!SteamUserStats.StoreStats())
			{
				GameLog.LogToConsole("[Steam] this match's result could not be stored; Steam keeps it and the next store retries");
				return false;
			}

			RequestWinsLeaderboardUpload(victory ? won + 1 : won);
			GameLog.LogToConsole($"[Steam] match record stored: {(victory ? "won" : "lost")}, {played + 1} played");
			return true;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] this match's result could not be recorded: {exception.Message}");
			return false;
		}
	}

	public bool TryReadLifetimeRecord(out SteamLifetimeRecord record)
	{
		record = default;
		if (!_initialized) return false;

		RequestLifetimeStats();
		if (!_lifetimeRecordLoaded) return false;

		try
		{
			if (!SteamUserStats.GetStat(MatchesPlayedStat, out int played)) return false;
			SteamUserStats.GetStat(MatchesWonStat, out int won);
			SteamUserStats.GetStat(MatchesLostStat, out int lost);

			record = new SteamLifetimeRecord(played, won, lost);
			return true;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] this player's match record could not be read: {exception.Message}");
			return false;
		}
	}

	public string GetPersonaName(ulong steamId)
	{
		if (!_initialized || steamId == 0) return string.Empty;

		try
		{
			return SteamFriends.GetFriendPersonaName(new CSteamID(steamId));
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] the persona name of {steamId} could not be read: {exception.Message}");
			return string.Empty;
		}
	}

	public void OpenOwnSteamProfile()
	{
		if (!_initialized) return;

		try
		{
			SteamFriends.ActivateGameOverlayToUser("steamid", SteamUser.GetSteamID());
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] the profile overlay could not be opened: {exception.Message}");
		}
	}

	public void RequestWinsLeaderboard(bool friendsOnly, Action<SteamLeaderboardPage?> onLoaded)
	{
		if (!_initialized)
		{
			onLoaded(null);
			return;
		}

		_pendingLeaderboardReply = onLoaded;
		_pendingLeaderboardFriendsOnly = friendsOnly;

		if (_winsLeaderboardFound)
		{
			DownloadWinsLeaderboard();
			return;
		}

		try
		{
			_winsLeaderboardFindResult?.Dispose();
			_winsLeaderboardFindResult = CallResult<LeaderboardFindResult_t>.Create(OnWinsLeaderboardFound);
			_winsLeaderboardCall = SteamUserStats.FindOrCreateLeaderboard(WinsLeaderboardName,
				ELeaderboardSortMethod.k_ELeaderboardSortMethodDescending,
				ELeaderboardDisplayType.k_ELeaderboardDisplayTypeNumeric);
			_winsLeaderboardFindResult.Set(_winsLeaderboardCall);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] the wins leaderboard could not be found: {exception.Message}");
			CompleteLeaderboardRequest(null);
		}
	}

	private void OnWinsLeaderboardFound(LeaderboardFindResult_t result, bool ioFailure)
	{
		if (ioFailure || result.m_hSteamLeaderboard.m_SteamLeaderboard == 0)
		{
			GameLog.LogToConsole("[Steam] the wins leaderboard is not available, so no board is shown");
			CompleteLeaderboardRequest(null);
			return;
		}

		_winsLeaderboard = result.m_hSteamLeaderboard;
		_winsLeaderboardFound = true;
		DownloadWinsLeaderboard();
	}

	private void DownloadWinsLeaderboard()
	{
		try
		{
			_leaderboardEntriesResult?.Dispose();
			_leaderboardEntriesResult = CallResult<LeaderboardScoresDownloaded_t>.Create(OnWinsLeaderboardDownloaded);

			ELeaderboardDataRequest request = _pendingLeaderboardFriendsOnly
				? ELeaderboardDataRequest.k_ELeaderboardDataRequestFriends
				: ELeaderboardDataRequest.k_ELeaderboardDataRequestGlobal;

			SteamAPICall_t call = SteamUserStats.DownloadLeaderboardEntries(_winsLeaderboard, request, 1, MaximumLeaderboardRows);
			_leaderboardEntriesResult.Set(call);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Steam] the wins leaderboard could not be read: {exception.Message}");
			CompleteLeaderboardRequest(null);
		}
	}

	private void OnWinsLeaderboardDownloaded(LeaderboardScoresDownloaded_t result, bool ioFailure)
	{
		if (ioFailure)
		{
			GameLog.LogToConsole("[Steam] the wins leaderboard did not answer, so no board is shown");
			CompleteLeaderboardRequest(null);
			return;
		}

		_downloadedEntries = result.m_hSteamLeaderboardEntries;
		_downloadedEntryCount = Math.Min((int)result.m_cEntryCount, MaximumLeaderboardRows);
		_downloadedLocalRank = 0;

		ulong localSteamId = SteamId;
		var details = new int[0];

		for (int index = 0; index < _downloadedEntryCount; index++)
		{
			if (!SteamUserStats.GetDownloadedLeaderboardEntry(_downloadedEntries, index, out LeaderboardEntry_t entry, details, 0))
			{
				_downloadedEntryCount = index;
				break;
			}

			ulong steamId = entry.m_steamIDUser.m_SteamID;
			bool isLocalPlayer = steamId == localSteamId && localSteamId != 0;
			if (isLocalPlayer) _downloadedLocalRank = entry.m_nGlobalRank;

			_downloadedRows[index] = new SteamLeaderboardRow(steamId, entry.m_nGlobalRank, entry.m_nScore, isLocalPlayer);
		}

		var rows = new SteamLeaderboardRow[_downloadedEntryCount];
		Array.Copy(_downloadedRows, rows, _downloadedEntryCount);

		CompleteLeaderboardRequest(new SteamLeaderboardPage(rows, _downloadedLocalRank, _pendingLeaderboardFriendsOnly));
	}

	private void CompleteLeaderboardRequest(SteamLeaderboardPage? page)
	{
		Action<SteamLeaderboardPage?>? reply = _pendingLeaderboardReply;
		_pendingLeaderboardReply = null;
		reply?.Invoke(page);
	}

	private void RequestWinsLeaderboardUpload(int wins)
	{
		if (_leaderboardUploadRequested || !_winsLeaderboardFound) return;

		_leaderboardUploadRequested = true;

		try
		{
			_leaderboardUploadResult?.Dispose();
			_leaderboardUploadResult = CallResult<LeaderboardScoreUploaded_t>.Create(OnWinsLeaderboardUploaded);

			SteamAPICall_t call = SteamUserStats.UploadLeaderboardScore(_winsLeaderboard,
				ELeaderboardUploadScoreMethod.k_ELeaderboardUploadScoreMethodKeepBest, wins, null, 0);
			_leaderboardUploadResult.Set(call);
		}
		catch (Exception exception)
		{
			_leaderboardUploadRequested = false;
			GameLog.LogError($"[Steam] this player's wins could not be sent to the leaderboard: {exception.Message}");
		}
	}

	private void OnWinsLeaderboardUploaded(LeaderboardScoreUploaded_t result, bool ioFailure)
	{
		_leaderboardUploadRequested = false;

		if (ioFailure)
		{
			GameLog.LogToConsole("[Steam] this player's wins did not reach the leaderboard; it catches up when the next match is recorded");
			return;
		}

		GameLog.LogToConsole($"[Steam] lifetime wins {result.m_nScore} are on the leaderboard at rank {result.m_nGlobalRankNew}");
	}
}
