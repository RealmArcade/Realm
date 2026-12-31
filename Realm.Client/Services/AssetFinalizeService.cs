using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Realm.Client.Animation;
using Realm.Client.Core;
using Realm.Client.Utils;
using Realm.Shared;
using Realm.Shared.Animation;
using Realm.Shared.Audio;
using Realm.Shared.Distribution;
using Realm.Shared.Generation;
using Realm.Shared.Generation.Workflows;
using Realm.Shared.Metadata;
using Realm.Shared.ModelOptimization;
using Realm.Shared.Textures;
using SkiaSharp;

namespace Realm.Client.Services;

public class AssetFinalizationOutcome
{
	public string ItemId { get; set; } = string.Empty;
	public string FinalizeVersionId { get; set; } = string.Empty;
	public string TexturedVersionId { get; set; } = string.Empty;
	public string WorkspacePath { get; set; } = string.Empty;
	public string DestinationPath { get; set; } = string.Empty;
	public string AssetName { get; set; } = string.Empty;
	public ReferenceAssetKind AssetKind { get; set; }
	public bool AutoRigged { get; set; }
	public string RigMode { get; set; } = string.Empty;
	public bool PlayerColorMasked { get; set; }
	public string ChromaKey { get; set; } = string.Empty;
	public string[] Tags { get; set; } = Array.Empty<string>();
	public string Blake3Hash { get; set; } = string.Empty;
	public bool IsAlternate { get; set; }
	public string LocalLibraryHash { get; set; } = string.Empty;
}

public class GenericAssetFinalizationOutcome
{
	public string ItemId { get; set; } = string.Empty;
	public string WorkflowKind { get; set; } = string.Empty;
	public string VersionId { get; set; } = string.Empty;
	public string WorkspacePath { get; set; } = string.Empty;
	public string DestinationPath { get; set; } = string.Empty;
	public string AssetName { get; set; } = string.Empty;
	public string Variant { get; set; } = string.Empty;
	public string ManifestCategory { get; set; } = string.Empty;
	public string WorkspaceSubFolder { get; set; } = string.Empty;
	public bool IsAlternate { get; set; }
	public string LocalLibraryHash { get; set; } = string.Empty;
}

public static class AssetFinalizeService
{
	private const string DefaultMaskColor = "#FF00FF";
	private const string RigModeNone = "None";
	private const string RigModeHumanoid = "Humanoid";
	private const string RigModeGeneric = "Generic";

	private static string NormalizeRigMode(string? rigMode, bool legacyAutoRig)
	{
		if (!string.IsNullOrWhiteSpace(rigMode))
		{
			if (rigMode.Trim().Equals(RigModeGeneric, StringComparison.OrdinalIgnoreCase)) return RigModeGeneric;
			if (rigMode.Trim().Equals(RigModeHumanoid, StringComparison.OrdinalIgnoreCase)) return RigModeHumanoid;
			return RigModeNone;
		}

		return legacyAutoRig ? RigModeHumanoid : RigModeNone;
	}
	private const int SourceProfileImageResolution = 1024;

	public static void EnsureStepExecutorsRegistered()
	{
		AssetWorkflowQueue.RegisterStepExecutor(AssetWorkflowService.Finalize3DStage, ExecuteFinalize3DStep);
		AssetWorkflowQueue.RegisterStepExecutor(AssetWorkflowService.FinalizeAssetStage, ExecuteFinalizeAssetStep);
	}

	public static bool QueueWorkflowFinalization(
		string itemId,
		string versionId,
		string workspacePath,
		string assetName,
		WorkflowJobPriority priority,
		Action<string>? onImported,
		out string error)
	{
		error = string.Empty;
		AssetWorkflowItem? item = AssetWorkflowQueueStore.GetItem(itemId);
		if (item == null)
		{
			error = $"Queued item '{itemId}' was not found.";
			return false;
		}
		if (item.IsCancelled)
		{
			error = "The queued item was cancelled.";
			return false;
		}
		if (!AssetWorkflowDefinitions.TryGet(item.WorkflowKind, out AssetWorkflowDescriptor descriptor))
		{
			error = $"Unknown workflow kind '{item.WorkflowKind}'.";
			return false;
		}
		if (descriptor.OutputKind == AssetWorkflowOutputKind.Reference3D)
		{
			error = "3D workflow finalization must use QueueFinalization.";
			return false;
		}

		string trimmedVersionId = versionId?.Trim() ?? string.Empty;
		WorkflowVersion? sourceVersion = trimmedVersionId.Length > 0
			? item.Versions.FirstOrDefault(candidate => string.Equals(candidate.VersionId, trimmedVersionId, StringComparison.Ordinal))
			: item.Versions.LastOrDefault(candidate => string.Equals(candidate.Stage, descriptor.OutputStage, StringComparison.Ordinal));
		if (sourceVersion == null || !File.Exists(sourceVersion.OutputPath))
		{
			error = "No generated asset is available to finalize.";
			return false;
		}
		if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath))
		{
			error = "No map workspace is open.";
			return false;
		}

		string cleanName = NormalizeAssetName(assetName, sourceVersion.VersionId);
		if (cleanName.Length == 0)
		{
			error = "Asset name is empty after sanitizing.";
			return false;
		}

		var step = new AssetWorkflowStep
		{
			StepId = Guid.NewGuid().ToString("N"),
			Stage = AssetWorkflowService.FinalizeAssetStage,
			ModelKey = AssetWorkflowModelKeys.AssetFinalize,
			DisplayName = string.Format(TranslationServer.Translate("Finalizing asset: {0}"), cleanName),
			State = AssetWorkflowStepState.Pending,
			Parameters = new Dictionary<string, string>(StringComparer.Ordinal)
			{
				["VersionId"] = sourceVersion.VersionId,
				["WorkspacePath"] = Path.GetFullPath(workspacePath),
				["AssetName"] = cleanName
			}
		};
		if (onImported != null)
		{
			AssetWorkflowQueue.RegisterStepCompletionCallback(step.StepId, result =>
			{
				if (!result.Success || string.IsNullOrWhiteSpace(result.OutputPath)) return;
				string fileName = Path.GetFileName(result.OutputPath);
				Callable.From(() => onImported(fileName)).CallDeferred();
			});
		}

		bool updated = AssetWorkflowQueueStore.UpdateItem(item.ItemId, storedItem =>
		{
			if (priority == WorkflowJobPriority.Foreground) storedItem.Priority = WorkflowJobPriority.Foreground;
			storedItem.Steps.Add(step);
			return true;
		});
		if (!updated)
		{
			error = "Could not update the queued item.";
			return false;
		}
		AssetWorkflowQueue.Wake();
		return true;
	}

	private static GenerationResult ExecuteFinalizeAssetStep(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		AssetWorkflowItem? currentItem = AssetWorkflowQueueStore.GetItem(item.ItemId);
		if (currentItem == null) return new GenerationResult(false, Error: "The queued item was removed.");
		if (!AssetWorkflowDefinitions.TryGet(currentItem.WorkflowKind, out AssetWorkflowDescriptor descriptor))
		{
			return new GenerationResult(false, Error: $"Unknown workflow kind '{currentItem.WorkflowKind}'.");
		}
		string versionId = step.Parameters.TryGetValue("VersionId", out string? storedVersionId) ? storedVersionId : string.Empty;
		WorkflowVersion? sourceVersion = !string.IsNullOrWhiteSpace(versionId)
			? currentItem.Versions.FirstOrDefault(candidate => string.Equals(candidate.VersionId, versionId, StringComparison.Ordinal))
			: currentItem.Versions.LastOrDefault(candidate => string.Equals(candidate.Stage, descriptor.OutputStage, StringComparison.Ordinal));
		if (sourceVersion == null || !File.Exists(sourceVersion.OutputPath))
		{
			return new GenerationResult(false, Error: "No generated asset is available to finalize.");
		}

		string workspacePath = step.Parameters.TryGetValue("WorkspacePath", out string? storedWorkspace) && !string.IsNullOrWhiteSpace(storedWorkspace)
			? storedWorkspace
			: currentItem.WorkspacePath;
		if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath))
		{
			return new GenerationResult(false, Error: "No map workspace is open.");
		}

		string assetName = step.Parameters.TryGetValue("AssetName", out string? storedAssetName) ? storedAssetName : string.Empty;
		string cleanName = NormalizeAssetName(assetName, sourceVersion.VersionId);
		if (cleanName.Length == 0)
		{
			return new GenerationResult(false, Error: "Asset name is empty after sanitizing.");
		}

		string variant = sourceVersion.Metadata.TryGetValue("Variant", out string? storedVariant)
			? AssetWorkflowDefinitions.NormalizeVariant(descriptor, storedVariant)
			: string.Empty;
		string manifestCategory = AssetWorkflowDefinitions.ResolveManifestCategory(descriptor, variant);
		string subFolder = AssetWorkflowDefinitions.ResolveWorkspaceSubFolder(descriptor, variant);
		string workspaceFullPath = Path.GetFullPath(workspacePath);
		string finalizeVersionId = Guid.NewGuid().ToString("N");
		string finalizeOutputPath = AssetWorkflowQueueStore.CreateStageOutputPath(currentItem.ItemId, descriptor.FinalizeStage, descriptor.FinalizedExtension);
		string alternateReferenceBlake3 = GetAlternateReferenceBlake3(currentItem);

		GenericAssetFinalizationOutcome outcome = descriptor.Kind == AssetWorkflowKinds.VoiceSet
			? ExecuteVoiceSetFinalization(currentItem, step, descriptor, workspaceFullPath, cleanName, finalizeVersionId, finalizeOutputPath, log)
			: ExecuteGenericFinalization(
				currentItem.ItemId,
				finalizeVersionId,
				sourceVersion,
				descriptor,
				variant,
				manifestCategory,
				subFolder,
				workspaceFullPath,
				cleanName,
				finalizeOutputPath,
				alternateReferenceBlake3,
				log);
		AssetWorkflowQueueStore.UpdateStep(currentItem.ItemId, step.StepId, currentStep =>
		{
			currentStep.OutputVersionId = finalizeVersionId;
		}, persist: false);
		if (outcome.IsAlternate)
		{
			string alternateName = outcome.AssetName;
			Callable.From(() => NotifyAlternateFinalized(alternateName)).CallDeferred();
		}
		else
		{
			QueueGenericSearchTagStep(outcome);
			GenericAssetFinalizationOutcome completedOutcome = outcome;
			Callable.From(() => ApplyGenericFinalizedAsset(completedOutcome, null)).CallDeferred();
		}
		return new GenerationResult(true, outcome.DestinationPath);
	}

	private static GenericAssetFinalizationOutcome ExecuteVoiceSetFinalization(
		AssetWorkflowItem item,
		AssetWorkflowStep step,
		AssetWorkflowDescriptor descriptor,
		string workspacePath,
		string assetName,
		string finalizeVersionId,
		string finalizeOutputPath,
		Action<string> log)
	{
		string versionIdsValue = step.Parameters.TryGetValue("VersionIds", out string? storedVersionIds) ? storedVersionIds : string.Empty;
		var requestedIds = new HashSet<string>((versionIdsValue ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);
		List<WorkflowVersion> sourceVersions = item.Versions
			.Where(version => string.Equals(version.Stage, descriptor.OutputStage, StringComparison.Ordinal) && File.Exists(version.OutputPath))
			.Where(version => requestedIds.Count == 0 || requestedIds.Contains(version.VersionId))
			.ToList();
		if (sourceVersions.Count == 0) throw new InvalidOperationException("No generated voice clips are available to commit to the set.");

		string archivePath = step.Parameters.TryGetValue("ArchivePath", out string? storedArchive) ? storedArchive : string.Empty;
		if (string.IsNullOrWhiteSpace(archivePath) && item.Options.TryGetValue("VoiceSetArchivePath", out string? optionArchive)) archivePath = optionArchive;
		if (string.IsNullOrWhiteSpace(archivePath)) archivePath = sourceVersions[0].Metadata.TryGetValue("ArchivePath", out string? versionArchive) ? versionArchive : string.Empty;
		if (string.IsNullOrWhiteSpace(archivePath)) archivePath = Path.Combine(workspacePath, "Assets", "audio", "sfx", assetName + ".raud");
		if (!Path.IsPathRooted(archivePath)) archivePath = Path.GetFullPath(Path.Combine(workspacePath, archivePath));
		archivePath = Path.GetFullPath(archivePath);

		AudioSetSnapshot? snapshot = File.Exists(archivePath) ? AudioSetService.LoadFile(archivePath) : null;
		if (snapshot != null && snapshot.Document.VoiceProfile == null)
			throw new InvalidOperationException("The target archive is not a voice set with a voice profile, so it cannot be replaced.");

		string expectedRevision = string.Empty;
		if (step.Parameters.TryGetValue("ExpectedRevision", out string? stepRevision)) expectedRevision = stepRevision;
		if (string.IsNullOrWhiteSpace(expectedRevision) && item.Options.TryGetValue("VoiceSetRevision", out string? optionRevision)) expectedRevision = optionRevision;
		if (string.IsNullOrWhiteSpace(expectedRevision) && sourceVersions[0].Metadata.TryGetValue("ExpectedRevision", out string? versionRevision)) expectedRevision = versionRevision;
		if (snapshot != null && !string.IsNullOrWhiteSpace(expectedRevision)
			&& !string.Equals(snapshot.Revision, expectedRevision, StringComparison.OrdinalIgnoreCase))
			throw new InvalidOperationException("The voice set changed during generation. Reload the set and generate the lines again.");

		if (snapshot == null)
		{
			WorkflowVersion first = sourceVersions[0];
			string referencePath = first.Metadata.TryGetValue("ReferencePath", out string? storedReference) ? storedReference : string.Empty;
			if (string.IsNullOrWhiteSpace(referencePath) || !File.Exists(referencePath) || !AudioConverter.TryReadOggBytes(referencePath, out byte[] referenceOgg, out string referenceError))
				throw new InvalidOperationException(string.IsNullOrWhiteSpace(referencePath) ? "The voice profile reference clip is missing." : "Could not read the voice profile reference clip.");
			var profile = new AudioVoiceProfile
			{
				ProfileId = first.Metadata.TryGetValue("ProfileId", out string? profileId) ? profileId : Guid.NewGuid().ToString("N"),
				ModelId = first.Metadata.TryGetValue("ModelId", out string? modelId) ? modelId : string.Empty,
				ModelKind = first.Metadata.TryGetValue("ModelKind", out string? modelKind) ? modelKind : "Base",
				Instruction = first.Metadata.TryGetValue("VoiceInstruction", out string? instruction) ? instruction : string.Empty,
				ReferenceEntry = "reference",
				ReferenceText = first.Metadata.TryGetValue("ReferenceText", out string? referenceText) ? referenceText : string.Empty,
				Language = first.Metadata.TryGetValue("Language", out string? language) ? language : "English",
				CreatedUtc = DateTime.UtcNow.ToString("O")
			};
			AudioSetOperationResult createResult = AudioSetService.CreateVoiceSet(archivePath, profile, new AudioClipInput
			{
				Entry = "reference",
				DisplayName = "Reference voice",
				Transcript = profile.ReferenceText,
				Source = "reference",
				AudioData = referenceOgg
			});
			if (!createResult.Success || createResult.Snapshot == null) throw new InvalidOperationException(createResult.Error);
			snapshot = createResult.Snapshot;
			expectedRevision = snapshot.Revision;
		}

		var existingIds = new HashSet<string>(snapshot.Document.Clips.Select(clip => clip.ClipId), StringComparer.OrdinalIgnoreCase);
		var existingEntries = new HashSet<string>(snapshot.Document.Clips.Select(clip => clip.Entry), StringComparer.OrdinalIgnoreCase);
		var inputs = new List<AudioClipInput>();
		foreach (WorkflowVersion version in sourceVersions)
		{
			if (existingIds.Contains(version.VersionId)) continue;
			if (!AudioConverter.TryReadOggBytes(version.OutputPath, out byte[] oggBytes, out string conversionError))
				throw new InvalidOperationException(conversionError);
			string line = version.Metadata.TryGetValue("LineText", out string? storedLine) && !string.IsNullOrWhiteSpace(storedLine) ? storedLine.Trim() : version.Prompt ?? string.Empty;
			string baseEntry = AssetWorkflowService.NormalizeAssetName(line.Length > 0 ? line : "clip", version.VersionId[..Math.Min(8, version.VersionId.Length)]);
			if (baseEntry.Length > 24) baseEntry = baseEntry[..24].Trim('_');
			string entry = string.IsNullOrWhiteSpace(baseEntry) ? $"clip_{version.VersionId[..8]}" : baseEntry;
			int suffix = 2;
			while (existingEntries.Contains(entry)) entry = $"{baseEntry}_{suffix++}";
			existingEntries.Add(entry);
			string tags = version.Metadata.TryGetValue("EventTags", out string? storedTags) ? storedTags : string.Empty;
			inputs.Add(new AudioClipInput
			{
				ClipId = version.VersionId,
				Entry = entry,
				DisplayName = line.Length > 48 ? line[..48] : line,
				Transcript = line,
				EventTags = tags.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
				Source = "generated",
				AudioData = oggBytes,
				SourceData = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
				{
					["workflow_item"] = item.ItemId,
					["version_id"] = version.VersionId,
					["profile_id"] = version.Metadata.TryGetValue("ProfileId", out string? storedProfileId) ? storedProfileId : string.Empty
				}
			});
		}

		if (inputs.Count > 0)
		{
			AudioSetOperationResult addResult = AudioSetService.AddClips(archivePath, expectedRevision, inputs);
			if (!addResult.Success || addResult.Snapshot == null) throw new InvalidOperationException(addResult.Error);
			snapshot = addResult.Snapshot;
		}

		byte[] archiveBytes = File.ReadAllBytes(archivePath);
		string blake3Hash = RealmMetadataHelper.ComputeBlake3(archiveBytes, ".raud");
		string fileName = Path.GetFileName(archivePath);
		MapAssetHelper.UpdateManifestAsset(workspacePath, "SoundEffect", fileName, blake3Hash);
		File.WriteAllBytes(finalizeOutputPath, archiveBytes);
		var finalizedVersion = new WorkflowVersion
		{
			VersionId = finalizeVersionId,
			Stage = descriptor.FinalizeStage,
			ParentVersionId = sourceVersions[sourceVersions.Count - 1].VersionId,
			OutputPath = archivePath,
			Prompt = sourceVersions[sourceVersions.Count - 1].Prompt,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			Metadata = new Dictionary<string, string>
			{
				["WorkflowKind"] = descriptor.Kind,
				["GeneratedVersionIds"] = string.Join(",", sourceVersions.Select(version => version.VersionId)),
				["ArchivePath"] = archivePath,
				["WorkspacePath"] = workspacePath,
				["AssetName"] = Path.GetFileNameWithoutExtension(archivePath),
				["ManifestCategory"] = "SoundEffect",
				["SubFolder"] = "audio/sfx",
				["Blake3Hash"] = blake3Hash,
				["ProfileId"] = snapshot.Document.VoiceProfile?.ProfileId ?? string.Empty
			}
		};
		AssetWorkflowQueueStore.UpdateItem(item.ItemId, storedItem =>
		{
			storedItem.Versions.Add(finalizedVersion);
			storedItem.Options["VoiceSetArchivePath"] = archivePath;
			storedItem.Options["VoiceSetRevision"] = snapshot.Revision;
			return true;
		});
		log(string.Format(TranslationServer.Translate("Committed voice set to {0}"), archivePath));
		return new GenericAssetFinalizationOutcome
		{
			ItemId = item.ItemId,
			WorkflowKind = descriptor.Kind,
			VersionId = finalizeVersionId,
			WorkspacePath = workspacePath,
			DestinationPath = archivePath,
			AssetName = Path.GetFileNameWithoutExtension(archivePath),
			ManifestCategory = "SoundEffect",
			WorkspaceSubFolder = "audio/sfx"
		};
	}

	private static string GetAlternateReferenceBlake3(AssetWorkflowItem item)
	{
		if (!item.Options.TryGetValue(AssetWorkflowService.RegenerateReferenceAssetBlake3Option, out string? value) || string.IsNullOrWhiteSpace(value)) return string.Empty;
		string normalized = ContentAddressableStorage.NormalizeBlake3Hash(value);
		return normalized.Length == 64 ? normalized : string.Empty;
	}

	private static void NotifyAlternateFinalized(string assetName)
	{
		GameContext.AssetIndexService?.RefreshLocalGeneratedAssets();
		GameContext.MapEditorHud?.ShowFeedback(string.Format(TranslationServer.Translate("Alternate asset saved to the local library: {0}"), assetName));
	}

	private static void QueueGenericSearchTagStep(GenericAssetFinalizationOutcome outcome)
	{
		string fileName = Path.GetFileName(outcome.DestinationPath);
		bool added = false;
		AssetWorkflowQueueStore.UpdateItem(outcome.ItemId, storedItem =>
		{
			if (storedItem.Steps.Any(step =>
				string.Equals(step.Stage, AssetWorkflowService.SearchTagsStage, StringComparison.Ordinal)
				&& step.Parameters.TryGetValue("FilePath", out string? existingPath)
				&& string.Equals(existingPath, outcome.DestinationPath, StringComparison.OrdinalIgnoreCase)
				&& step.State is AssetWorkflowStepState.Pending or AssetWorkflowStepState.Queued or AssetWorkflowStepState.Running or AssetWorkflowStepState.Succeeded))
			{
				return false;
			}

			storedItem.Steps.Add(new AssetWorkflowStep
			{
				StepId = Guid.NewGuid().ToString("N"),
				Stage = AssetWorkflowService.SearchTagsStage,
				ModelKey = AssetWorkflowModelKeys.Gemma,
				DisplayName = $"Search tags: {fileName}",
				State = AssetWorkflowStepState.Pending,
				Parameters = new Dictionary<string, string>(StringComparer.Ordinal)
				{
					["WorkspacePath"] = outcome.WorkspacePath,
					["Category"] = outcome.ManifestCategory,
					["AssetKey"] = fileName,
					["FilePath"] = outcome.DestinationPath
				}
			});
			added = true;
			return true;
		});
		if (added) AssetWorkflowQueue.Wake();
	}

	private static GenericAssetFinalizationOutcome ExecuteGenericFinalization(
		string itemId,
		string finalizeVersionId,
		WorkflowVersion sourceVersion,
		AssetWorkflowDescriptor descriptor,
		string variant,
		string manifestCategory,
		string subFolder,
		string workspacePath,
		string assetName,
		string finalizeOutputPath,
		string alternateReferenceBlake3,
		Action<string> log)
	{
		bool isAlternate = alternateReferenceBlake3.Length > 0;
		string tempWorkingDirectory = Path.Combine(Path.GetTempPath(), $"realm_asset_finalize_{Guid.NewGuid():N}");
		Directory.CreateDirectory(tempWorkingDirectory);
		try
		{
			AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
			AssetWorkflowQueue.WaitWhilePaused();
			string tempConvertedPath = Path.Combine(tempWorkingDirectory, $"{assetName}{descriptor.FinalizedExtension}");
			log(string.Format(TranslationServer.Translate("Converting {0} for the asset library..."), assetName));
			if (descriptor.OutputKind == AssetWorkflowOutputKind.Image)
			{
				string tempSourcePath = Path.Combine(tempWorkingDirectory, $"{assetName}_source.png");
				GenerationResult prepareResult = WorkflowIntermediateStore.ExtractImageAsPng(sourceVersion.OutputPath, tempSourcePath);
				if (!prepareResult.Success)
				{
					throw new InvalidOperationException(prepareResult.Error ?? "Could not read the generated image.");
				}

				string assetType = descriptor.Kind switch
				{
					AssetWorkflowKinds.Decals => "decal",
					AssetWorkflowKinds.Tilesheets => "terrain",
					AssetWorkflowKinds.Icons => "icon",
					AssetWorkflowKinds.SpellSpritesheets => "spritesheet",
					AssetWorkflowKinds.Skyboxes => "skybox",
					AssetWorkflowKinds.Ribbons => "ribbon",
					AssetWorkflowKinds.Vfx => AssetWorkflowDefinitions.IsVerticalVariant(variant) ? "vfx_vertical" : "vfx_radial",
					_ => "terrain"
				};
				int columns = descriptor.Kind == AssetWorkflowKinds.SpellSpritesheets ? 4 : descriptor.Kind == AssetWorkflowKinds.Decals ? 1 : 0;
				int rows = descriptor.Kind == AssetWorkflowKinds.SpellSpritesheets ? 4 : descriptor.Kind == AssetWorkflowKinds.Decals ? 1 : 0;
				TextureConversionResult conversionResult = TextureConverter.ConvertTextureFile(
					tempSourcePath,
					tempConvertedPath,
					assetType,
					columns > 0 ? columns : null,
					rows > 0 ? rows : null,
					descriptor.Kind == AssetWorkflowKinds.SpellSpritesheets ? 20.0f : null);
				if (!conversionResult.Success)
				{
					throw new InvalidOperationException($"Texture conversion failed: {conversionResult.ErrorMessage}");
				}
			}
			else if (descriptor.OutputKind == AssetWorkflowOutputKind.Animation)
			{
				ConvertGeneratedAnimation(sourceVersion, assetName, tempConvertedPath);
			}
			else
			{
				AudioConversionResult conversionResult = AudioConverter.ConvertToRaud(
					sourceVersion.OutputPath,
					tempConvertedPath,
					string.Equals(manifestCategory, "Music", StringComparison.Ordinal) ? "Music" : "SoundEffect");
				if (!conversionResult.Success)
				{
					throw new InvalidOperationException($"Audio conversion failed: {conversionResult.ErrorMessage}");
				}
			}

			if (!File.Exists(tempConvertedPath))
			{
				throw new InvalidOperationException("Conversion did not produce an output file.");
			}

			AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
			AssetWorkflowQueue.WaitWhilePaused();
			byte[] convertedBytes = File.ReadAllBytes(tempConvertedPath);
			string destinationDirectory = Path.Combine(workspacePath, "Assets", subFolder);
			string destinationFileName = $"{assetName}{descriptor.FinalizedExtension}";
			if (!isAlternate)
			{
				Directory.CreateDirectory(destinationDirectory);
				destinationFileName = MapAssetHelper.ResolveUniqueFileName(destinationDirectory, destinationFileName);
			}
			string localLibraryHash = LocalGeneratedAssetLibrary.StoreFinalizedAsset(
				convertedBytes,
				descriptor.FinalizedExtension,
				manifestCategory,
				destinationFileName,
				["ai", "generated", descriptor.Kind, assetName]);
			File.WriteAllBytes(finalizeOutputPath, convertedBytes);
			string blake3Hash = RealmMetadataHelper.ComputeBlake3(convertedBytes, descriptor.FinalizedExtension);
			string destinationPath;
			if (isAlternate)
			{
				AlternateAiAssetGenerationStore.RecordAlternate(alternateReferenceBlake3, localLibraryHash);
				destinationPath = finalizeOutputPath;
			}
			else
			{
				destinationPath = Path.Combine(destinationDirectory, destinationFileName);
				File.WriteAllBytes(destinationPath, convertedBytes);
				MapAssetHelper.UpdateManifestAsset(workspacePath, manifestCategory, destinationFileName, blake3Hash);
			}

			var version = new WorkflowVersion
			{
				VersionId = finalizeVersionId,
				Stage = descriptor.FinalizeStage,
				ParentVersionId = sourceVersion.VersionId,
				OutputPath = destinationPath,
				Prompt = sourceVersion.Prompt,
				CreatedUtc = DateTime.UtcNow.ToString("O"),
				Metadata = new Dictionary<string, string>
				{
					["WorkflowKind"] = descriptor.Kind,
					["Variant"] = variant,
					["GeneratedVersionId"] = sourceVersion.VersionId,
					["SourcePath"] = sourceVersion.OutputPath,
					["QueueAssetPath"] = finalizeOutputPath,
					["WorkspacePath"] = workspacePath,
					["AssetName"] = assetName,
					["ManifestCategory"] = manifestCategory,
					["SubFolder"] = subFolder,
					["Blake3Hash"] = blake3Hash,
					["LocalLibraryHash"] = localLibraryHash
				}
			};
			if (isAlternate)
			{
				version.Metadata[AssetWorkflowService.RegenerateReferenceAssetBlake3Option] = alternateReferenceBlake3;
				version.Metadata["AlternateAsset"] = "True";
			}
			AssetWorkflowQueueStore.UpdateItem(itemId, storedItem =>
			{
				storedItem.Versions.Add(version);
				return true;
			});
			log(string.Format(TranslationServer.Translate("Finalized asset saved to {0}"), destinationPath));
			return new GenericAssetFinalizationOutcome
			{
				ItemId = itemId,
				WorkflowKind = descriptor.Kind,
				VersionId = finalizeVersionId,
				WorkspacePath = workspacePath,
				DestinationPath = destinationPath,
				AssetName = assetName,
				Variant = variant,
				ManifestCategory = manifestCategory,
				WorkspaceSubFolder = subFolder,
				IsAlternate = isAlternate,
				LocalLibraryHash = localLibraryHash
			};
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[AssetFinalizeService] Generic finalization error: {ex.Message}");
			throw;
		}
		finally
		{
			try
			{
				if (Directory.Exists(tempWorkingDirectory)) Directory.Delete(tempWorkingDirectory, true);
			}
			catch
			{
			}
		}
	}

	private static void ConvertGeneratedAnimation(WorkflowVersion sourceVersion, string assetName, string tempConvertedPath)
	{
		string sourceExt = Path.GetExtension(sourceVersion.OutputPath).ToLowerInvariant();
		if (sourceExt is ".glb" or ".gltf")
		{
			var extracted = MixamoAnimationImporter.ExtractAnimationsFromGlb(sourceVersion.OutputPath);
			if (extracted.Count == 0)
			{
				throw new InvalidOperationException("The generated animation GLB contains no animation clips.");
			}

			string preferredClip = sourceVersion.Metadata.TryGetValue("ClipName", out string? storedClipName) ? storedClipName : string.Empty;
			bool found = false;
			(string AnimationName, RealmAnimationData Data) chosen = default;
			if (!string.IsNullOrWhiteSpace(preferredClip))
			{
				foreach (var candidate in extracted)
				{
					if (candidate.AnimationName.Equals(preferredClip, StringComparison.OrdinalIgnoreCase))
					{
						chosen = candidate;
						found = true;
						break;
					}
				}
			}

			if (!found) chosen = extracted[0];
			chosen.Data.Name = assetName;
			RealmAnimationSerializer.SaveToFile(tempConvertedPath, chosen.Data);
			return;
		}

		if (sourceExt != ".ranim")
		{
			throw new InvalidOperationException($"Unsupported animation output format: {sourceExt}");
		}

		RealmAnimationData? existing = RealmAnimationSerializer.LoadFromFile(sourceVersion.OutputPath);
		if (existing == null)
		{
			throw new InvalidOperationException("The generated animation file could not be read.");
		}

		existing.Name = assetName;
		RealmAnimationSerializer.SaveToFile(tempConvertedPath, existing);
	}

	private static void ApplyGenericFinalizedAsset(GenericAssetFinalizationOutcome outcome, Action<string>? onImported)
	{
		if (AssetWorkflowQueueStore.GetItem(outcome.ItemId) == null) return;
		try
		{
			string fileName = Path.GetFileName(outcome.DestinationPath);
			string templateBaseName = Path.GetFileNameWithoutExtension(fileName);
			GameContext.MetadataService.UpdateMetadata(outcome.WorkspacePath, metadata =>
			{
				UpdateGenericMetadata(outcome, metadata, templateBaseName, fileName);
			});
			GameContext.MetadataService.CleanMetadata(outcome.WorkspacePath);
			if (outcome.WorkflowKind == AssetWorkflowKinds.Animation)
			{
				AnimationRetargetingService.ClearCache();
			}
			if (outcome.WorkflowKind == AssetWorkflowKinds.VoiceSet)
			{
				GameContext.AudioService?.InvalidateAudioSet(outcome.DestinationPath);
			}

			GameContext.AssetIndexService?.RefreshLocalGeneratedAssets();
			string activeWorkspacePath = MapWorkspaceService.GetActiveWorkspacePath();
			bool isActiveWorkspace = string.Equals(Path.GetFullPath(activeWorkspacePath), Path.GetFullPath(outcome.WorkspacePath), StringComparison.OrdinalIgnoreCase);
			if (isActiveWorkspace)
			{
				GameContext.AssetIndexService?.RescanAllDirectories();
				GameContext.MapEditorHud?.ReadMetadataAndRefreshTextures();
			}

			GameContext.MapEditorHud?.ShowFeedback(string.Format(TranslationServer.Translate("Finalized and imported asset '{0}'!"), fileName));
			onImported?.Invoke(fileName);
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[AssetFinalizeService] Failed to import finalized asset metadata: {ex.Message}");
		}
	}

	private static void UpdateGenericMetadata(GenericAssetFinalizationOutcome outcome, MapMetadata metadata, string templateBaseName, string fileName)
	{
		string slug = TemplateIDHelper.GenerateSlug(fileName);
		if (outcome.WorkflowKind == AssetWorkflowKinds.Decals)
		{
			string templateId = TemplateIDHelper.NormalizeTemplateID("decal", slug);
			metadata.Decals ??= new(StringComparer.OrdinalIgnoreCase);
			if (!metadata.Decals.ContainsKey(templateId))
			{
				metadata.Decals[templateId] = new DecalMetadata
				{
					TexturePath = fileName,
					Opacity = 1.0f,
					Brightness = 1.0f,
					Contrast = 1.0f,
					Saturation = 1.0f
				};
			}
			else
			{
				metadata.Decals[templateId].TexturePath = fileName;
			}
			return;
		}
		if (outcome.WorkflowKind == AssetWorkflowKinds.Tilesheets)
		{
			string templateId = TemplateIDHelper.NormalizeTemplateID("terrain", slug);
			metadata.Textures ??= new(StringComparer.OrdinalIgnoreCase);
			if (!metadata.Textures.TryGetValue(templateId, out TextureMetadata? texture) || texture == null)
			{
				texture = new TextureMetadata
				{
					TexturePath = fileName,
					SwatchIndex = FindFirstFreeTextureSlot(metadata.Textures),
					ScaleFactor = 1.0f,
					Brightness = 1.0f,
					Contrast = 1.0f,
					Saturation = 1.0f,
					TileMode = "Stochastic",
					DefaultPathingCode = 8 | 32 | 4,
					DecalBombingRules = new(),
					VfxBombingRules = new()
				};
				metadata.Textures[templateId] = texture;
			}
			else
			{
				texture.TexturePath = fileName;
			}
			string fullRtexPath = Path.Combine(outcome.WorkspacePath, "Assets", outcome.WorkspaceSubFolder, fileName);
			float scaleFactor = TextureConverter.CalculateLuminanceScaleFactor(fullRtexPath);
			texture.ScaleFactor = scaleFactor <= 0.0001f ? 1.0f : scaleFactor;
			return;
		}
		if (outcome.WorkflowKind == AssetWorkflowKinds.Icons)
		{
			string templateId = TemplateIDHelper.NormalizeTemplateID("icon", slug);
			metadata.Icons ??= new(StringComparer.OrdinalIgnoreCase);
			if (!metadata.Icons.TryGetValue(templateId, out IconMetadata? icon) || icon == null)
			{
				metadata.Icons[templateId] = new IconMetadata { TexturePath = fileName };
			}
			else
			{
				icon.TexturePath = fileName;
			}
			return;
		}
		if (outcome.WorkflowKind == AssetWorkflowKinds.SpellSpritesheets)
		{
			string templateId = TemplateIDHelper.NormalizeTemplateID("spritesheet", slug);
			metadata.VfxSpritesheets ??= new(StringComparer.OrdinalIgnoreCase);
			if (!metadata.VfxSpritesheets.TryGetValue(templateId, out VfxMetadata? vfx) || vfx == null)
			{
				metadata.VfxSpritesheets[templateId] = new VfxMetadata
				{
					TexturePath = fileName,
					Columns = 4,
					Rows = 4,
					Fps = 20.0f
				};
			}
			else
			{
				vfx.TexturePath = fileName;
				vfx.Columns = 4;
				vfx.Rows = 4;
			}
			return;
		}
		if (outcome.WorkflowKind == AssetWorkflowKinds.Skyboxes)
		{
			string templateId = TemplateIDHelper.NormalizeTemplateID("skybox", slug);
			metadata.Skyboxes ??= new(StringComparer.OrdinalIgnoreCase);
			if (!metadata.Skyboxes.TryGetValue(templateId, out SkyboxMetadata? skybox) || skybox == null)
			{
				metadata.Skyboxes[templateId] = new SkyboxMetadata { TexturePath = fileName };
			}
			else
			{
				skybox.TexturePath = fileName;
			}
			return;
		}
		if (outcome.WorkflowKind == AssetWorkflowKinds.Ribbons)
		{
			string templateId = TemplateIDHelper.NormalizeTemplateID("ribbon", slug);
			metadata.Ribbons ??= new(StringComparer.OrdinalIgnoreCase);
			if (!metadata.Ribbons.TryGetValue(templateId, out RibbonMetadata? ribbon) || ribbon == null)
			{
				metadata.Ribbons[templateId] = new RibbonMetadata { TexturePath = fileName };
			}
			else
			{
				ribbon.TexturePath = fileName;
			}
		}
	}

	private static int FindFirstFreeTextureSlot(Dictionary<string, TextureMetadata> textures)
	{
		var occupiedSlots = new bool[TextureSwatchSlots.MaxSlots];
		foreach (TextureMetadata existingTexture in textures.Values)
		{
			if (existingTexture != null && existingTexture.SwatchIndex >= 0 && existingTexture.SwatchIndex < TextureSwatchSlots.MaxSlots)
			{
				occupiedSlots[existingTexture.SwatchIndex] = true;
			}
		}
		int nextFreeSlot = TextureSwatchSlots.FirstFreeSlot(occupiedSlots);
		return nextFreeSlot < 0 ? 0 : nextFreeSlot;
	}

	public static bool QueueFinalization(
		string itemId,
		string texturedVersionId,
		string workspacePath,
		string assetName,
		ReferenceAssetKind? requestedAssetKind,
		bool autoRig,
		bool applyPlayerColor,
		string maskColor,
		WorkflowJobPriority priority,
		out string error,
		Action<string>? onImported = null,
		string? rigMode = null)
	{
		error = string.Empty;
		AssetWorkflowItem? item = AssetWorkflowQueueStore.GetItem(itemId);
		if (item == null)
		{
			error = $"Queued item '{itemId}' was not found.";
			return false;
		}
		if (item.IsCancelled)
		{
			error = "The queued item was cancelled.";
			return false;
		}

		WorkflowVersion? texturedVersion = ResolveTexturedVersion(item, texturedVersionId);
		if (texturedVersion == null || !File.Exists(texturedVersion.OutputPath))
		{
			error = "No textured GLB model is available to finalize.";
			return false;
		}

		if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath))
		{
			error = "No map workspace is open.";
			return false;
		}

		ReferenceAssetKind assetKind = ResolveAssetKind(item, texturedVersion, requestedAssetKind);
		string cleanName = NormalizeAssetName(assetName, texturedVersion.VersionId);
		if (cleanName.Length == 0)
		{
			error = "Asset name is empty after sanitizing.";
			return false;
		}

		string cleanedMaskColor = string.IsNullOrWhiteSpace(maskColor) ? DefaultMaskColor : maskColor.Trim();
		if (!cleanedMaskColor.StartsWith('#')) cleanedMaskColor = "#" + cleanedMaskColor;
		string normalizedRigMode = NormalizeRigMode(rigMode, autoRig);
		bool shouldAutoRig = assetKind == ReferenceAssetKind.Character && normalizedRigMode != RigModeNone;
		bool rigGeneric = normalizedRigMode == RigModeGeneric;
		string stepRigMode = shouldAutoRig ? normalizedRigMode : RigModeNone;
		bool shouldMaskPlayerColor = (assetKind is ReferenceAssetKind.Character or ReferenceAssetKind.Building) && applyPlayerColor;
		string title = string.Format(TranslationServer.Translate("Finalizing asset: {0}"), cleanName);

		var step = new AssetWorkflowStep
		{
			StepId = Guid.NewGuid().ToString("N"),
			Stage = AssetWorkflowService.Finalize3DStage,
			ModelKey = shouldAutoRig ? AssetWorkflowModelKeys.SkinTokens : AssetWorkflowModelKeys.AssetFinalize,
			DisplayName = title,
			State = AssetWorkflowStepState.Pending,
			Parameters = new Dictionary<string, string>(StringComparer.Ordinal)
			{
				["TexturedVersionId"] = texturedVersion.VersionId,
				["WorkspacePath"] = Path.GetFullPath(workspacePath),
				["AssetName"] = cleanName,
				["AssetKind"] = assetKind.ToString(),
				["AutoRig"] = shouldAutoRig.ToString(),
				["RigMode"] = stepRigMode,
				["RigGeneric"] = (shouldAutoRig && rigGeneric).ToString(),
				["ApplyPlayerColor"] = shouldMaskPlayerColor.ToString(),
				["MaskColor"] = cleanedMaskColor
			}
		};
		if (onImported != null)
		{
			AssetWorkflowQueue.RegisterStepCompletionCallback(step.StepId, result =>
			{
				if (!result.Success || string.IsNullOrWhiteSpace(result.OutputPath)) return;
				string fileName = Path.GetFileName(result.OutputPath);
				Callable.From(() => onImported(fileName)).CallDeferred();
			});
		}

		bool updated = AssetWorkflowQueueStore.UpdateItem(item.ItemId, storedItem =>
		{
			if (priority == WorkflowJobPriority.Foreground) storedItem.Priority = WorkflowJobPriority.Foreground;
			storedItem.Steps.Add(step);
			return true;
		});
		if (!updated)
		{
			error = "Could not update the queued item.";
			return false;
		}
		AssetWorkflowQueue.Wake();
		return true;
	}

	private static GenerationResult ExecuteFinalize3DStep(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		AssetWorkflowItem? currentItem = AssetWorkflowQueueStore.GetItem(item.ItemId);
		if (currentItem == null) return new GenerationResult(false, Error: "The queued item was removed.");
		string texturedVersionId = step.Parameters.TryGetValue("TexturedVersionId", out string? storedTexturedVersionId) ? storedTexturedVersionId : string.Empty;
		WorkflowVersion? texturedVersion = ResolveTexturedVersion(currentItem, texturedVersionId);
		if (texturedVersion == null || !File.Exists(texturedVersion.OutputPath))
		{
			return new GenerationResult(false, Error: "No textured GLB model is available to finalize.");
		}

		string workspacePath = step.Parameters.TryGetValue("WorkspacePath", out string? storedWorkspace) && !string.IsNullOrWhiteSpace(storedWorkspace)
			? storedWorkspace
			: currentItem.WorkspacePath;
		if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath))
		{
			return new GenerationResult(false, Error: "No map workspace is open.");
		}

		ReferenceAssetKind? requestedAssetKind = null;
		if (step.Parameters.TryGetValue("AssetKind", out string? storedAssetKind)
			&& !string.IsNullOrWhiteSpace(storedAssetKind)
			&& Enum.TryParse(storedAssetKind, true, out ReferenceAssetKind parsedKind))
		{
			requestedAssetKind = parsedKind;
		}

		ReferenceAssetKind assetKind = ResolveAssetKind(currentItem, texturedVersion, requestedAssetKind);
		string assetName = step.Parameters.TryGetValue("AssetName", out string? storedAssetName) ? storedAssetName : string.Empty;
		if (string.IsNullOrWhiteSpace(assetName) && currentItem.Options.TryGetValue("AssetName", out string? itemAssetName))
		{
			assetName = itemAssetName;
		}

		string cleanName = NormalizeAssetName(assetName, texturedVersion.VersionId);
		if (cleanName.Length == 0)
		{
			return new GenerationResult(false, Error: "Asset name is empty after sanitizing.");
		}

		string rigMode = step.Parameters.TryGetValue("RigMode", out string? storedRigMode) && !string.IsNullOrWhiteSpace(storedRigMode)
			? storedRigMode
			: (currentItem.Options.TryGetValue("RigMode", out string? optionRigMode) ? optionRigMode : string.Empty);
		bool autoRig = ParseBoolParameter(step, "AutoRig", ParseBoolOption(currentItem, "RiggedHumanoid", true));
		if (!string.IsNullOrWhiteSpace(rigMode))
		{
			autoRig = !string.Equals(rigMode, RigModeNone, StringComparison.OrdinalIgnoreCase);
		}
		bool rigGeneric = ParseBoolParameter(step, "RigGeneric", string.Equals(rigMode, RigModeGeneric, StringComparison.OrdinalIgnoreCase));
		bool applyPlayerColor = ParseBoolParameter(step, "ApplyPlayerColor", ParseBoolOption(currentItem, "ApplyPlayerColor", false));
		string maskColor = step.Parameters.TryGetValue("MaskColor", out string? storedMaskColor) && !string.IsNullOrWhiteSpace(storedMaskColor)
			? storedMaskColor
			: (currentItem.Options.TryGetValue("MaskColor", out string? itemMaskColor) ? itemMaskColor : DefaultMaskColor);
		string cleanedMaskColor = string.IsNullOrWhiteSpace(maskColor) ? DefaultMaskColor : maskColor.Trim();
		if (!cleanedMaskColor.StartsWith('#')) cleanedMaskColor = "#" + cleanedMaskColor;
		bool shouldAutoRig = assetKind == ReferenceAssetKind.Character && autoRig;
		bool shouldMaskPlayerColor = (assetKind is ReferenceAssetKind.Character or ReferenceAssetKind.Building) && applyPlayerColor;
		string finalizeVersionId = Guid.NewGuid().ToString("N");
		string finalizeOutputPath = AssetWorkflowQueueStore.CreateStageOutputPath(currentItem.ItemId, AssetWorkflowService.FinalizeStage, ".rmesh");
		string alternateReferenceBlake3 = GetAlternateReferenceBlake3(currentItem);
		AssetFinalizationOutcome outcome = ExecuteFinalization(
			currentItem.ItemId,
			finalizeVersionId,
			texturedVersion,
			Path.GetFullPath(workspacePath),
			cleanName,
			assetKind,
			shouldAutoRig,
			shouldMaskPlayerColor,
			rigGeneric,
			cleanedMaskColor,
			finalizeOutputPath,
			log,
			alternateReferenceBlake3);
		AssetWorkflowQueueStore.UpdateStep(currentItem.ItemId, step.StepId, currentStep =>
		{
			currentStep.OutputVersionId = finalizeVersionId;
		}, persist: false);
		if (outcome.IsAlternate)
		{
			string alternateName = outcome.AssetName;
			Callable.From(() => NotifyAlternateFinalized(alternateName)).CallDeferred();
		}
		else
		{
			AssetFinalizationOutcome completedOutcome = outcome;
			Callable.From(() => ApplyFinalizedAsset(completedOutcome, null)).CallDeferred();
		}
		return new GenerationResult(true, outcome.DestinationPath);
	}

	private static bool ParseBoolParameter(AssetWorkflowStep step, string key, bool fallback)
	{
		return step.Parameters.TryGetValue(key, out string? value) && bool.TryParse(value, out bool parsed) ? parsed : fallback;
	}

	private static bool ParseBoolOption(AssetWorkflowItem item, string key, bool fallback)
	{
		return item.Options.TryGetValue(key, out string? value) && bool.TryParse(value, out bool parsed) ? parsed : fallback;
	}

	private static WorkflowVersion? ResolveTexturedVersion(AssetWorkflowItem item, string texturedVersionId)
	{
		string trimmedId = texturedVersionId?.Trim() ?? string.Empty;
		if (trimmedId.Length > 0)
		{
			return item.Versions.FirstOrDefault(version => string.Equals(version.VersionId, trimmedId, StringComparison.Ordinal));
		}

		return item.Versions.LastOrDefault(version => version.Stage == AssetWorkflowService.TexturedMeshStage);
	}

	private static ReferenceAssetKind ResolveAssetKind(AssetWorkflowItem item, WorkflowVersion texturedVersion, ReferenceAssetKind? requestedAssetKind)
	{
		if (requestedAssetKind.HasValue) return requestedAssetKind.Value;

		string? referenceVersionId = null;
		if (texturedVersion.Metadata.TryGetValue("ReferenceVersionId", out string? storedReferenceId) && !string.IsNullOrWhiteSpace(storedReferenceId))
		{
			referenceVersionId = storedReferenceId;
		}
		else
		{
			referenceVersionId = texturedVersion.ParentVersionId;
		}

		WorkflowVersion? referenceVersion = referenceVersionId == null
			? null
			: item.Versions.FirstOrDefault(version => string.Equals(version.VersionId, referenceVersionId, StringComparison.Ordinal));
		if (referenceVersion != null
			&& TryReadAssetKind(referenceVersion, out ReferenceAssetKind referenceKind))
		{
			return referenceKind;
		}

		if (texturedVersion.Metadata.TryGetValue("MeshVersionId", out string? meshVersionId)
			&& !string.IsNullOrWhiteSpace(meshVersionId))
		{
			WorkflowVersion? meshVersion = item.Versions.FirstOrDefault(version => string.Equals(version.VersionId, meshVersionId, StringComparison.Ordinal));
			if (meshVersion != null && TryReadAssetKind(meshVersion, out ReferenceAssetKind meshKind))
			{
				return meshKind;
			}
		}

		return ReferenceAssetKind.Prop;
	}

	private static bool TryReadAssetKind(WorkflowVersion version, out ReferenceAssetKind assetKind)
	{
		assetKind = ReferenceAssetKind.Prop;
		return version.Metadata.TryGetValue("AssetKind", out string? storedKind)
			&& !string.IsNullOrWhiteSpace(storedKind)
			&& Enum.TryParse(storedKind, true, out assetKind);
	}

	public static string NormalizeAssetName(string? assetName, string fallback)
	{
		return AssetWorkflowService.NormalizeAssetName(assetName, fallback);
	}

	private static AssetFinalizationOutcome ExecuteFinalization(
		string itemId,
		string finalizeVersionId,
		WorkflowVersion texturedVersion,
		string workspacePath,
		string assetName,
		ReferenceAssetKind assetKind,
		bool autoRig,
		bool applyPlayerColor,
		bool rigGeneric,
		string maskColor,
		string finalizeOutputPath,
		Action<string> log,
		string alternateReferenceBlake3)
	{
		bool isAlternate = alternateReferenceBlake3.Length > 0;
		string tempWorkingDirectory = Path.Combine(Path.GetTempPath(), $"realm_asset_finalize_{Guid.NewGuid():N}");
		Directory.CreateDirectory(tempWorkingDirectory);
		try
		{
			long finalizeStartTimestamp = WorkflowTiming.Start();
			AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
			long prepareCopyStartTimestamp = WorkflowTiming.Start();
			string currentPath = Path.Combine(tempWorkingDirectory, $"{assetName}_source.glb");
			GenerationResult prepareResult = WorkflowIntermediateStore.ExtractMeshAsGlb(texturedVersion.OutputPath, currentPath);
			if (!prepareResult.Success)
			{
				return FailFinalization(prepareResult.Error ?? "Could not read the generated model.");
			}
			WorkflowTiming.Record("finalize.prepare_copy", prepareCopyStartTimestamp);
			log(string.Format(TranslationServer.Translate("Preparing {0} for finalization..."), assetName));

			const int maxTextureResolution = 1024;
			if (autoRig)
			{
				AssetWorkflowQueue.WaitWhilePaused();
				log(TranslationServer.Translate("Optimizing the base mesh before auto-rigging..."));
				string baseMeshPath = Path.Combine(tempWorkingDirectory, $"{assetName}_base.glb");
				long baseMeshStartTimestamp = WorkflowTiming.Start();
				OptimizationResult optimizationResult = new GlbOptimizer().PrepareForAutoRiggingFile(currentPath, baseMeshPath, maxTextureResolution);
				WorkflowTiming.Record("finalize.base_mesh_prepare", baseMeshStartTimestamp);
				if (!optimizationResult.Success)
				{
					return FailFinalization($"Base mesh optimization failed: {optimizationResult.ErrorMessage}");
				}
				currentPath = baseMeshPath;

				AssetWorkflowQueue.WaitWhilePaused();
				log(rigGeneric
					? TranslationServer.Translate("Auto-rigging generic skeleton...")
					: TranslationServer.Translate("Auto-rigging humanoid skeleton..."));
				string riggedPath = Path.Combine(tempWorkingDirectory, $"{assetName}_rigged.glb");
				long rigStartTimestamp = WorkflowTiming.Start();
				var rigOptions = new GlbAutoRiggerOptions
				{
					LogCallback = message => log(message)
				};
				GlbAutoRiggerResult rigResult = rigGeneric
					? GlbAutoRigger.RigGeneric(currentPath, riggedPath, rigOptions)
					: GlbAutoRigger.RigHumanoid(currentPath, riggedPath, rigOptions);
				WorkflowTiming.Record("finalize.auto_rig", rigStartTimestamp);
				if (!rigResult.Success)
				{
					return FailFinalization($"Auto-rigging failed: {rigResult.ErrorMessage}");
				}
				string riggedOutputPath = AssetWorkflowQueueStore.CreateStageOutputPath(itemId, AssetWorkflowService.RiggedMeshStage, WorkflowIntermediateStore.MeshExtension);
				File.Copy(riggedPath, riggedOutputPath, overwrite: true);
				AddStageVersion(itemId, AssetWorkflowService.RiggedMeshStage, texturedVersion, riggedOutputPath, assetName);
				currentPath = riggedPath;
			}

			string effectiveChromaKey = string.Empty;
			if (applyPlayerColor)
			{
				AssetWorkflowQueue.WaitWhilePaused();
				log(string.Format(TranslationServer.Translate("Applying player color mask ({0})..."), maskColor));
				string maskedPath = Path.Combine(tempWorkingDirectory, $"{assetName}_masked.glb");
				long maskStartTimestamp = WorkflowTiming.Start();
				GlbPlayerColorResult maskResult = GlbPlayerColorProcessor.ProcessFile(currentPath, maskedPath, new GlbPlayerColorOptions
				{
					ChromaKey = maskColor,
					AutoCorrectChromaKey = true
				});
				WorkflowTiming.Record("finalize.player_color_mask", maskStartTimestamp);
				if (!maskResult.Success)
				{
					return FailFinalization($"Player color mask failed: {maskResult.ErrorMessage}");
				}
				effectiveChromaKey = string.IsNullOrWhiteSpace(maskResult.DetectedChromaKey) ? maskColor : maskResult.DetectedChromaKey;
				currentPath = maskedPath;
			}

			AssetWorkflowQueue.WaitWhilePaused();
			AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
			log(TranslationServer.Translate("Converting the finalized model to .rmesh..."));
			string canonicalAssetType = GetCanonicalAssetType(assetKind);
			string subFolder = GetModelSubFolder(assetKind);
			string destinationDirectory = Path.Combine(workspacePath, "Assets", "models", subFolder);
			string destinationFileName = $"{assetName}.rmesh";
			if (!isAlternate)
			{
				Directory.CreateDirectory(destinationDirectory);
				destinationFileName = MapAssetHelper.ResolveUniqueFileName(destinationDirectory, destinationFileName);
			}
			string destinationPath = Path.Combine(destinationDirectory, destinationFileName);
			string tempRmeshPath = Path.Combine(tempWorkingDirectory, destinationFileName);

			long encodeReferenceStartTimestamp = WorkflowTiming.Start();
			byte[]? sourceProfileImageWebp = EncodeReferenceImage(ResolveReferenceImagePath(itemId, texturedVersion), tempWorkingDirectory);
			WorkflowTiming.Record("finalize.encode_reference_webp", encodeReferenceStartTimestamp);
			long convertStartTimestamp = WorkflowTiming.Start();
			ModelConversionResult conversionResult = ModelConverter.ConvertToRmesh(
				currentPath,
				tempRmeshPath,
				canonicalAssetType,
				force: true,
				options: new OptimizationOptions
				{
					SimplificationRatio = 0.5f,
					MaxTextureResolution = maxTextureResolution,
					ForceReDecimate = true,
					CanonicalSizeTargetMeters = GlbSizeNormalizer.DefaultTargetSizeMeters
				},
				chromaKey: applyPlayerColor ? effectiveChromaKey : null,
				sourceProfileImageWebp: sourceProfileImageWebp);
			WorkflowTiming.Record("finalize.convert_to_rmesh", convertStartTimestamp);
			if (!conversionResult.Success)
			{
				return FailFinalization($"Conversion failed: {conversionResult.ErrorMessage}");
			}
			if (conversionResult.OptimizedGlbBytes == null || conversionResult.OptimizedGlbBytes.Length == 0)
			{
				return FailFinalization("Conversion failed: optimized GLB output is missing.");
			}
			string lodOutputPath = AssetWorkflowQueueStore.CreateStageOutputPath(itemId, AssetWorkflowService.LodMeshStage, WorkflowIntermediateStore.MeshExtension);
			File.WriteAllBytes(lodOutputPath, conversionResult.OptimizedGlbBytes);
			AddStageVersion(itemId, AssetWorkflowService.LodMeshStage, texturedVersion, lodOutputPath, assetName);

			long writeStartTimestamp = WorkflowTiming.Start();
			byte[] finalRmeshBytes = conversionResult.OutputBytes != null && conversionResult.OutputBytes.Length > 0
				? conversionResult.OutputBytes
				: File.ReadAllBytes(tempRmeshPath);
			File.WriteAllBytes(tempRmeshPath, finalRmeshBytes);
			string[] tags = Array.Empty<string>();
			string localLibraryHash = LocalGeneratedAssetLibrary.StoreFinalizedAsset(
				finalRmeshBytes,
				".rmesh",
				canonicalAssetType,
				destinationFileName,
				["ai", "generated", AssetWorkflowService.Reference3DWorkflowKind, assetKind.ToString(), assetName]);
			File.WriteAllBytes(finalizeOutputPath, finalRmeshBytes);
			string blake3Hash = RealmMetadataHelper.ComputeBlake3(finalRmeshBytes, ".rmesh");
			if (isAlternate)
			{
				AlternateAiAssetGenerationStore.RecordAlternate(alternateReferenceBlake3, localLibraryHash);
				destinationPath = finalizeOutputPath;
			}
			else
			{
				byte[] copiedFinalBytes = File.ReadAllBytes(finalizeOutputPath);
				File.WriteAllBytes(destinationPath, copiedFinalBytes);
				MapAssetHelper.UpdateManifestAsset(workspacePath, canonicalAssetType, destinationFileName, blake3Hash);
			}
			WorkflowTiming.Record("finalize.write_and_manifest", writeStartTimestamp);

			var version = new WorkflowVersion
			{
				VersionId = finalizeVersionId,
				Stage = AssetWorkflowService.FinalizeStage,
				ParentVersionId = texturedVersion.VersionId,
				OutputPath = destinationPath,
				Prompt = texturedVersion.Prompt,
				Tags = string.Empty,
				CreatedUtc = DateTime.UtcNow.ToString("O"),
				Metadata = new Dictionary<string, string>
				{
					["TexturedVersionId"] = texturedVersion.VersionId,
					["SourceGlbPath"] = texturedVersion.OutputPath,
					["QueueRmeshPath"] = finalizeOutputPath,
					["WorkspacePath"] = workspacePath,
					["AssetName"] = assetName,
					["AssetKind"] = assetKind.ToString(),
					["SubFolder"] = subFolder,
					["AutoRigged"] = autoRig.ToString(),
					["RigMode"] = autoRig ? (rigGeneric ? RigModeGeneric : RigModeHumanoid) : RigModeNone,
					["PlayerColorMasked"] = applyPlayerColor.ToString(),
					["ChromaKey"] = applyPlayerColor ? effectiveChromaKey : string.Empty,
					["Blake3Hash"] = blake3Hash,
					["LocalLibraryHash"] = localLibraryHash,
					["Tags"] = string.Empty
				}
			};
			if (isAlternate)
			{
				version.Metadata[AssetWorkflowService.RegenerateReferenceAssetBlake3Option] = alternateReferenceBlake3;
				version.Metadata["AlternateAsset"] = "True";
			}
			AssetWorkflowQueueStore.UpdateItem(itemId, storedItem =>
			{
				storedItem.Versions.Add(version);
				return true;
			});

			AssetFinalizationOutcome outcome = new()
			{
				ItemId = itemId,
				FinalizeVersionId = finalizeVersionId,
				TexturedVersionId = texturedVersion.VersionId,
				WorkspacePath = workspacePath,
				DestinationPath = destinationPath,
				AssetName = assetName,
				AssetKind = assetKind,
				AutoRigged = autoRig,
				RigMode = autoRig ? (rigGeneric ? RigModeGeneric : RigModeHumanoid) : RigModeNone,
				PlayerColorMasked = applyPlayerColor,
				ChromaKey = applyPlayerColor ? effectiveChromaKey : string.Empty,
				Tags = tags,
				Blake3Hash = blake3Hash,
				IsAlternate = isAlternate,
				LocalLibraryHash = localLibraryHash
			};
			WorkflowTiming.Record("stage.finalize", finalizeStartTimestamp, $"asset={assetName} kind={assetKind}");
			log(string.Format(TranslationServer.Translate("Finalized asset saved to {0}"), destinationPath));
			return outcome;
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[AssetFinalizeService] Finalization error: {ex.Message}");
			return FailFinalization(ex.Message);
		}
		finally
		{
			try
			{
				if (Directory.Exists(tempWorkingDirectory)) Directory.Delete(tempWorkingDirectory, true);
			}
			catch
			{
			}
		}
	}

	private static AssetFinalizationOutcome FailFinalization(string message)
	{
		throw new InvalidOperationException(message);
	}

	private static void AddStageVersion(string itemId, string stage, WorkflowVersion texturedVersion, string outputPath, string assetName)
	{
		var version = new WorkflowVersion
		{
			VersionId = Guid.NewGuid().ToString("N"),
			Stage = stage,
			ParentVersionId = texturedVersion.VersionId,
			OutputPath = outputPath,
			Prompt = texturedVersion.Prompt,
			Tags = string.Empty,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			Metadata = new Dictionary<string, string>
			{
				["TexturedVersionId"] = texturedVersion.VersionId,
				["AssetName"] = assetName
			}
		};
		AssetWorkflowQueueStore.UpdateItem(itemId, storedItem =>
		{
			storedItem.Versions.Add(version);
			return true;
		});
	}

	private static string ResolveReferenceImagePath(string itemId, WorkflowVersion texturedVersion)
	{
		AssetWorkflowItem? item = AssetWorkflowQueueStore.GetItem(itemId);
		if (item == null) return string.Empty;
		string? referenceVersionId = texturedVersion.Metadata.TryGetValue("ReferenceVersionId", out string? storedReferenceId) && !string.IsNullOrWhiteSpace(storedReferenceId)
			? storedReferenceId
			: texturedVersion.ParentVersionId;
		WorkflowVersion? referenceVersion = FindVersion(item, referenceVersionId) ?? ResolveReferenceStageVersion(item, texturedVersion);
		WorkflowVersion? cutoutVersion = ResolveReferenceCutoutVersion(item, referenceVersion);
		return cutoutVersion != null && File.Exists(cutoutVersion.OutputPath) ? cutoutVersion.OutputPath : string.Empty;
	}

	private static WorkflowVersion? ResolveReferenceCutoutVersion(AssetWorkflowItem item, WorkflowVersion? referenceVersion)
	{
		WorkflowVersion? chainRoot = FindReferenceChainRoot(item, referenceVersion);
		if (chainRoot != null)
		{
			WorkflowVersion? reposedCutout = null;
			WorkflowVersion? cutout = null;
			foreach (WorkflowVersion candidate in item.Versions)
			{
				if (!string.Equals(candidate.Stage, AssetWorkflowService.ReferenceImageStage, StringComparison.Ordinal)) continue;
				if (!File.Exists(candidate.OutputPath)) continue;
				WorkflowVersion? candidateRoot = FindReferenceChainRoot(item, candidate);
				if (candidateRoot == null || !string.Equals(candidateRoot.VersionId, chainRoot.VersionId, StringComparison.Ordinal)) continue;
				if (HasReposedAncestor(item, candidate)) reposedCutout = candidate;
				else cutout = candidate;
			}

			WorkflowVersion? selectedCutout = reposedCutout ?? cutout;
			if (selectedCutout != null) return selectedCutout;
		}

		return item.Versions.LastOrDefault(version =>
			string.Equals(version.Stage, AssetWorkflowService.ReferenceImageStage, StringComparison.Ordinal)
			&& File.Exists(version.OutputPath));
	}

	private static WorkflowVersion? FindReferenceChainRoot(AssetWorkflowItem item, WorkflowVersion? version)
	{
		WorkflowVersion? current = version;
		WorkflowVersion? root = null;
		for (int depth = 0; current != null && depth <= item.Versions.Count; depth++)
		{
			root = current;
			current = FindVersion(item, current.ParentVersionId);
		}

		return root;
	}

	private static bool HasReposedAncestor(AssetWorkflowItem item, WorkflowVersion version)
	{
		WorkflowVersion? current = FindVersion(item, version.ParentVersionId);
		for (int depth = 0; current != null && depth <= item.Versions.Count; depth++)
		{
			if (string.Equals(current.Stage, AssetWorkflowService.ReferenceReposedStage, StringComparison.Ordinal)) return true;
			current = FindVersion(item, current.ParentVersionId);
		}

		return false;
	}

	private static WorkflowVersion? ResolveReferenceStageVersion(AssetWorkflowItem item, WorkflowVersion? version)
	{
		WorkflowVersion? current = version;
		for (int depth = 0; current != null && depth < item.Versions.Count; depth++)
		{
			if (string.Equals(current.Stage, AssetWorkflowService.ReferenceImageStage, StringComparison.Ordinal)
				|| string.Equals(current.Stage, AssetWorkflowService.ReferenceReposedStage, StringComparison.Ordinal)
				|| string.Equals(current.Stage, AssetWorkflowService.ReferenceSourceStage, StringComparison.Ordinal)
				|| string.Equals(current.Stage, AssetWorkflowService.ReferenceRawStage, StringComparison.Ordinal))
			{
				return current;
			}

			current = current.Metadata.TryGetValue("ReferenceVersionId", out string? storedId) && !string.IsNullOrWhiteSpace(storedId)
				? FindVersion(item, storedId)
				: FindVersion(item, current.ParentVersionId);
		}

		return null;
	}

	private static WorkflowVersion? FindVersion(AssetWorkflowItem item, string? versionId)
	{
		if (string.IsNullOrWhiteSpace(versionId)) return null;
		return item.Versions.FirstOrDefault(version => string.Equals(version.VersionId, versionId, StringComparison.Ordinal));
	}

	private static byte[]? EncodeReferenceImage(string referenceImagePath, string tempDirectory)
	{
		if (string.IsNullOrWhiteSpace(referenceImagePath) || !File.Exists(referenceImagePath)) return null;
		try
		{
			string encodePath = referenceImagePath;
			using (SKBitmap? bitmap = SKBitmap.Decode(referenceImagePath))
			{
				if (bitmap == null)
				{
					GameLog.LogError($"[AssetFinalizeService] Failed to decode reference image: {referenceImagePath}");
					return null;
				}

				if (bitmap.Width != SourceProfileImageResolution || bitmap.Height != SourceProfileImageResolution)
				{
					string resizedPath = Path.Combine(tempDirectory, "source_profile_1024.png");
					GenerationResult resizeResult = PbrReferenceImageProcessor.ResizeSquare(referenceImagePath, resizedPath, SourceProfileImageResolution);
					if (!resizeResult.Success)
					{
						GameLog.LogError($"[AssetFinalizeService] Failed to resize reference image: {resizeResult.Error}");
						return null;
					}
					encodePath = resizedPath;
				}
			}

			return ImageFormatConverter.EncodeWebpBytes(encodePath, RmeshFile.SourceProfileImageQuality);
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[AssetFinalizeService] Failed to encode reference image: {ex.Message}");
			return null;
		}
	}

	private static string GetCanonicalAssetType(ReferenceAssetKind assetKind)
	{
		return assetKind switch
		{
			ReferenceAssetKind.Character => "Character",
			ReferenceAssetKind.Building => "Building",
			ReferenceAssetKind.Weapon or ReferenceAssetKind.Projectile => "Item",
			_ => "Prop"
		};
	}

	private static string GetModelSubFolder(ReferenceAssetKind assetKind)
	{
		return assetKind switch
		{
			ReferenceAssetKind.Character => "units",
			ReferenceAssetKind.Building => "buildings",
			ReferenceAssetKind.Weapon or ReferenceAssetKind.Projectile => "items",
			_ => "props"
		};
	}

	private static void ApplyFinalizedAsset(AssetFinalizationOutcome outcome, Action<string>? onImported)
	{
		if (AssetWorkflowQueueStore.GetItem(outcome.ItemId) == null) return;
		try
		{
			long importStartTimestamp = WorkflowTiming.Start();
			(float defaultScale, float collisionRadius) = ModelImportNormalization.CalculateDefaultPlacement(outcome.DestinationPath, outcome.AssetKind.ToString());
			string fileName = Path.GetFileName(outcome.DestinationPath);
			string templateBaseName = Path.GetFileNameWithoutExtension(fileName);
			var (minY, autoYOffset) = ModelCache.CalculateModelBounds(outcome.DestinationPath, defaultScale);

			GameContext.MetadataService.UpdateMetadata(outcome.WorkspacePath, metadata =>
			{
				UpdateMetadataForKind(metadata, outcome.AssetKind, templateBaseName, fileName, defaultScale, defaultCollisionRadius: collisionRadius, autoYOffset, minY);
			});
			GameContext.MetadataService.CleanMetadata(outcome.WorkspacePath);

			GameContext.AssetIndexService?.RefreshLocalGeneratedAssets();
			string activeWorkspacePath = MapWorkspaceService.GetActiveWorkspacePath();
			bool isActiveWorkspace = string.Equals(Path.GetFullPath(activeWorkspacePath), Path.GetFullPath(outcome.WorkspacePath), StringComparison.OrdinalIgnoreCase);
			if (isActiveWorkspace)
			{
				GameContext.Host?.SetModelYOffset(fileName, autoYOffset);
				GameContext.Host?.SetModelScale(fileName, defaultScale);
				GameContext.Host?.FlushModelYOffsetSave();
				GameContext.Host?.LoadUnitMetadata(outcome.WorkspacePath);
				GameContext.AssetIndexService?.RescanAllDirectories();
				GameContext.MapEditorHud?.ReadMetadataAndRefreshTextures();
			}

			WorkflowTiming.Record("finalize.import_metadata", importStartTimestamp, $"asset={fileName}", outcome.ItemId);
			GameContext.MapEditorHud?.ShowFeedback(string.Format(TranslationServer.Translate("Finalized and imported asset '{0}'!"), fileName));
			onImported?.Invoke(fileName);
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[AssetFinalizeService] Failed to import finalized asset metadata: {ex.Message}");
		}
	}

	private static void UpdateMetadataForKind(
		MapMetadata metadata,
		ReferenceAssetKind assetKind,
		string templateBaseName,
		string fileName,
		float defaultScale,
		float defaultCollisionRadius,
		float autoYOffset,
		float minY)
	{
		if (assetKind == ReferenceAssetKind.Character)
		{
			string templateId = TemplateIDHelper.NormalizeTemplateID("unit", templateBaseName);
			bool updated = metadata.UpdateUnit(templateId, unit =>
			{
				unit.VisualMode = "Mesh";
				if (unit.CollisionCircle <= 0f && defaultCollisionRadius > 0f) unit.CollisionCircle = defaultCollisionRadius;
				if (float.IsFinite(minY) && Math.Abs(minY) > 0.0001f) unit.YOffset = ModelCache.RestingOffsetFor(minY, unit.Scale);
				return unit;
			});
			if (!updated)
			{
				metadata.AddOrUpdateUnit(new UnitMetadata
				{
					TemplateID = templateId,
					Name = templateBaseName,
					Description = string.Empty,
					ModelPath = fileName,
					VisualMode = "Mesh",
					Scale = defaultScale,
					CollisionCircle = defaultCollisionRadius,
					YOffset = autoYOffset,
					PathingType = 9,
					DespillPlayerColor = false,
					NormalizeLuminance = true
				});
			}
			return;
		}

		if (assetKind == ReferenceAssetKind.Building)
		{
			string templateId = TemplateIDHelper.NormalizeTemplateID("building", templateBaseName);
			bool updated = metadata.UpdateBuilding(templateId, building =>
			{
				building.VisualMode = "Mesh";
				if (building.CollisionCircle <= 0f && defaultCollisionRadius > 0f) building.CollisionCircle = defaultCollisionRadius;
				if (float.IsFinite(minY) && Math.Abs(minY) > 0.0001f) building.YOffset = ModelCache.RestingOffsetFor(minY, building.Scale);
				return building;
			});
			if (!updated)
			{
				metadata.AddOrUpdateBuilding(new UnitMetadata
				{
					TemplateID = templateId,
					Name = templateBaseName,
					Description = string.Empty,
					ModelPath = fileName,
					VisualMode = "Mesh",
					Scale = defaultScale,
					CollisionCircle = defaultCollisionRadius,
					YOffset = autoYOffset,
					PathingType = 32,
					DespillPlayerColor = false,
					NormalizeLuminance = true
				});
			}
			return;
		}

		if (assetKind is ReferenceAssetKind.Weapon or ReferenceAssetKind.Projectile)
		{
			string itemTemplateId = TemplateIDHelper.NormalizeTemplateID("item", templateBaseName);
			bool itemUpdated = metadata.UpdateItem(itemTemplateId, item =>
			{
				item.ModelPath = fileName;
				return item;
			});
			if (!itemUpdated)
			{
				metadata.AddOrUpdateItem(new ItemMetadata
				{
					TemplateID = itemTemplateId,
					Name = templateBaseName,
					Description = string.Empty,
					ItemClass = "consumable",
					CanDrop = true,
					ModelPath = fileName
				});
			}
			return;
		}

		string propTemplateId = TemplateIDHelper.NormalizeTemplateID("prop", templateBaseName);
		bool propUpdated = metadata.UpdateProp(propTemplateId, prop =>
		{
			prop.VisualMode = "Mesh";
			if (prop.CollisionCircle <= 0f && defaultCollisionRadius > 0f) prop.CollisionCircle = defaultCollisionRadius;
			if (float.IsFinite(minY) && Math.Abs(minY) > 0.0001f) prop.YOffset = ModelCache.RestingOffsetFor(minY, prop.Scale);
			return prop;
		});
		if (!propUpdated)
		{
			metadata.AddOrUpdateProp(new PropMetadata
			{
				TemplateID = propTemplateId,
				Name = templateBaseName,
				Description = string.Empty,
				ModelPath = fileName,
				VisualMode = "Mesh",
				Scale = defaultScale,
				CollisionCircle = defaultCollisionRadius,
				YOffset = autoYOffset,
				PathingType = 255,
				DespillPlayerColor = false,
				NormalizeLuminance = true,
				IgnorePlayerColor = true
			});
		}
	}
}
