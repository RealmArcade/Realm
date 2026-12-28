using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Realm.Client.Core;
using Realm.Client.Utils;
using Realm.Shared.Animation;
using Realm.Shared.Distribution;
using Realm.Shared.Generation;
using Realm.Shared.Generation.Workflows;
using Realm.Shared.Metadata;
using Realm.Shared.ModelOptimization;
using Realm.Shared.Services;
using Realm.Shared.Textures;

namespace Realm.Client.Services;

public static class MapAssetTaggingService
{
	private const int MinimumAdequateSearchTagCount = 3;

	private static readonly object SyncRoot = new();
	private static readonly Queue<TaggingCandidate> PendingAssets = new();
	private static string? _workspacePath;
	private static bool _comfyUiStarted;

	private record TaggingCandidate(string WorkspacePath, string Category, string AssetKey, string FilePath);

	public static void EnsureStepExecutorsRegistered()
	{
		AssetWorkflowQueue.RegisterStepExecutor(AssetWorkflowService.SearchTagsStage, ExecuteSearchTagStep);
	}

	public static void InitializeForWorkspace(string workspacePath)
	{
		if (string.IsNullOrWhiteSpace(workspacePath)) return;
		string fullPath;
		try
		{
			fullPath = Path.GetFullPath(workspacePath);
		}
		catch
		{
			return;
		}

		lock (SyncRoot)
		{
			if (string.Equals(_workspacePath, fullPath, StringComparison.OrdinalIgnoreCase)) return;
			_workspacePath = fullPath;
			PendingAssets.Clear();
			_comfyUiStarted = false;
		}

		List<TaggingCandidate> missingAssets;
		try
		{
			missingAssets = CollectMissingSearchTagAssets(fullPath);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[MapAssetTaggingService] Could not inspect manifest assets for '{fullPath}': {exception.Message}");
			return;
		}

		lock (SyncRoot)
		{
			if (!string.Equals(_workspacePath, fullPath, StringComparison.OrdinalIgnoreCase)) return;
			foreach (TaggingCandidate candidate in missingAssets)
			{
				PendingAssets.Enqueue(candidate);
			}
		}

		if (missingAssets.Count == 0) return;
		if (!ModelStore.IsModelPackageReady(ModelPackageCatalog.Gemma4Id)) return;
		_comfyUiStarted = true;
		ComfyUiRuntime.StartServerInBackground(GameLog.LogToConsole);
	}

	public static void Update()
	{
		bool hasPending;
		lock (SyncRoot)
		{
			hasPending = _workspacePath != null && PendingAssets.Count > 0;
		}

		if (!hasPending) return;
		if (!ModelStore.IsModelPackageReady(ModelPackageCatalog.Gemma4Id)) return;

		if (!_comfyUiStarted)
		{
			_comfyUiStarted = true;
			ComfyUiRuntime.StartServerInBackground(GameLog.LogToConsole);
		}

		if (AssetWorkflowQueue.IsPaused || AssetWorkflowQueue.HasActiveJobs) return;

		TaggingCandidate? candidate;
		lock (SyncRoot)
		{
			if (_workspacePath == null || PendingAssets.Count == 0) return;
			candidate = PendingAssets.Dequeue();
		}

		string fileName = Path.GetFileName(candidate.FilePath);
		var step = new AssetWorkflowStep
		{
			StepId = Guid.NewGuid().ToString("N"),
			Stage = AssetWorkflowService.SearchTagsStage,
			ModelKey = AssetWorkflowModelKeys.Gemma,
			DisplayName = $"Search tags: {fileName}",
			Parameters = new Dictionary<string, string>(StringComparer.Ordinal)
			{
				["WorkspacePath"] = candidate.WorkspacePath,
				["Category"] = candidate.Category,
				["AssetKey"] = candidate.AssetKey,
				["FilePath"] = candidate.FilePath
			}
		};
		var item = new AssetWorkflowItem
		{
			ItemId = $"{DateTime.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..8]}",
			WorkflowKind = "asset_tagging",
			DisplayName = $"Search tags: {fileName}",
			MapName = AssetWorkflowService.ResolveMapName(candidate.WorkspacePath),
			WorkspacePath = candidate.WorkspacePath,
			Priority = WorkflowJobPriority.Background,
			PersistToDisk = false,
			IsHidden = true,
			Steps = [step]
		};
		AssetWorkflowQueue.EnqueueItem(item);
	}

	private static List<TaggingCandidate> CollectMissingSearchTagAssets(string workspacePath)
	{
		var candidates = new List<TaggingCandidate>();
		MapManifest manifest = MapFileService.LoadManifest(workspacePath);
		if (manifest.Assets == null) return candidates;

		foreach (KeyValuePair<string, Dictionary<string, string>> category in manifest.Assets.GetAllCategories())
		{
			string categoryName = category.Key;
			foreach (KeyValuePair<string, string> item in category.Value)
			{
				string assetKey = item.Key;
				string? relativePath = BuildManifestRelativePath(categoryName, assetKey, item.Value);
				string? filePath = string.IsNullOrEmpty(relativePath) ? null : manifest.ResolveFileOnDisk(workspacePath, relativePath);
				if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
				{
					filePath = FindWorkspaceAssetByName(workspacePath, Path.GetFileName(assetKey));
				}

				if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) continue;
				if (!IsTaggableExtension(Path.GetExtension(filePath))) continue;
				if (HasAdequateSearchTags(filePath)) continue;
				candidates.Add(new TaggingCandidate(workspacePath, categoryName, assetKey, filePath));
			}
		}

		return candidates;
	}

	private static string? BuildManifestRelativePath(string category, string assetKey, string hash)
	{
		var singleCategory = new MapManifestAssets();
		singleCategory.SetCategory(category, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [assetKey] = hash });
		var flattened = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		MapManifest.FlattenAssetsInto(flattened, singleCategory);
		return flattened.Keys.FirstOrDefault();
	}

	private static string? FindWorkspaceAssetByName(string workspacePath, string fileName)
	{
		if (string.IsNullOrWhiteSpace(fileName)) return null;
		string assetsDirectory = Path.Combine(workspacePath, "Assets");
		if (!Directory.Exists(assetsDirectory)) return null;
		return Directory.EnumerateFiles(assetsDirectory, fileName, SearchOption.AllDirectories).FirstOrDefault();
	}

	private static bool IsTaggableExtension(string extension)
	{
		return extension.Equals(".rmesh", StringComparison.OrdinalIgnoreCase)
			|| extension.Equals(".rtex", StringComparison.OrdinalIgnoreCase)
			|| extension.Equals(".ranim", StringComparison.OrdinalIgnoreCase)
			|| extension.Equals(".raud", StringComparison.OrdinalIgnoreCase);
	}

	private static bool HasAdequateSearchTags(string filePath)
	{
		List<string> tags = RealmMetadataHelper.ExtractTags(filePath);
		int meaningfulTagCount = 0;
		foreach (string tag in tags)
		{
			if (tag.Trim().Length > 1) meaningfulTagCount++;
		}

		return meaningfulTagCount >= MinimumAdequateSearchTagCount;
	}

	private static GenerationResult ExecuteSearchTagStep(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		var candidate = new TaggingCandidate(
			step.Parameters.TryGetValue("WorkspacePath", out string? workspacePath) ? workspacePath : string.Empty,
			step.Parameters.TryGetValue("Category", out string? category) ? category : string.Empty,
			step.Parameters.TryGetValue("AssetKey", out string? assetKey) ? assetKey : string.Empty,
			step.Parameters.TryGetValue("FilePath", out string? filePath) ? filePath : string.Empty);
		return TagAsset(candidate, log);
	}

	private static GenerationResult TagAsset(TaggingCandidate candidate, Action<string> log)
	{
		if (!IsCurrentWorkspace(candidate.WorkspacePath))
		{
			return new GenerationResult(false, Error: "The map changed before the tag job started.");
		}

		if (!ModelStore.IsModelPackageReady(ModelPackageCatalog.Gemma4Id))
		{
			return new GenerationResult(false, Error: "The Gemma model is not installed.");
		}

		string? previewImagePath = null;
		try
		{
			string fileName = Path.GetFileName(candidate.FilePath);
			log($"[MapAssetTaggingService] Tagging {fileName}");
			previewImagePath = TryCreatePreviewImage(candidate.FilePath);
			string request = previewImagePath != null
				? ReferencePromptBuilder.TaggingInstruction
				: ReferencePromptBuilder.BuildTextTaggingRequest(Path.GetFileNameWithoutExtension(fileName), candidate.Category);
			TextModelResult taggingResult = GemmaModel.Generate(new TextModelRequest(request, previewImagePath), log);
			if (!taggingResult.Success)
			{
				return new GenerationResult(false, Error: taggingResult.Error);
			}

			string normalizedTags = ReferencePromptBuilder.NormalizeTags(taggingResult.Text);
			if (normalizedTags.Length == 0)
			{
				return new GenerationResult(false, Error: "Gemma returned no tags.");
			}

			string[] tags = normalizedTags
				.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.ToArray();
			if (!IsCurrentWorkspace(candidate.WorkspacePath))
			{
				return new GenerationResult(false, Error: "The map changed before the tags could be saved.");
			}

			if (!RealmMetadataHelper.SetTags(candidate.FilePath, tags))
			{
				return new GenerationResult(false, Error: $"Cannot store tags in {fileName}.");
			}

			UpdateManifestAssetHash(candidate);
			log($"[MapAssetTaggingService] Tagged {fileName}: {normalizedTags}");
			return new GenerationResult(true, string.Join(", ", tags));
		}
		catch (Exception exception)
		{
			return new GenerationResult(false, Error: exception.Message);
		}
		finally
		{
			if (!string.IsNullOrEmpty(previewImagePath))
			{
				try
				{
					if (File.Exists(previewImagePath)) File.Delete(previewImagePath);
				}
				catch
				{
				}
			}
		}
	}

	private static bool IsCurrentWorkspace(string workspacePath)
	{
		lock (SyncRoot)
		{
			return string.Equals(_workspacePath, workspacePath, StringComparison.OrdinalIgnoreCase);
		}
	}

	private static string? TryCreatePreviewImage(string filePath)
	{
		string extension = Path.GetExtension(filePath);
		string tempStem = Path.Combine(Path.GetTempPath(), $"realm_asset_tag_{Guid.NewGuid():N}");
		if (extension.Equals(".rmesh", StringComparison.OrdinalIgnoreCase))
		{
			byte[]? webpBytes = RmeshFile.GetSourceProfileImageWebpFromFile(filePath);
			if (webpBytes == null || webpBytes.Length == 0) return null;
			string webpPath = tempStem + ".webp";
			File.WriteAllBytes(webpPath, webpBytes);
			return webpPath;
		}

		if (extension.Equals(".rtex", StringComparison.OrdinalIgnoreCase))
		{
			string pngPath = tempStem + ".png";
			TextureConversionResult result = TextureConverter.ExtractPngFromRtex(filePath, pngPath, 0);
			if (result.Success && File.Exists(pngPath)) return pngPath;
			if (File.Exists(pngPath)) File.Delete(pngPath);
			return null;
		}

		if (extension.Equals(".ranim", StringComparison.OrdinalIgnoreCase))
		{
			string pngPath = tempStem + ".png";
			var options = new RanimRenderOptions
			{
				Format = RanimOutputFormat.Spritesheet,
				Width = 128,
				Height = 128,
				MaxFrameCount = 4
			};
			RanimExportResult result = RanimRenderer.ExportFile(filePath, pngPath, options);
			if (result.Success && File.Exists(pngPath)) return pngPath;
			if (File.Exists(pngPath)) File.Delete(pngPath);
			return null;
		}

		return null;
	}

	private static void UpdateManifestAssetHash(TaggingCandidate candidate)
	{
		MapManifest manifest = MapFileService.LoadManifest(candidate.WorkspacePath);
		Dictionary<string, string>? category = manifest.Assets?.GetCategory(candidate.Category);
		if (category == null || !category.ContainsKey(candidate.AssetKey)) return;
		string hash = RealmMetadataHelper.ComputeBlake3(candidate.FilePath);
		category[candidate.AssetKey] = hash;
		MapFileService.SaveManifest(candidate.WorkspacePath, manifest);
	}
}
