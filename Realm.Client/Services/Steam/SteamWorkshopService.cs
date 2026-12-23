using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Realm.Shared.Distribution;
using Realm.Shared.Metadata;
using Realm.Shared.Services;
using Realm.Shared.Steam;
using Steamworks;

namespace Realm.Client.Services.Steam;

public readonly record struct WorkshopMapEntry(
	ulong PublishedFileId,
	string Title,
	string Description,
	ulong AuthorSteamId,
	WorkshopMapMetadata Identity,
	int FileSizeBytes,
	uint VotesUp,
	uint VotesDown,
	uint TimeCreated,
	uint TimeUpdated,
	bool IsBanned,
	string PreviewUrl,
	ERemoteStoragePublishedFileVisibility Visibility,
	float Score,
	string[] Tags,
	bool AcceptedForUse)
{
	public bool IsVisible => !IsBanned;
}

public readonly record struct WorkshopPublishProgress(float Fraction, string Stage);

public readonly record struct WorkshopPublishResult(bool Success, ulong PublishedFileId, string FailureReason, bool NeedsLegalAgreement);

public readonly record struct WorkshopUserVote(bool VotedUp, bool VotedDown);

public static class SteamWorkshopService
{
	public const string MapNameTagKey = "mapName";

	public const string GameBuildTagKey = "build";

	public const string GreenlitTagKey = "greenlit";

	public const string GreenlitTagValue = "1";

	public const uint ResultsPerPage = 50;

	public const uint BrowsePageCount = 4;

	private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(60);

	private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(30);

	private const uint MaximumMetadataBytes = 8192;

	private const uint MaximumPreviewUrlBytes = 2048;

	private const int MaximumDescriptionBytes = 8000;

	public static bool IsAvailable => GameContext.Steam.IsAvailable;

	private static AppId_t ConsumerAppId => new(GameContext.Steam.AppId);

	private static bool IsRealmWorkshopApp(uint appId)
	{
		if (appId == 0) return false;
		if (appId == GameContext.Steam.AppId) return true;
		return appId == SteamApplicationIds.DemoAppId || appId == SteamApplicationIds.FullGameAppId;
	}

	private static uint[] WorkshopCreatorAppIds()
	{
		uint current = GameContext.Steam.AppId;
		var ids = new List<uint>();
		if (current != 0) ids.Add(current);
		if (current == SteamApplicationIds.FullGameAppId && SteamApplicationIds.DemoAppId != 0 && !ids.Contains(SteamApplicationIds.DemoAppId))
		{
			ids.Add(SteamApplicationIds.DemoAppId);
		}

		return ids.ToArray();
	}

	private static uint[] WorkshopContentAppIds()
	{
		var ids = new List<uint>();
		uint current = GameContext.Steam.AppId;
		if (current != 0) ids.Add(current);
		if (SteamApplicationIds.DemoAppId != 0 && !ids.Contains(SteamApplicationIds.DemoAppId)) ids.Add(SteamApplicationIds.DemoAppId);
		if (SteamApplicationIds.FullGameAppId != 0 && !ids.Contains(SteamApplicationIds.FullGameAppId)) ids.Add(SteamApplicationIds.FullGameAppId);
		return ids.ToArray();
	}

	public static async Task<WorkshopPublishResult> PublishAsync(
		string contentFolder,
		string? previewImagePath,
		string title,
		string description,
		WorkshopMapMetadata identity,
		ERemoteStoragePublishedFileVisibility visibility,
		ulong existingPublishedFileId,
		string changeNote,
		bool greenlit,
		Action<WorkshopPublishProgress>? progressCallback,
		CancellationToken cancellationToken)
	{
		if (!IsAvailable) return Failed(GameContext.Steam.UnavailableExplanation);
		if (!Directory.Exists(contentFolder)) return Failed($"The folder to publish does not exist: {contentFolder}");
		if (Encoding.UTF8.GetByteCount(description) > MaximumDescriptionBytes) return Failed($"The map description is too long for Steam: it may use at most {MaximumDescriptionBytes} bytes.");

		ulong publishedFileId = existingPublishedFileId;
		bool needsLegalAgreement = false;
		if (publishedFileId == 0)
		{
			progressCallback?.Invoke(new WorkshopPublishProgress(0f, "Creating the Workshop item..."));
			CreateItemResult_t created = await CreateItemAsync(cancellationToken);
			if (created.m_eResult != EResult.k_EResultOK)
			{
				return new WorkshopPublishResult(false, 0, DescribeResult(created.m_eResult), created.m_bUserNeedsToAcceptWorkshopLegalAgreement);
			}

			publishedFileId = created.m_nPublishedFileId.m_PublishedFileId;
			needsLegalAgreement = created.m_bUserNeedsToAcceptWorkshopLegalAgreement;
			if (needsLegalAgreement) SteamUGC.ShowWorkshopEULA();
		}

		UGCUpdateHandle_t updateHandle = SteamUGC.StartItemUpdate(ConsumerAppId, new PublishedFileId_t(publishedFileId));
		if (updateHandle == UGCUpdateHandle_t.Invalid)
		{
			return new WorkshopPublishResult(false, publishedFileId, "Steam refused to start an update for this item.", false);
		}

		SteamUGC.SetItemTitle(updateHandle, title);
		SteamUGC.SetItemDescription(updateHandle, description);
		SteamUGC.SetItemContent(updateHandle, contentFolder);
		SteamUGC.SetItemMetadata(updateHandle, identity.ToJson());
		SteamUGC.SetItemVisibility(updateHandle, visibility);

		if (!string.IsNullOrEmpty(previewImagePath) && File.Exists(previewImagePath))
		{
			SteamUGC.SetItemPreview(updateHandle, previewImagePath);
		}

		List<string> tags = CollectWorkshopTags(contentFolder);
		SteamUGC.SetItemTags(updateHandle, tags, false);
		SteamUGC.AddItemKeyValueTag(updateHandle, MapNameTagKey, identity.MapName);
		if (!string.IsNullOrEmpty(identity.GameBuildNumber)) SteamUGC.AddItemKeyValueTag(updateHandle, GameBuildTagKey, identity.GameBuildNumber);
		if (greenlit) SteamUGC.AddItemKeyValueTag(updateHandle, GreenlitTagKey, GreenlitTagValue);

		SubmitItemUpdateResult_t submitted = await SubmitItemUpdateAsync(updateHandle, changeNote, progressCallback, cancellationToken);
		bool agreementStillUnaccepted = needsLegalAgreement || submitted.m_bUserNeedsToAcceptWorkshopLegalAgreement;
		if (submitted.m_eResult != EResult.k_EResultOK)
		{
			if (submitted.m_bUserNeedsToAcceptWorkshopLegalAgreement) SteamUGC.ShowWorkshopEULA();
			return new WorkshopPublishResult(false, publishedFileId, DescribeResult(submitted.m_eResult), agreementStillUnaccepted);
		}

		if (agreementStillUnaccepted)
		{
			SteamUGC.ShowWorkshopEULA();
			return new WorkshopPublishResult(false, publishedFileId, "Steam has the map and keeps it hidden until you accept the Workshop legal agreement.", true);
		}

		return new WorkshopPublishResult(true, publishedFileId, string.Empty, false);
	}

	public static async Task<WorkshopMapEntry?> GetItemAsync(ulong publishedFileId, CancellationToken cancellationToken)
	{
		if (!IsAvailable || publishedFileId == 0) return null;

		var ids = new[] { new PublishedFileId_t(publishedFileId) };
		UGCQueryHandle_t handle = SteamUGC.CreateQueryUGCDetailsRequest(ids, 1);
		if (handle == UGCQueryHandle_t.Invalid) return null;

		var entries = await RunQueryAsync(handle, cancellationToken);
		return entries.Count > 0 ? entries[0] : null;
	}

	public static async Task<WorkshopUserVote?> GetUserVoteAsync(ulong publishedFileId, CancellationToken cancellationToken)
	{
		if (!IsAvailable || publishedFileId == 0) return null;

		var pending = new TaskCompletionSource<GetUserItemVoteResult_t>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var call = new WorkshopCall<GetUserItemVoteResult_t>(pending, result => pending.TrySetResult(result));

		SteamAPICall_t apiCall = SteamUGC.GetUserItemVote(new PublishedFileId_t(publishedFileId));
		if (!call.Track(apiCall)) return null;

		try
		{
			GetUserItemVoteResult_t result = await WithTimeout(pending.Task, CallTimeout, cancellationToken).ConfigureAwait(true);
			if (result.m_eResult != EResult.k_EResultOK) return null;

			return new WorkshopUserVote(result.m_bVotedUp, result.m_bVotedDown);
		}
		catch (TimeoutException)
		{
			return null;
		}
	}

	public static async Task<bool> SetUserVoteAsync(ulong publishedFileId, bool voteUp, CancellationToken cancellationToken)
	{
		if (!IsAvailable || publishedFileId == 0) return false;

		var pending = new TaskCompletionSource<SetUserItemVoteResult_t>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var call = new WorkshopCall<SetUserItemVoteResult_t>(pending, result => pending.TrySetResult(result));

		SteamAPICall_t apiCall = SteamUGC.SetUserItemVote(new PublishedFileId_t(publishedFileId), voteUp);
		if (!call.Track(apiCall)) return false;

		try
		{
			SetUserItemVoteResult_t result = await WithTimeout(pending.Task, CallTimeout, cancellationToken).ConfigureAwait(true);
			if (result.m_eResult != EResult.k_EResultOK)
			{
				GameLog.LogError($"[SteamWorkshop] Steam refused the vote on item {publishedFileId}: {DescribeResult(result.m_eResult)}");
				return false;
			}

			return true;
		}
		catch (TimeoutException)
		{
			return false;
		}
	}

	public static async Task<IReadOnlyList<WorkshopMapEntry>> BrowseAsync(string? searchText, uint pageCount, CancellationToken cancellationToken)
	{
		if (!IsAvailable) return Array.Empty<WorkshopMapEntry>();

		var entriesById = new Dictionary<ulong, WorkshopMapEntry>();
		foreach (uint creatorAppId in WorkshopCreatorAppIds())
		{
			for (uint page = 1; page <= Math.Max(1, pageCount); page++)
			{
				UGCQueryHandle_t handle = SteamUGC.CreateQueryAllUGCRequest(
					searchText == null ? EUGCQuery.k_EUGCQuery_RankedByPublicationDate : EUGCQuery.k_EUGCQuery_RankedByTextSearch,
					EUGCMatchingUGCType.k_EUGCMatchingUGCType_Items,
					new AppId_t(creatorAppId),
					ConsumerAppId,
					page);

				if (handle == UGCQueryHandle_t.Invalid) break;

				if (!string.IsNullOrWhiteSpace(searchText)) SteamUGC.SetSearchText(handle, searchText);

				var pageEntries = await RunQueryAsync(handle, cancellationToken);
				foreach (WorkshopMapEntry entry in pageEntries.Where(entry => entry.IsVisible))
				{
					entriesById[entry.PublishedFileId] = entry;
				}

				if (pageEntries.Count < ResultsPerPage) break;
			}
		}

		return OrderByScore(entriesById.Values);
	}

	public static async Task<IReadOnlyList<WorkshopMapEntry>> BrowseByAuthorAsync(ulong creatorSteamId, uint maximumCount, CancellationToken cancellationToken)
	{
		if (!IsAvailable || creatorSteamId == 0) return Array.Empty<WorkshopMapEntry>();

		UGCQueryHandle_t handle = SteamUGC.CreateQueryUserUGCRequest(
			new AccountID_t((uint)(creatorSteamId & 0xFFFFFFFF)),
			EUserUGCList.k_EUserUGCList_Published,
			EUGCMatchingUGCType.k_EUGCMatchingUGCType_Items,
			EUserUGCListSortOrder.k_EUserUGCListSortOrder_CreationOrderDesc,
			ConsumerAppId,
			ConsumerAppId,
			1);

		if (handle == UGCQueryHandle_t.Invalid) return Array.Empty<WorkshopMapEntry>();

		SteamUGC.SetReturnTotalOnly(handle, false);
		IReadOnlyList<WorkshopMapEntry> entries = await RunQueryAsync(handle, cancellationToken);
		return OrderByScore(entries.Where(entry => entry.IsVisible))
			.Take((int)Math.Max(1, maximumCount))
			.ToList();
	}

	public static async Task<IReadOnlyList<WorkshopMapEntry>> BrowseFollowedCreatorsAsync(uint pageCount, CancellationToken cancellationToken)
	{
		if (!IsAvailable) return Array.Empty<WorkshopMapEntry>();

		ulong ownSteamId = GameContext.Steam.SteamId;
		if (ownSteamId == 0) return Array.Empty<WorkshopMapEntry>();

		var entriesById = new Dictionary<ulong, WorkshopMapEntry>();
		foreach (uint creatorAppId in WorkshopCreatorAppIds())
		{
			for (uint page = 1; page <= Math.Max(1, pageCount); page++)
			{
				UGCQueryHandle_t handle = SteamUGC.CreateQueryUserUGCRequest(
					new AccountID_t((uint)(ownSteamId & 0xFFFFFFFF)),
					EUserUGCList.k_EUserUGCList_Followed,
					EUGCMatchingUGCType.k_EUGCMatchingUGCType_Items,
					EUserUGCListSortOrder.k_EUserUGCListSortOrder_VoteScoreDesc,
					new AppId_t(creatorAppId),
					ConsumerAppId,
					page);

				if (handle == UGCQueryHandle_t.Invalid) break;

				var pageEntries = await RunQueryAsync(handle, cancellationToken);
				foreach (WorkshopMapEntry entry in pageEntries.Where(entry => entry.IsVisible))
				{
					entriesById[entry.PublishedFileId] = entry;
				}

				if (pageEntries.Count < ResultsPerPage) break;
			}
		}

		return OrderByScore(entriesById.Values);
	}

	public static async Task<WorkshopMapEntry?> FindByMapNameAsync(string mapName, CancellationToken cancellationToken)
	{
		if (!IsAvailable || string.IsNullOrWhiteSpace(mapName)) return null;

		string normalizedName = NormalizeMapName(mapName);
		var entries = await BrowseAsync(mapName, BrowsePageCount, cancellationToken);

		WorkshopMapEntry match = entries
			.Where(entry => MatchesMapName(entry, normalizedName))
			.OrderByDescending(entry => entry.TimeUpdated)
			.FirstOrDefault();
		return match.PublishedFileId == 0 ? null : match;
	}

	public static async Task<WorkshopMapEntry?> FindOwnedByMapNameAsync(string mapName, ulong authorSteamId, CancellationToken cancellationToken)
	{
		if (!IsAvailable || authorSteamId == 0 || string.IsNullOrWhiteSpace(mapName)) return null;

		string normalizedName = NormalizeMapName(mapName);
		IReadOnlyList<WorkshopMapEntry> entries = await ReadPublishedByAccountAsync(authorSteamId, BrowsePageCount, cancellationToken);

		WorkshopMapEntry match = entries
			.Where(entry => !entry.IsBanned)
			.Where(entry => entry.AuthorSteamId == authorSteamId)
			.Where(entry => MatchesMapName(entry, normalizedName))
			.OrderByDescending(entry => entry.TimeUpdated)
			.FirstOrDefault();
		return match.PublishedFileId == 0 ? null : match;
	}

	private static async Task<IReadOnlyList<WorkshopMapEntry>> ReadPublishedByAccountAsync(ulong accountSteamId, uint pageCount, CancellationToken cancellationToken)
	{
		var entries = new List<WorkshopMapEntry>();
		for (uint page = 1; page <= Math.Max(1, pageCount); page++)
		{
			UGCQueryHandle_t handle = SteamUGC.CreateQueryUserUGCRequest(
				new AccountID_t((uint)(accountSteamId & 0xFFFFFFFF)),
				EUserUGCList.k_EUserUGCList_Published,
				EUGCMatchingUGCType.k_EUGCMatchingUGCType_Items,
				EUserUGCListSortOrder.k_EUserUGCListSortOrder_CreationOrderDesc,
				ConsumerAppId,
				ConsumerAppId,
				page);

			if (handle == UGCQueryHandle_t.Invalid) break;

			var pageEntries = await RunQueryAsync(handle, cancellationToken);
			entries.AddRange(pageEntries);

			if (pageEntries.Count < ResultsPerPage) break;
		}

		return entries;
	}

	public static async Task<WorkshopMapEntry?> FindSubscribedByMapNameAsync(string mapName, CancellationToken cancellationToken)
	{
		if (!IsAvailable || string.IsNullOrWhiteSpace(mapName)) return null;

		string normalizedName = NormalizeMapName(mapName);
		ulong[] subscribedIds = GetSubscribedItemIds();
		if (subscribedIds.Length == 0) return null;

		var entries = new List<WorkshopMapEntry>();
		foreach (ulong[] batch in Batch(subscribedIds, ResultsPerPage))
		{
			UGCQueryHandle_t handle = SteamUGC.CreateQueryUGCDetailsRequest(batch.Select(id => new PublishedFileId_t(id)).ToArray(), (uint)batch.Length);
			if (handle == UGCQueryHandle_t.Invalid) continue;
			entries.AddRange(await RunQueryAsync(handle, cancellationToken));
		}

		WorkshopMapEntry match = entries
			.Where(entry => MatchesMapName(entry, normalizedName))
			.OrderByDescending(entry => entry.TimeUpdated)
			.FirstOrDefault();
		return match.PublishedFileId == 0 ? null : match;
	}

	public static async Task<bool> InstallAsync(ulong publishedFileId, Action<float>? progressCallback, CancellationToken cancellationToken)
	{
		if (!IsAvailable || publishedFileId == 0) return false;

		var id = new PublishedFileId_t(publishedFileId);
		bool subscribed = GetSubscribedItemIds().Contains(publishedFileId);
		if (!subscribed) subscribed = await SubscribeAsync(id, cancellationToken);
		if (!subscribed)
		{
			GameLog.LogError($"[SteamWorkshop] Steam did not accept the subscription to item {publishedFileId}.");
			return false;
		}

		if (!IsInstalled(publishedFileId))
		{
			var downloadResult = new TaskCompletionSource<EResult>(TaskCreationOptions.RunContinuationsAsynchronously);
			using Callback<DownloadItemResult_t> downloadCallback = Callback<DownloadItemResult_t>.Create(result =>
			{
				if (result.m_nPublishedFileId.m_PublishedFileId != publishedFileId) return;
				if (!IsRealmWorkshopApp(result.m_unAppID.m_AppId)) return;
				downloadResult.TrySetResult(result.m_eResult);
			});

			if (!SteamUGC.DownloadItem(id, true))
			{
				GameLog.LogError($"[SteamWorkshop] Steam refused to download item {publishedFileId}.");
				return false;
			}

			long downloadDeadline = System.Environment.TickCount64 + (long)DownloadTimeout.TotalMilliseconds;
			while (!IsInstalled(publishedFileId))
			{
				cancellationToken.ThrowIfCancellationRequested();

				if (downloadResult.Task.IsCompleted && downloadResult.Task.Result != EResult.k_EResultOK)
				{
					GameLog.LogError($"[SteamWorkshop] Steam could not download item {publishedFileId}: {DescribeResult(downloadResult.Task.Result)}");
					return false;
				}

				if (System.Environment.TickCount64 > downloadDeadline)
				{
					GameLog.LogError($"[SteamWorkshop] Item {publishedFileId} did not finish downloading.");
					return false;
				}

				if (progressCallback != null && SteamUGC.GetItemDownloadInfo(id, out ulong downloaded, out ulong total) && total > 0)
				{
					progressCallback((float)downloaded / total);
				}

				await Task.Delay(200, cancellationToken);
			}
		}

		progressCallback?.Invoke(1f);
		return true;
	}

	public static bool IsSubscribed(ulong publishedFileId)
	{
		if (!IsAvailable || publishedFileId == 0) return false;
		return GetSubscribedItemIds().Contains(publishedFileId);
	}

	public static bool IsInstalled(ulong publishedFileId)
	{
		if (!IsAvailable || publishedFileId == 0) return false;

		string? folder = GetInstalledFolder(publishedFileId);
		if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return false;

		uint state = SteamUGC.GetItemState(new PublishedFileId_t(publishedFileId));
		if ((state & (uint)EItemState.k_EItemStateDownloading) != 0) return false;
		if ((state & (uint)EItemState.k_EItemStateNeedsUpdate) != 0) return false;

		return File.Exists(Path.Combine(folder, "manifest.json"));
	}

	public static string? GetInstalledFolder(ulong publishedFileId)
	{
		if (!IsAvailable || publishedFileId == 0) return null;

		if (SteamUGC.GetItemInstallInfo(new PublishedFileId_t(publishedFileId), out _, out string folder, 1024, out _) && !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder)) return folder;
		return GetWorkshopContentFolder(publishedFileId);
	}

	private static string? GetWorkshopContentFolder(ulong publishedFileId)
	{
		string? folder = GetWorkshopContentDirectory(publishedFileId);
		return folder != null && File.Exists(Path.Combine(folder, "manifest.json")) ? folder : null;
	}

	private static string? GetWorkshopContentDirectory(ulong publishedFileId)
	{
		if (!IsAvailable || publishedFileId == 0) return null;

		foreach (uint appId in WorkshopContentAppIds())
		{
			if (SteamApps.GetAppInstallDir(new AppId_t(appId), out string appFolder, 1024) == 0 || string.IsNullOrWhiteSpace(appFolder)) continue;

			string trimmedAppFolder = appFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			DirectoryInfo? steamAppsDir = Directory.GetParent(trimmedAppFolder)?.Parent;
			if (steamAppsDir == null) continue;

			string folder = Path.Combine(steamAppsDir.FullName, "workshop", "content", appId.ToString(), publishedFileId.ToString());
			if (Directory.Exists(folder)) return folder;
		}

		return null;
	}

	public static string? FindInstalledMapFolder(string mapName, string? version = null)
	{
		if (!IsAvailable || string.IsNullOrWhiteSpace(mapName)) return null;

		string normalizedName = NormalizeMapName(mapName);
		string normalizedVersion = NormalizeVersion(version);
		foreach (ulong itemId in GetSubscribedItemIds())
		{
			string? folder = GetInstalledFolder(itemId);
			if (string.IsNullOrWhiteSpace(folder)) continue;

			string manifestPath = Path.Combine(folder, "manifest.json");
			if (!File.Exists(manifestPath)) continue;

			try
			{
				MapManifest manifest = MapManifest.LoadFromFile(manifestPath);
				string candidateName = !string.IsNullOrWhiteSpace(manifest.MapName) ? manifest.MapName : itemId.ToString();
				if (NormalizeMapName(candidateName) != normalizedName) continue;
				if (normalizedVersion.Length > 0 && !string.Equals(NormalizeVersion(manifest.Version), normalizedVersion, StringComparison.OrdinalIgnoreCase)) continue;
				return folder;
			}
			catch
			{
			}
		}

		return null;
	}

	public static string? FindInstalledManifestPath(string mapName, string? version = null)
	{
		string? folder = FindInstalledMapFolder(mapName, version);
		return string.IsNullOrWhiteSpace(folder) ? null : Path.Combine(folder, "manifest.json");
	}

	public static int RequestSubscribedItemDownloads()
	{
		if (!IsAvailable) return 0;

		int requested = 0;
		foreach (ulong itemId in GetSubscribedItemIds())
		{
			if (IsInstalled(itemId)) continue;

			var id = new PublishedFileId_t(itemId);
			if (SteamUGC.DownloadItem(id, true))
			{
				requested++;
				GameLog.LogToConsole($"[SteamWorkshop] Steam started the download for subscribed item {itemId}.");
			}
			else
			{
				GameLog.LogError($"[SteamWorkshop] Steam refused to download subscribed item {itemId}. State=0x{(uint)SteamUGC.GetItemState(id):X}.");
			}
		}

		return requested;
	}

	public static IReadOnlyList<string> GetInstalledSubscribedFolders()
	{
		if (!IsAvailable) return Array.Empty<string>();

		var folders = new List<string>();
		foreach (ulong itemId in GetSubscribedItemIds())
		{
			string? folder = GetInstalledFolder(itemId);
			if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) continue;
			if (folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) continue;

			folders.Add(folder);
		}

		return folders;
	}

	public static ulong[] GetSubscribedItemIds()
	{
		if (!IsAvailable) return Array.Empty<ulong>();

		uint count = SteamUGC.GetNumSubscribedItems();
		if (count == 0) return Array.Empty<ulong>();

		var ids = new PublishedFileId_t[count];
		uint written = SteamUGC.GetSubscribedItems(ids, count);
		var result = new ulong[written];
		for (uint index = 0; index < written; index++)
		{
			result[index] = ids[index].m_PublishedFileId;
		}

		return result;
	}

	public static async Task<bool> UnsubscribeAsync(ulong publishedFileId)
	{
		if (!IsAvailable || publishedFileId == 0) return false;

		var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var call = new WorkshopCall<RemoteStorageUnsubscribePublishedFileResult_t>(pending);
		SteamAPICall_t apiCall = SteamUGC.UnsubscribeItem(new PublishedFileId_t(publishedFileId));
		if (!call.Track(apiCall)) return false;

		return await WithTimeout(pending.Task, CallTimeout).ConfigureAwait(true);
	}

	public static async Task<bool> UninstallAsync(ulong publishedFileId)
	{
		if (!IsAvailable || publishedFileId == 0) return false;

		string? folder = GetInstalledFolder(publishedFileId) ?? GetWorkshopContentDirectory(publishedFileId);
		bool unsubscribed = await UnsubscribeAsync(publishedFileId);
		if (!unsubscribed)
		{
			GameLog.LogError($"[SteamWorkshop] Steam did not unsubscribe from item {publishedFileId}.");
			return false;
		}

		await WaitForSubscriptionRemovalAsync(publishedFileId);

		if (!string.IsNullOrWhiteSpace(folder))
		{
			await DeleteWorkshopFolderAsync(folder);
			MapFirstUsePinStore.RemoveForDirectory(OS.GetUserDataDir(), folder);
		}

		GameLog.LogToConsole($"[SteamWorkshop] Unsubscribed from item {publishedFileId}.");
		return true;
	}

	private static async Task WaitForSubscriptionRemovalAsync(ulong publishedFileId)
	{
		for (int attempt = 0; attempt < 10; attempt++)
		{
			if (!GetSubscribedItemIds().Contains(publishedFileId)) return;
			await Task.Delay(200).ConfigureAwait(true);
		}
	}

	private static async Task DeleteWorkshopFolderAsync(string folder)
	{
		for (int attempt = 0; attempt < 5; attempt++)
		{
			if (!Directory.Exists(folder)) return;

			if (DirectoryDeletion.TryDelete(folder, out string deletionError))
			{
				GameLog.LogToConsole($"[SteamWorkshop] Removed Workshop folder '{folder}' from disk.");
				return;
			}

			if (attempt == 4)
			{
				GameLog.LogError($"[SteamWorkshop] Could not remove Workshop folder '{folder}'; Steam will remove it later: {deletionError}");
				return;
			}

			await Task.Delay(200).ConfigureAwait(true);
		}
	}

	private static bool Failed(string reason, ulong publishedFileId = 0)
	{
		GameLog.LogError($"[SteamWorkshop] {reason}");
		return false;
	}

	private static WorkshopPublishResult Failed(string reason)
	{
		GameLog.LogError($"[SteamWorkshop] {reason}");
		return new WorkshopPublishResult(false, 0, reason, false);
	}

	private static async Task<CreateItemResult_t> CreateItemAsync(CancellationToken cancellationToken)
	{
		var pending = new TaskCompletionSource<CreateItemResult_t>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var call = new WorkshopCall<CreateItemResult_t>(pending, result => pending.TrySetResult(result));

		SteamAPICall_t apiCall = SteamUGC.CreateItem(ConsumerAppId, EWorkshopFileType.k_EWorkshopFileTypeCommunity);
		if (!call.Track(apiCall))
		{
			return new CreateItemResult_t { m_eResult = EResult.k_EResultFail };
		}

		try
		{
			return await WithTimeout(pending.Task, CallTimeout, cancellationToken).ConfigureAwait(true);
		}
		catch (TimeoutException)
		{
			return new CreateItemResult_t { m_eResult = EResult.k_EResultTimeout };
		}
	}

	private static async Task<SubmitItemUpdateResult_t> SubmitItemUpdateAsync(UGCUpdateHandle_t updateHandle, string changeNote, Action<WorkshopPublishProgress>? progressCallback, CancellationToken cancellationToken)
	{
		var pending = new TaskCompletionSource<SubmitItemUpdateResult_t>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var call = new WorkshopCall<SubmitItemUpdateResult_t>(pending, result => pending.TrySetResult(result));

		SteamAPICall_t apiCall = SteamUGC.SubmitItemUpdate(updateHandle, changeNote);
		if (!call.Track(apiCall))
		{
			return new SubmitItemUpdateResult_t { m_eResult = EResult.k_EResultFail };
		}

		while (!pending.Task.IsCompleted)
		{
			cancellationToken.ThrowIfCancellationRequested();

			if (progressCallback != null)
			{
				EItemUpdateStatus status = SteamUGC.GetItemUpdateProgress(updateHandle, out ulong processed, out ulong total);
				if (status != EItemUpdateStatus.k_EItemUpdateStatusInvalid)
				{
					float fraction = total > 0 ? (float)processed / total : 0f;
					progressCallback(new WorkshopPublishProgress(fraction, DescribeUpdateStatus(status)));
				}
			}

			await Task.Delay(150, cancellationToken);
		}

		return await pending.Task.ConfigureAwait(true);
	}

	private static async Task<bool> SubscribeAsync(PublishedFileId_t publishedFileId, CancellationToken cancellationToken)
	{
		var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var call = new WorkshopCall<RemoteStorageSubscribePublishedFileResult_t>(pending);
		SteamAPICall_t apiCall = SteamUGC.SubscribeItem(publishedFileId);
		if (!call.Track(apiCall)) return false;

		try
		{
			return await WithTimeout(pending.Task, CallTimeout, cancellationToken).ConfigureAwait(true);
		}
		catch (TimeoutException)
		{
			return false;
		}
	}

	private static async Task<IReadOnlyList<WorkshopMapEntry>> RunQueryAsync(UGCQueryHandle_t handle, CancellationToken cancellationToken)
	{
		SteamUGC.SetReturnMetadata(handle, true);
		SteamUGC.SetReturnKeyValueTags(handle, true);
		SteamUGC.SetReturnLongDescription(handle, true);
		SteamUGC.SetAllowCachedResponse(handle, 60);

		var pending = new TaskCompletionSource<SteamUGCQueryCompleted_t>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var call = new WorkshopCall<SteamUGCQueryCompleted_t>(pending, result => pending.TrySetResult(result));

		SteamAPICall_t apiCall = SteamUGC.SendQueryUGCRequest(handle);
		if (!call.Track(apiCall))
		{
			SteamUGC.ReleaseQueryUGCRequest(handle);
			return Array.Empty<WorkshopMapEntry>();
		}

		SteamUGCQueryCompleted_t completed;
		try
		{
			completed = await WithTimeout(pending.Task, CallTimeout, cancellationToken).ConfigureAwait(true);
		}
		catch (TimeoutException)
		{
			SteamUGC.ReleaseQueryUGCRequest(handle);
			return Array.Empty<WorkshopMapEntry>();
		}

		try
		{
			if (completed.m_eResult != EResult.k_EResultOK) return Array.Empty<WorkshopMapEntry>();

			var entries = new List<WorkshopMapEntry>((int)completed.m_unNumResultsReturned);
			for (uint index = 0; index < completed.m_unNumResultsReturned; index++)
			{
				if (!SteamUGC.GetQueryUGCResult(handle, index, out SteamUGCDetails_t details)) continue;

				string metadataText = SteamUGC.GetQueryUGCMetadata(handle, index, out string storedMetadata, MaximumMetadataBytes)
					? storedMetadata
					: string.Empty;

				entries.Add(new WorkshopMapEntry(
					details.m_nPublishedFileId.m_PublishedFileId,
					details.m_rgchTitle,
					details.m_rgchDescription,
					details.m_ulSteamIDOwner,
					WorkshopMapMetadata.FromJson(metadataText),
					details.m_nFileSize,
					details.m_unVotesUp,
					details.m_unVotesDown,
					details.m_rtimeCreated,
					details.m_rtimeUpdated,
					details.m_bBanned,
					SteamUGC.GetQueryUGCPreviewURL(handle, index, out string previewUrl, MaximumPreviewUrlBytes) ? previewUrl : string.Empty,
					details.m_eVisibility,
					details.m_flScore,
					ParseWorkshopTags(details.m_rgchTags),
					details.m_bAcceptedForUse));
			}

			return entries;
		}
		finally
		{
			SteamUGC.ReleaseQueryUGCRequest(handle);
		}
	}

	private static async Task<T> WithTimeout<T>(Task<T> task, TimeSpan timeout, CancellationToken cancellationToken = default)
	{
		var delayCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		Task completed = await Task.WhenAny(task, Task.Delay(timeout, delayCancellation.Token)).ConfigureAwait(true);
		delayCancellation.Cancel();

		if (completed != task) throw new TimeoutException();
		return await task.ConfigureAwait(true);
	}

	private static IEnumerable<ulong[]> Batch(ulong[] source, uint size)
	{
		for (int index = 0; index < source.Length; index += (int)size)
		{
			int count = Math.Min((int)size, source.Length - index);
			var batch = new ulong[count];
			Array.Copy(source, index, batch, 0, count);
			yield return batch;
		}
	}

	private static List<WorkshopMapEntry> OrderByScore(IEnumerable<WorkshopMapEntry> entries)
	{
		return entries
			.OrderByDescending(entry => entry.Score)
			.ThenBy(entry => entry.Title, StringComparer.OrdinalIgnoreCase)
			.ToList();
	}

	private static string[] ParseWorkshopTags(string? rawTags)
	{
		if (string.IsNullOrWhiteSpace(rawTags)) return Array.Empty<string>();
		return rawTags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
	}

	private static List<string> CollectWorkshopTags(string contentFolder)
	{
		var tags = new List<string>();
		try
		{
			MapMetadata metadata = MapFileService.LoadMetadata(contentFolder);
			MapInfoMetadata? properties = metadata.MapProperties;
			if (properties == null) return tags;

			AddWorkshopTag(tags, properties.MapType);
			if (properties.Tags == null) return tags;

			foreach (string? tag in properties.Tags)
			{
				AddWorkshopTag(tags, tag);
			}
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[SteamWorkshop] The map's tags could not be read from '{contentFolder}': {exception.Message}");
		}

		return tags;
	}

	private static void AddWorkshopTag(List<string> tags, string? tag)
	{
		if (string.IsNullOrWhiteSpace(tag)) return;

		string trimmed = tag.Replace(',', ' ').Trim();
		if (trimmed.Length == 0) return;
		if (tags.Any(existing => string.Equals(existing, trimmed, StringComparison.OrdinalIgnoreCase))) return;

		tags.Add(trimmed);
	}

	private static bool MatchesMapName(WorkshopMapEntry entry, string normalizedMapName)
	{
		if (NormalizeMapName(entry.Identity.MapName) == normalizedMapName) return true;
		return NormalizeMapName(entry.Title) == normalizedMapName;
	}

	private static string NormalizeMapName(string name)
	{
		return string.Concat(name.Where(character => !char.IsWhiteSpace(character) && character != '_')).ToLowerInvariant();
	}

	private static string NormalizeVersion(string? version)
	{
		if (string.IsNullOrWhiteSpace(version)) return string.Empty;

		string cleaned = version.Trim();
		int parenIndex = cleaned.IndexOf('(');
		if (parenIndex >= 0) cleaned = cleaned.Substring(0, parenIndex).Trim();
		return cleaned.TrimStart('v', 'V').Trim();
	}

	private static string DescribeUpdateStatus(EItemUpdateStatus status)
	{
		return status switch
		{
			EItemUpdateStatus.k_EItemUpdateStatusPreparingConfig => "Preparing the item's settings...",
			EItemUpdateStatus.k_EItemUpdateStatusPreparingContent => "Preparing the map files...",
			EItemUpdateStatus.k_EItemUpdateStatusUploadingContent => "Uploading the map files...",
			EItemUpdateStatus.k_EItemUpdateStatusUploadingPreviewFile => "Uploading the thumbnail...",
			EItemUpdateStatus.k_EItemUpdateStatusCommittingChanges => "Finishing the publish...",
			_ => "Publishing..."
		};
	}

	private static string DescribeResult(EResult result)
	{
		return result switch
		{
			EResult.k_EResultOK => string.Empty,
			EResult.k_EResultFail => "Steam refused the request.",
			EResult.k_EResultTimeout => "Steam did not answer in time.",
			EResult.k_EResultBusy => "Steam is busy with another request. Try again in a moment.",
			EResult.k_EResultFileNotFound => "Steam could not read the files being published.",
			EResult.k_EResultLimitExceeded => "The item is too large for Steam Workshop.",
			EResult.k_EResultAccessDenied => "This account is not allowed to publish this item.",
			EResult.k_EResultInvalidParam => "Steam rejected the Workshop item settings. Check that Workshop and ISteamUGC for file transfer are enabled and published for this App ID, the item belongs to this App ID, and the preview image is valid.",
			_ => $"Steam answered {result}."
		};
	}

	private class WorkshopCall<T> : IDisposable where T : struct
	{
		private readonly CallResult<T> _callResult;

		public WorkshopCall(TaskCompletionSource<bool> pending)
		{
			_callResult = CallResult<T>.Create((callbackData, ioFailure) => pending.TrySetResult(!ioFailure && IsOk(callbackData)));
		}

		public WorkshopCall(TaskCompletionSource<T> pending, Action<T>? onResult = null)
		{
			_callResult = CallResult<T>.Create((callbackData, ioFailure) =>
			{
				if (ioFailure)
				{
					pending.TrySetException(new InvalidOperationException($"Steam reported an I/O failure for {typeof(T).Name}."));
					return;
				}

				onResult?.Invoke(callbackData);
			});
		}

		public bool Track(SteamAPICall_t apiCall)
		{
			if (apiCall.m_SteamAPICall == 0) return false;

			_callResult.Set(apiCall);
			return true;
		}

		public void Dispose()
		{
			_callResult.Dispose();
		}

		private static bool IsOk(T callbackData)
		{
			return callbackData switch
			{
				RemoteStorageSubscribePublishedFileResult_t subscribed => subscribed.m_eResult == EResult.k_EResultOK,
				RemoteStorageUnsubscribePublishedFileResult_t unsubscribed => unsubscribed.m_eResult == EResult.k_EResultOK,
				_ => true
			};
		}
	}
}
