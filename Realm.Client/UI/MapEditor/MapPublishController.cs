using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Steamworks;
using NSec.Cryptography;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Client.Services;
using Realm.Client.Services.Playtest;
using Realm.Client.Services.Publishing;
using Realm.Client.Services.Steam;
using Realm.Client.Utils;
using Realm.Shared;
using Realm.Shared.Distribution;
using Realm.Shared.Steam;
using Realm.Shared.Services;
using Realm.Shared.Textures;
using Key = NSec.Cryptography.Key;
using Environment = System.Environment;

namespace Realm.Client.UI.MapEditor;

public delegate bool AuthorshipKeyProvider(out Key? key);

public sealed record PublishHooks(
	Node Owner,
	Action<string> Feedback,
	Action<string> AppendLog,
	Func<bool> HasWasmErrors,
	Action<bool> SetWasmErrors,
	Action<string, Color> SetWasmConsoleStatus,
	Func<bool> EnsureSignedIn,
	AuthorshipKeyProvider TryGetAuthorshipKey,
	Func<string, Task<bool>> SaveMap,
	Func<string, bool> CheckScriptOptimized,
	Func<string, bool> CheckAssetSize,
	Func<string> MapName,
	Func<string> MapVersion,
	Func<string, string, string, string, Task> PrepareMetadata,
	Func<string> AuthorName,
			Func<string, Task> CompileScript,
		Func<string, Task>? SaveMinimapThumbnail);

public sealed class MapPublishController
{
	private readonly PublishHooks _hooks;

	public MapPublishController(PublishHooks hooks)
	{
		_hooks = hooks;
	}

	private void ReportMissingAssets(string workspace, List<string> missingAssets)
	{
		_hooks.Feedback(string.Format(TranslationServer.Translate("Publish failed: Map is missing required asset files:\n{0}"), string.Join(", ", missingAssets.Take(4)) + (missingAssets.Count > 4 ? "..." : "")));
		_hooks.AppendLog($"[ERROR] Publish failed. Missing required asset files:\n  {string.Join("\n  ", missingAssets)}");
	}

	public async void RunAsync()
	{
		if (GameContext.Host == null || GameContext.EditorService.IsSyncing) return;

		if (!_hooks.EnsureSignedIn()) return;

		if (!_hooks.TryGetAuthorshipKey(out NSec.Cryptography.Key? publishAuthorshipKey) || publishAuthorshipKey == null)
		{
			_hooks.Feedback(TranslationServer.Translate("Select an authorship key before publishing."));
			return;
		}

		GameContext.EditorService.IsSyncing = true;
		if (GameContext.EditorService != null)
		{
			GameContext.EditorService.IsPaused = true;
		}

		var activeEditor = GameContext.EditorService;
		string workspace = activeEditor != null && !string.IsNullOrEmpty(activeEditor._editingDirectory)
			? activeEditor._editingDirectory
			: MapWorkspaceService.GetActiveWorkspacePath();

		if (!await _hooks.SaveMap(workspace))
		{
			if (GameContext.EditorService != null)
			{
				GameContext.EditorService.IsSyncing = false;
				GameContext.EditorService.IsPaused = false;
			}

			return;
		}

		var (assetsValid, missingAssets) = MapAssetHelper.ValidateWorkspaceAssets(workspace);
		if (!assetsValid)
		{
			ReportMissingAssets(workspace, missingAssets);
			if (GameContext.EditorService != null)
			{
				GameContext.EditorService.IsSyncing = false;
				GameContext.EditorService.IsPaused = false;
			}
			return;
		}

		string mapTitle = _hooks.MapName();
		if (string.IsNullOrWhiteSpace(mapTitle) || MapNaming.IsUntitledMapName(mapTitle)) mapTitle = "UntitledMap";

		string mapVersion = _hooks.MapVersion();
		if (string.IsNullOrWhiteSpace(mapVersion)) mapVersion = "1.0.0";
		mapVersion = mapVersion.Trim();

		string metaJsonPath = Path.Combine(workspace, "metadata.json");
		string activeConfigPath = metaJsonPath;
		string tempTerrainPath = Path.Combine(workspace, "terrain.json");

		PublishContext? context = await ResolvePublishContextAsync(workspace, mapTitle, mapVersion);
		if (context == null)
		{
			if (GameContext.EditorService != null)
			{
				GameContext.EditorService.IsSyncing = false;
				GameContext.EditorService.IsPaused = false;
			}

			return;
		}

		var publishDialog = new MapPublishDialog();
		var accessModel = new PublishAccessModel(
			context.Summary.Testers,
			context.Threshold,
			context.Summary.NotReady,
			context.Greenlit,
			context.ItemId == 0,
			context.DefaultDestination,
			context.PublishError,
			code => AddTesterCode(context, code));
		publishDialog.Initialize(mapTitle, mapVersion, accessModel);
		_hooks.Owner.AddChild(publishDialog);

		Control popup = publishDialog;
		var progressBar = publishDialog.Progress;
		var statusLabel = publishDialog.StatusLabel;
		var closeBtn = publishDialog.CloseButton;
		var view = new PublishProgressView(progressBar, statusLabel, closeBtn);

		var decision = new TaskCompletionSource<MapPublishDialog.PublishDestination?>(TaskCreationOptions.RunContinuationsAsynchronously);
		publishDialog.PublishRequested += () => decision.TrySetResult(publishDialog.Destination);
		publishDialog.Cancelled += () =>
		{
			GameContext.UserInterface?.PlayClickSound();
			decision.TrySetResult(null);
			if (GodotObject.IsInstanceValid(popup)) popup.QueueFree();
		};

		_hooks.SetWasmErrors(false);
		Action<string> logHandler = line => _hooks.AppendLog(line);
		GameLog.OnLine += logHandler;

		try
		{
			MapPublishDialog.PublishDestination? destination = await decision.Task;
			if (destination == null) return;

			PlaytestLedgerSummary latestSummary = GameContext.Playtest.Read(context.MapKey);
			bool latestGreenlit = GameContext.Playtest.IsGreenlit(context.MapKey, context.OwnerSteamId, context.Threshold);
			context = context with { Summary = latestSummary, Greenlit = latestGreenlit };

			if (!context.Greenlit)
			{
				string notPlaytested = string.Format(TranslationServer.Translate("This map cannot be published yet: {0} of {1} different testers have played it. Host a match with testers, or send them the .rmap, and publish once they have played."), context.Summary.Testers, context.Threshold);
				view.Fail(notPlaytested);
				_hooks.Feedback(notPlaytested);
				return;
			}

			if (context.PublishError.Length > 0)
			{
				view.Fail(context.PublishError);
				_hooks.Feedback(context.PublishError);
				return;
			}

			publishDialog.BeginUpload();

			view.Stage(15, TranslationServer.Translate("Verifying map assets..."));
			await _hooks.Owner.ToSignal(_hooks.Owner.GetTree(), SceneTree.SignalName.ProcessFrame);

			(assetsValid, missingAssets) = MapAssetHelper.ValidateWorkspaceAssets(workspace);
			if (!assetsValid)
			{
				ReportMissingAssets(workspace, missingAssets);
				view.Fail(TranslationServer.Translate("Missing required asset files. Publish aborted."));
				return;
			}

			view.Stage(20, TranslationServer.Translate("Compiling WASM map script..."));
			await _hooks.Owner.ToSignal(_hooks.Owner.GetTree(), SceneTree.SignalName.ProcessFrame);

			await _hooks.CompileScript(workspace);

			if (_hooks.HasWasmErrors())
			{
				view.Fail(TranslationServer.Translate("WASM compilation failed. Publish aborted."));
				_hooks.Feedback(TranslationServer.Translate("WASM compilation failed. Publish aborted."));
				return;
			}

			MapAssetHelper.SyncManifestWithWorkspace(workspace);

			(assetsValid, missingAssets) = MapAssetHelper.ValidateWorkspaceAssets(workspace);
			if (!assetsValid)
			{
				ReportMissingAssets(workspace, missingAssets);
				view.Fail(TranslationServer.Translate("Missing required asset files. Publish aborted."));
				return;
			}

			var csprojFiles = Directory.GetFiles(workspace, "*.csproj", SearchOption.TopDirectoryOnly);
			if (csprojFiles.Length > 0 || File.Exists(Path.Combine(workspace, "MapScript.cs")))
			{
				string? wasmPath = MapStorageService.FindWasmPath(workspace);

				if (string.IsNullOrEmpty(wasmPath) || !File.Exists(wasmPath))
				{
					_hooks.SetWasmErrors(true);
					view.Fail(TranslationServer.Translate("Compiled WASM binary missing. Publish aborted."));
					_hooks.Feedback(TranslationServer.Translate("Compiled WASM binary missing. Publish aborted."));
					return;
				}
			}

			if (!_hooks.CheckScriptOptimized(workspace))
			{
				view.Fail(TranslationServer.Translate("The compiled map script still carries debug information. Publish aborted."));
				return;
			}

			if (!_hooks.CheckAssetSize(workspace))
			{
				view.Fail(TranslationServer.Translate("Asset exceeds 15 MB size limit. Publish aborted."));
				return;
			}

			GameContext.MapStorageService.DeduplicateWorkspaceBuildArtifacts(workspace);

			await OptimizePublishAssetsAsync(workspace, view);

			view.Stage(60, TranslationServer.Translate("Generating map thumbnail..."));
			await _hooks.Owner.ToSignal(_hooks.Owner.GetTree(), SceneTree.SignalName.ProcessFrame);

			if (_hooks.SaveMinimapThumbnail != null)
			{
				await _hooks.SaveMinimapThumbnail(workspace);
			}

			view.Stage(65, TranslationServer.Translate("Generating manifest & indexing asset hashes..."));
			await _hooks.Owner.ToSignal(_hooks.Owner.GetTree(), SceneTree.SignalName.ProcessFrame);

			var authorshipKey = publishAuthorshipKey;
			string currentUsername = _hooks.AuthorName();
			var publish = await PublishPackageBuilder.BuildAsync(
				workspace, activeConfigPath, mapTitle, mapVersion, currentUsername, authorshipKey,
				isTestVersion: false,
				() => _hooks.PrepareMetadata(workspace, mapTitle, mapVersion, currentUsername));

			view.Stage(70, TranslationServer.Translate("Preparing the Workshop upload..."));
			await _hooks.Owner.ToSignal(_hooks.Owner.GetTree(), SceneTree.SignalName.ProcessFrame);

			string stagingRoot = ProjectSettings.GlobalizePath("user://workshop_publish");
			string stagingFolder = Path.Combine(stagingRoot, SanitizeFolderName(mapTitle));
			MapArchiveHelper.StageCanonicalCopy(workspace, stagingFolder);

			bool isAssetPack = MapTagCatalog.IsAssetPackTag(MapFileService.LoadMetadata(stagingFolder).MapProperties?.MapType);

			var identity = new WorkshopMapMetadata
			{
				MapName = mapTitle,
				Version = mapVersion,
				GameBuildNumber = RealmVersion.GameBuildNumber,
				IsAssetPack = isAssetPack,
				ContentHash = publish.ManifestBlake3,
				AuthorSteamId = GameContext.Steam.SteamId
			};

			if (destination == MapPublishDialog.PublishDestination.Public && string.IsNullOrWhiteSpace(context.Description))
			{
				string missingDescription = TranslationServer.Translate("A public release needs a description of the map. Add one in the map's details and publish again.");
				view.Fail(missingDescription);
				_hooks.Feedback(missingDescription);
				return;
			}

			bool publishPublicly = destination == MapPublishDialog.PublishDestination.Public;

			string? thumbnailPath = PrepareWorkshopPreview(workspace, stagingRoot);
			var publishResult = await SteamWorkshopService.PublishAsync(
				stagingFolder,
				thumbnailPath,
				mapTitle,
				context.Description,
				identity,
				publishDialog.GetSteamVisibility(),
				context.ItemId,
				BuildChangeNote(mapVersion, identity.ContentHash, context),
				context.Greenlit || publishPublicly,
				progress =>
				{
					view.Stage(70 + progress.Fraction * 28, progress.Stage);
				},
				CancellationToken.None);

			if (publishResult.Success)
			{
				if (context.Greenlit) GameContext.Playtest.MarkGreenlit(context.MapKey, context.OwnerSteamId, publishResult.PublishedFileId);

				view.Stage(100, TranslationServer.Translate("Map published to the Steam Workshop."));
				view.Succeed(TranslationServer.Translate("Map compiled & published to the Steam Workshop!"));
				await _hooks.Owner.ToSignal(_hooks.Owner.GetTree().CreateTimer(0.6f), SceneTreeTimer.SignalName.Timeout);

				if (GodotObject.IsInstanceValid(popup))
				{
					popup.QueueFree();
				}

				_hooks.Feedback(TranslationServer.Translate("Map compiled & published to the Steam Workshop!"));
				GameContext.UserInterface?.ShowConfirmationDialog(
					string.Format(TranslationServer.Translate("Map compiled & published to the Steam Workshop as item {0}."), publishResult.PublishedFileId),
					() => { },
					confirmText: TranslationServer.Translate("OK"),
					showCancel: false
				);
			}
			else
			{
				string errorText = string.Format(TranslationServer.Translate("Publishing to the Workshop failed: {0}"), publishResult.FailureReason);
				view.Fail(errorText);
				_hooks.Feedback(errorText);
			}
		}
		catch (Exception ex)
		{
			_hooks.SetWasmConsoleStatus($"❌ Publish Failed: {ex.Message}", new Color(1.0f, 0.3f, 0.3f));
			if (view.IsAlive)
			{
				view.Fail(string.Format(TranslationServer.Translate("Publish error: {0}"), ex.Message));
			}

			_hooks.Feedback(string.Format(TranslationServer.Translate("Publish error: {0}"), ex.Message));
		}
		finally
		{
			GameLog.OnLine -= logHandler;
			var syncingEditor = GameContext.EditorService;
			if (syncingEditor != null)
			{
				syncingEditor.IsPaused = false;
				syncingEditor.LastMetadataSyncTime = syncingEditor.GetLastWriteTimeSafe(activeConfigPath);
				syncingEditor.LastTerrainSyncTime = syncingEditor.GetMaxTerrainWriteTime(tempTerrainPath);
				syncingEditor.IsSyncing = false;
			}
		}
	}

	private async Task OptimizePublishAssetsAsync(string workspace, PublishProgressView view)
	{
		view.Stage(35, TranslationServer.Translate("Optimizing 3D assets..."));
		await _hooks.Owner.ToSignal(_hooks.Owner.GetTree(), SceneTree.SignalName.ProcessFrame);

		await MapWorkspaceService.EnsureGlbAssetsOptimizedCooperativeAsync(workspace, async (current, total, fileName) =>
		{
			float fraction = total > 0 ? (float)current / total : 1.0f;
			view.Stage(35 + fraction * 15, string.Format(TranslationServer.Translate("Optimizing 3D model {0}/{1}: {2}..."), current, total, fileName));
			await _hooks.Owner.ToSignal(_hooks.Owner.GetTree(), SceneTree.SignalName.ProcessFrame);
		});

		view.Stage(50, TranslationServer.Translate("Converting textures..."));
		await _hooks.Owner.ToSignal(_hooks.Owner.GetTree(), SceneTree.SignalName.ProcessFrame);

		await MapWorkspaceService.EnsurePngAssetsConvertedCooperativeAsync(workspace, async (current, total, fileName) =>
		{
			float fraction = total > 0 ? (float)current / total : 1.0f;
			view.Stage(50 + fraction * 15, string.Format(TranslationServer.Translate("Converting texture {0}/{1}: {2}..."), current, total, fileName));
			await _hooks.Owner.ToSignal(_hooks.Owner.GetTree(), SceneTree.SignalName.ProcessFrame);
		});
	}

	private static string? PrepareWorkshopPreview(string workspace, string stagingRoot)
	{
		string thumbnailPath = Path.Combine(workspace, MapEditorMinimap.ThumbnailFileName);
		if (!File.Exists(thumbnailPath)) return null;

		try
		{
			using var bitmap = SkiaSharp.SKBitmap.Decode(thumbnailPath);
			if (bitmap == null) return null;

			Directory.CreateDirectory(stagingRoot);
			string previewPath = Path.Combine(stagingRoot, "workshop_preview.png");
			using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
			using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
			using var stream = File.Create(previewPath);
			data.SaveTo(stream);
			return previewPath;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[MapPublishController] The Workshop preview image could not be prepared: {exception.Message}");
			return null;
		}
	}

	private sealed record PublishContext(string MapKey, string CodeMapKey, int Threshold, bool Greenlit, ulong ItemId, ulong OwnerSteamId, int ObjectCount, int PlayerStartCount, string Description, MapPublishDialog.PublishDestination DefaultDestination, PlaytestLedgerSummary Summary, string PublishError);

	private async Task<PublishContext?> ResolvePublishContextAsync(string workspace, string mapTitle, string mapVersion)
	{
		if (string.IsNullOrWhiteSpace(mapTitle) || MapNaming.IsUntitledMapName(mapTitle))
		{
			RefusePublish(TranslationServer.Translate("This map has no name yet. Give it a title before publishing it."));
			return null;
		}

		if (!MapNameNormalizer.IsValidMapName(mapTitle))
		{
			RefusePublish(TranslationServer.Translate("Map name must use only ASCII letters, digits, spaces, and standard punctuation."));
			return null;
		}

		if (!GameContext.MetadataService.TryLoadMetadata(workspace, out MapMetadata metadata))
		{
			RefusePublish(TranslationServer.Translate("This map's metadata could not be read, so it cannot be published."));
			return null;
		}

		MapValidationResult validation = GameContext.MetadataService.ValidateMetadata(metadata);
		if (!validation.IsValid)
		{
			RefusePublish(string.Format(TranslationServer.Translate("This map has a problem that has to be fixed first: {0}"), validation.Errors[0]));
			return null;
		}

		string heightsPath = MapTerrainFiles.HeightsPath(workspace);
		bool hasTerrain = File.Exists(heightsPath) && new FileInfo(heightsPath).Length > 0;
		if (!hasTerrain)
		{
			RefusePublish(TranslationServer.Translate("This map has no terrain yet. Sculpt something before publishing it."));
			return null;
		}

		int playerStartCount = MapFileService.LoadTerrain(workspace).SpawnAnchors?.Count ?? 0;
		if (playerStartCount == 0)
		{
			RefusePublish(TranslationServer.Translate("This map has no player start yet. Add one before publishing it."));
			return null;
		}

		string codeMapKey = PlaytestStore.BuildNameKey(mapTitle, mapVersion);
		int threshold = PlaytestGreenlightRules.TesterThreshold;

		ulong ownerSteamId = GameContext.Steam.SteamId;
		string mapKey = PlaytestStore.BuildMapKey(mapTitle, ownerSteamId, mapVersion);
		PlaytestLedgerSummary summary = GameContext.Playtest.Read(mapKey);

		WorkshopMapEntry? existingItem = await SteamWorkshopService.FindOwnedByMapNameAsync(mapTitle, ownerSteamId, CancellationToken.None);
		ulong itemId = existingItem?.PublishedFileId ?? 0;

		string nameError = string.Empty;
		if (itemId == 0)
		{
			WorkshopMapEntry? sameNameItem = await SteamWorkshopService.FindByMapNameAsync(mapTitle, CancellationToken.None);
			if (sameNameItem is { } foreignItem && foreignItem.AuthorSteamId != ownerSteamId)
			{
				nameError = TranslationServer.Translate("Another Steam Workshop item already uses this map name. Choose a different map name before publishing.");
				GameLog.LogToConsole($"[Publish] '{mapTitle}' is not published: Workshop item {foreignItem.PublishedFileId} belongs to {foreignItem.AuthorSteamId} and states the same map name.");
			}
		}

		string versionError = string.Empty;
		if (existingItem is { PublishedFileId: not 0 } publishedItem)
		{
			string publishedVersion = publishedItem.Identity?.Version?.Trim() ?? string.Empty;
			if (publishedVersion.Length > 0 && AssetIndexService.CompareVersions(mapVersion, publishedVersion) <= 0)
			{
				versionError = string.Format(TranslationServer.Translate("The map version must be newer than the published version ({0}). Change the map version number before publishing."), publishedVersion);
				GameLog.LogToConsole($"[Publish] '{mapTitle}' version {mapVersion} is not published: Workshop item {publishedItem.PublishedFileId} is already at version {publishedVersion}.");
			}
		}

		string publishError = nameError.Length > 0 ? nameError : versionError;

		bool greenlit = GameContext.Playtest.IsGreenlit(mapKey, ownerSteamId, threshold);

		MapPublishDialog.PublishDestination defaultDestination = existingItem?.Visibility switch
		{
			ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityFriendsOnly => MapPublishDialog.PublishDestination.FriendsOnly,
			ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPrivate => MapPublishDialog.PublishDestination.Private,
			ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityUnlisted => MapPublishDialog.PublishDestination.Unlisted,
			_ => MapPublishDialog.PublishDestination.Public
		};

		var templates = metadata.Templates;
		int objectCount = (templates.Units?.Count ?? 0) + (templates.Buildings?.Count ?? 0) + (templates.Props?.Count ?? 0) + (templates.Resources?.Count ?? 0);

		return new PublishContext(
			mapKey,
			codeMapKey,
			threshold,
			greenlit,
			itemId,
			ownerSteamId,
			objectCount,
			playerStartCount,
			GameContext.MetadataService.GetMapDescription(metadata) ?? string.Empty,
			defaultDestination,
			summary,
			publishError);
	}

	private void RefusePublish(string reason)
	{
		_hooks.Feedback(reason);
		_hooks.AppendLog($"[ERROR] {reason}");
	}

	private static (bool Accepted, string Message, PublishAccessModel? Updated) AddTesterCode(PublishContext context, string code)
	{
		bool added = GameContext.Playtest.TryAppendCode(context.MapKey, context.CodeMapKey, code, replaceExistingAnswer: false, out string failure);
		if (failure.Length > 0) return (false, failure, null);
		if (!added) return (false, TranslationServer.Translate("That tester is already counted for this map."), null);

		PlaytestLedgerSummary summary = GameContext.Playtest.Read(context.MapKey);
		bool greenlit = GameContext.Playtest.IsGreenlit(context.MapKey, context.OwnerSteamId, context.Threshold);
		var updated = new PublishAccessModel(summary.Testers, context.Threshold, summary.NotReady, greenlit, context.ItemId == 0, context.DefaultDestination, context.PublishError, next => AddTesterCode(context, next));
		return (true, string.Format(TranslationServer.Translate("Added. {0} of {1} testers have played this."), summary.Testers, context.Threshold), updated);
	}

	private static string BuildChangeNote(string mapVersion, string packageHash, PublishContext context)
	{
		string hashPrefix = packageHash.Length > 8 ? packageHash[..8] : packageHash;
		return $"{RealmVersion.GameBuildNumber} · v{mapVersion} · {context.ObjectCount} objects · {context.PlayerStartCount} player start(s) · package {hashPrefix}";
	}

	private static string SanitizeFolderName(string title)
	{
		string cleaned = string.Join("_", title.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim();
		return string.IsNullOrEmpty(cleaned) ? "map" : cleaned;
	}
}
