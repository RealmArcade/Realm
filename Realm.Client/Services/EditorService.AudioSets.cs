using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Realm.Client.Core;
using Realm.EditorAPI;
using Realm.Shared;
using Realm.Shared.Audio;
using Realm.Shared.Generation;
using Realm.Shared.Generation.Workflows;

namespace Realm.Client.Services;

public partial class EditorService
{
	private string ResolveAudioSetWorkspacePath() => ResolveAiWorkspacePath();

	private string ResolveAudioSetArchivePath(string setPath, string workspacePath)
	{
		if (string.IsNullOrWhiteSpace(setPath)) return string.Empty;
		string trimmed = setPath.Trim();
		if (Path.IsPathRooted(trimmed)) return Path.GetFullPath(trimmed);
		string normalized = trimmed.Replace('\\', '/');
		string candidate = Path.Combine(workspacePath, normalized);
		if (normalized.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) || normalized.Contains('/'))
		{
			if (!candidate.EndsWith(".raud", StringComparison.OrdinalIgnoreCase)) candidate += ".raud";
			return Path.GetFullPath(candidate);
		}
		string name = normalized.EndsWith(".raud", StringComparison.OrdinalIgnoreCase) ? normalized : normalized + ".raud";
		return Path.GetFullPath(Path.Combine(workspacePath, "Assets", "audio", "sfx", name));
	}

	private static string NormalizeAudioSetName(string? rawName)
	{
		string name = (rawName ?? string.Empty).Trim();
		if (name.EndsWith(".raud", StringComparison.OrdinalIgnoreCase)) name = name[..^5];
		if (name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase)) name = Path.GetFileNameWithoutExtension(name);
		foreach (char invalid in Path.GetInvalidFileNameChars()) name = name.Replace(invalid, '_');
		name = name.Replace(' ', '_').ToLowerInvariant();
		while (name.Contains("__", StringComparison.Ordinal)) name = name.Replace("__", "_", StringComparison.Ordinal);
		return name.Trim('_');
	}

	private void AfterAudioSetSaved(string workspacePath, string archivePath)
	{
		string fileName = Path.GetFileName(archivePath);
		byte[] bytes = File.ReadAllBytes(archivePath);
		string blake3 = RealmMetadataHelper.ComputeBlake3(bytes, ".raud");
		MapAssetHelper.UpdateManifestAsset(workspacePath, "SoundEffect", fileName, blake3);
		GameContext.AudioService?.InvalidateAudioSet(archivePath);
		GameContext.AudioService?.InvalidateAudioSet(fileName);
		GameContext.AssetIndexService?.RefreshLocalGeneratedAssets();
		GameContext.AssetIndexService?.RescanAllDirectories();
		GameContext.MapEditorHud?.ReadMetadataAndRefreshTextures();
		GameContext.MapEditorHud?.ShowFeedback(string.Format(TranslationServer.Translate("Audio set saved: {0}"), fileName));
	}

	public EditorOperationResult CreateVoiceSet(string setName, string referenceClipPath, string voiceInstruction = "", string referenceText = "", string language = "English", string modelId = "", string displayName = "")
	{
		string workspacePath = ResolveAudioSetWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath)) return EditorOperationResult.Failed("No map workspace is open.");
		string cleanName = NormalizeAudioSetName(setName);
		if (cleanName.Length == 0) return EditorOperationResult.Failed("The voice set name is empty after sanitizing.");
		string archivePath = ResolveAudioSetArchivePath(cleanName, workspacePath);
		if (File.Exists(archivePath)) return EditorOperationResult.Failed($"The voice set '{Path.GetFileName(archivePath)}' already exists. Open it to add lines without replacing its profile.");
		if (string.IsNullOrWhiteSpace(referenceClipPath) || !File.Exists(referenceClipPath)) return EditorOperationResult.Failed("A reference voice clip file is required.");
		if (!AudioConverter.TryReadOggBytes(referenceClipPath, out byte[] oggBytes, out string conversionError)) return EditorOperationResult.Failed(conversionError);

		var profile = new AudioVoiceProfile
		{
			ProfileId = Guid.NewGuid().ToString("N"),
			ModelId = string.IsNullOrWhiteSpace(modelId) ? Qwen3TtsModel.ModelId : modelId.Trim(),
			ModelKind = "Base",
			Instruction = voiceInstruction ?? string.Empty,
			ReferenceEntry = "reference",
			ReferenceText = referenceText ?? string.Empty,
			Language = string.IsNullOrWhiteSpace(language) ? "English" : language.Trim(),
			CreatedUtc = DateTime.UtcNow.ToString("O")
		};
		profile.Parameters["cloning"] = "Base";
		profile.Parameters["model_package"] = "qwen3-tts";
		var referenceClip = new AudioClipInput
		{
			Entry = "reference",
			DisplayName = string.IsNullOrWhiteSpace(displayName) ? "Reference voice" : displayName.Trim(),
			Transcript = referenceText ?? string.Empty,
			Source = "supplied",
			AudioData = oggBytes,
			SourceData = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["source_file"] = Path.GetFileName(referenceClipPath) }
		};
		AudioSetOperationResult result = AudioSetService.CreateVoiceSet(archivePath, profile, referenceClip);
		if (!result.Success) return EditorOperationResult.Failed(result.Error);
		AfterAudioSetSaved(workspacePath, archivePath);
		return EditorOperationResult.Succeeded();
	}

	public EditorOperationResult CreateSoundSet(string setName, string[] clipPaths, string[]? eventTags = null)
	{
		string workspacePath = ResolveAudioSetWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath)) return EditorOperationResult.Failed("No map workspace is open.");
		string cleanName = NormalizeAudioSetName(setName);
		if (cleanName.Length == 0) return EditorOperationResult.Failed("The sound set name is empty after sanitizing.");
		if (clipPaths == null || clipPaths.Length == 0) return EditorOperationResult.Failed("At least one audio clip is required.");
		string archivePath = ResolveAudioSetArchivePath(cleanName, workspacePath);
		if (File.Exists(archivePath)) return EditorOperationResult.Failed($"The audio set '{Path.GetFileName(archivePath)}' already exists.");
		var inputs = new List<AudioClipInput>();
		for (int index = 0; index < clipPaths.Length; index++)
		{
			string path = clipPaths[index];
			if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return EditorOperationResult.Failed($"Audio clip not found: {path}");
			if (!AudioConverter.TryReadOggBytes(path, out byte[] oggBytes, out string error)) return EditorOperationResult.Failed(error);
			inputs.Add(new AudioClipInput
			{
				Entry = Path.GetFileNameWithoutExtension(path),
				DisplayName = Path.GetFileNameWithoutExtension(path),
				EventTags = eventTags,
				Source = "imported",
				AudioData = oggBytes,
				SourceData = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["source_file"] = Path.GetFileName(path) }
			});
		}
		AudioSetOperationResult result = AudioSetService.CreateSoundSet(archivePath, inputs);
		if (!result.Success) return EditorOperationResult.Failed(result.Error);
		AfterAudioSetSaved(workspacePath, archivePath);
		return EditorOperationResult.Succeeded();
	}

	public AudioSetInfo? GetAudioSetInfo(string setPath)
	{
		string workspacePath = ResolveAudioSetWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath)) return null;
		string archivePath = ResolveAudioSetArchivePath(setPath, workspacePath);
		AudioSetSnapshot? snapshot = AudioSetService.LoadFile(archivePath);
		if (snapshot == null) return null;
		AudioVoiceProfile? profile = snapshot.Document.VoiceProfile;
		return new AudioSetInfo
		{
			Path = snapshot.Path,
			Revision = snapshot.Revision,
			ArchiveKind = snapshot.Document.ArchiveKind.ToString(),
			ProfileId = profile?.ProfileId ?? string.Empty,
			ModelId = profile?.ModelId ?? string.Empty,
			ModelKind = profile?.ModelKind ?? string.Empty,
			Instruction = profile?.Instruction ?? string.Empty,
			ReferenceText = profile?.ReferenceText ?? string.Empty,
			ReferenceEntry = profile?.ReferenceEntry ?? string.Empty,
			ReferenceClipId = profile?.ReferenceClipId ?? string.Empty,
			Language = profile?.Language ?? string.Empty,
			Clips = snapshot.Document.Clips.Select(clip => new AudioSetClipInfo
			{
				ClipId = clip.ClipId,
				Entry = clip.Entry,
				DisplayName = clip.DisplayName,
				Transcript = clip.Transcript,
				EventTags = clip.EventTags ?? Array.Empty<string>(),
				Source = clip.Source
			}).ToArray()
		};
	}

	public EditorOperationResult AddVoiceSetLines(string setPath, string[] clipPaths, string[] clipEventTags, string[]? clipDisplayNames = null, string expectedRevision = "")
	{
		string workspacePath = ResolveAudioSetWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath)) return EditorOperationResult.Failed("No map workspace is open.");
		string archivePath = ResolveAudioSetArchivePath(setPath, workspacePath);
		AudioSetSnapshot? snapshot = AudioSetService.LoadFile(archivePath);
		if (snapshot == null) return EditorOperationResult.Failed($"Audio set not found: {setPath}");
		if (snapshot.Document.VoiceProfile == null) return EditorOperationResult.Failed("The selected archive has no voice profile.");
		string revision = string.IsNullOrWhiteSpace(expectedRevision) ? snapshot.Revision : expectedRevision.Trim();
		if (clipPaths == null || clipPaths.Length == 0) return EditorOperationResult.Failed("No clips were supplied.");

		var inputs = new List<AudioClipInput>();
		for (int index = 0; index < clipPaths.Length; index++)
		{
			string path = clipPaths[index];
			if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return EditorOperationResult.Failed($"Audio clip not found: {path}");
			if (!AudioConverter.TryReadOggBytes(path, out byte[] oggBytes, out string conversionError)) return EditorOperationResult.Failed(conversionError);
			string displayName = clipDisplayNames != null && index < clipDisplayNames.Length && !string.IsNullOrWhiteSpace(clipDisplayNames[index])
				? clipDisplayNames[index].Trim()
				: Path.GetFileNameWithoutExtension(path);
			string tagText = clipEventTags != null && index < clipEventTags.Length ? clipEventTags[index] ?? string.Empty : string.Empty;
			inputs.Add(new AudioClipInput
			{
				Entry = Path.GetFileNameWithoutExtension(path),
				DisplayName = displayName,
				Transcript = displayName,
				EventTags = tagText.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
				Source = "imported",
				AudioData = oggBytes,
				SourceData = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["source_file"] = Path.GetFileName(path) }
			});
		}

		AudioSetOperationResult result = AudioSetService.AddClips(archivePath, revision, inputs);
		if (!result.Success) return EditorOperationResult.Failed(result.Error);
		AfterAudioSetSaved(workspacePath, archivePath);
		return EditorOperationResult.Succeeded();
	}

	public EditorOperationResult UpdateAudioSetClip(string setPath, string clipId, string? displayName = null, string? transcript = null, string[]? eventTags = null)
	{
		string workspacePath = ResolveAudioSetWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath)) return EditorOperationResult.Failed("No map workspace is open.");
		string archivePath = ResolveAudioSetArchivePath(setPath, workspacePath);
		AudioSetSnapshot? snapshot = AudioSetService.LoadFile(archivePath);
		if (snapshot == null) return EditorOperationResult.Failed($"Audio set not found: {setPath}");
		AudioSetOperationResult result = AudioSetService.UpdateClip(archivePath, snapshot.Revision, new AudioClipUpdate
		{
			ClipId = clipId,
			DisplayName = displayName,
			Transcript = transcript,
			EventTags = eventTags
		});
		if (!result.Success) return EditorOperationResult.Failed(result.Error);
		AfterAudioSetSaved(workspacePath, archivePath);
		return EditorOperationResult.Succeeded();
	}

	public EditorOperationResult RemoveAudioSetClip(string setPath, string clipId, string expectedRevision = "")
	{
		string workspacePath = ResolveAudioSetWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath)) return EditorOperationResult.Failed("No map workspace is open.");
		string archivePath = ResolveAudioSetArchivePath(setPath, workspacePath);
		AudioSetSnapshot? snapshot = AudioSetService.LoadFile(archivePath);
		if (snapshot == null) return EditorOperationResult.Failed($"Audio set not found: {setPath}");
		string revision = string.IsNullOrWhiteSpace(expectedRevision) ? snapshot.Revision : expectedRevision.Trim();
		AudioSetOperationResult result = AudioSetService.RemoveClips(archivePath, revision, new[] { clipId });
		if (!result.Success) return EditorOperationResult.Failed(result.Error);
		AfterAudioSetSaved(workspacePath, archivePath);
		return EditorOperationResult.Succeeded();
	}

	public EditorOperationResult ExportAudioSetClip(string setPath, string clipId, string outputRaudPath)
	{
		string workspacePath = ResolveAudioSetWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath)) return EditorOperationResult.Failed("No map workspace is open.");
		string archivePath = ResolveAudioSetArchivePath(setPath, workspacePath);
		if (string.IsNullOrWhiteSpace(outputRaudPath)) return EditorOperationResult.Failed("An output .raud path is required.");
		string outputPath = Path.IsPathRooted(outputRaudPath) ? Path.GetFullPath(outputRaudPath) : Path.GetFullPath(Path.Combine(workspacePath, outputRaudPath));
		if (!outputPath.EndsWith(".raud", StringComparison.OrdinalIgnoreCase)) outputPath += ".raud";
		if (string.Equals(outputPath, archivePath, StringComparison.OrdinalIgnoreCase)) return EditorOperationResult.Failed("The exported clip path must be different from the set archive.");
		AudioSetOperationResult result = AudioSetService.ExportClipAsRaud(archivePath, clipId, outputPath);
		if (!result.Success) return EditorOperationResult.Failed(result.Error);
		return EditorOperationResult.Succeeded();
	}

	public AiAssetGenerationLaunchResult GenerateAiAssetVoiceSet(string subject, string existingSetPath = "", string referenceClipPath = "", string assetName = "", string sessionId = "", string eventTags = "")
	{
		string trimmedSubject = subject?.Trim() ?? string.Empty;
		if (trimmedSubject.Length == 0) return new AiAssetGenerationLaunchResult(false, "Subject is empty.", sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
		string workspacePath = ResolveAudioSetWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath))
			return new AiAssetGenerationLaunchResult(false, "No map workspace is open.", sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
		string existingArchive = string.Empty;
		if (!string.IsNullOrWhiteSpace(existingSetPath))
		{
			existingArchive = ResolveAudioSetArchivePath(existingSetPath, workspacePath);
			AudioSetSnapshot? snapshot = AudioSetService.LoadFile(existingArchive);
			if (snapshot?.Document.VoiceProfile == null)
				return new AiAssetGenerationLaunchResult(false, $"Voice set not found or it has no voice profile: {existingSetPath}", sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
		}
		string resolvedReference = string.Empty;
		if (!string.IsNullOrWhiteSpace(referenceClipPath))
		{
			resolvedReference = Path.IsPathRooted(referenceClipPath) ? referenceClipPath : Path.Combine(workspacePath, referenceClipPath);
			if (!File.Exists(resolvedReference))
				return new AiAssetGenerationLaunchResult(false, $"Reference clip not found: {referenceClipPath}", sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
			resolvedReference = Path.GetFullPath(resolvedReference);
		}
		string mapName = AssetWorkflowService.ResolveMapName(workspacePath);
		string itemId = AssetWorkflowService.QueueVoiceSetWorkflow(
			workspacePath, mapName, trimmedSubject, existingArchive, resolvedReference, assetName ?? string.Empty,
			WorkflowJobPriority.Foreground, string.IsNullOrWhiteSpace(sessionId) ? null : sessionId.Trim(), eventTags ?? string.Empty);
		if (string.IsNullOrEmpty(itemId))
			return new AiAssetGenerationLaunchResult(false, "The queued item was not found, was cancelled, or the voice set workflow could not be queued.", sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
		return new AiAssetGenerationLaunchResult(true, string.Empty, itemId, itemId, new[] { trimmedSubject });
	}

	public EditorOperationResult CommitAiVoiceSetLines(string sessionId, string setPath = "", string[]? versionIds = null, string[]? clipEventTags = null)
	{
		string workspacePath = ResolveAudioSetWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath)) return EditorOperationResult.Failed("No map workspace is open.");
		AssetWorkflowItem? item = AssetWorkflowQueueStore.GetItem(sessionId?.Trim() ?? string.Empty);
		if (item == null || !string.Equals(item.WorkflowKind, AssetWorkflowKinds.VoiceSet, StringComparison.Ordinal))
			return EditorOperationResult.Failed($"Voice set workflow session not found: {sessionId}");
		string archivePath = !string.IsNullOrWhiteSpace(setPath)
			? ResolveAudioSetArchivePath(setPath, workspacePath)
			: (item.Options.TryGetValue("VoiceSetArchivePath", out string? storedArchive) ? storedArchive : string.Empty);
		if (string.IsNullOrWhiteSpace(archivePath)) return EditorOperationResult.Failed("The voice set archive path is unknown.");
		if (!Path.IsPathRooted(archivePath)) archivePath = ResolveAudioSetArchivePath(archivePath, workspacePath);
		AudioSetSnapshot? snapshot = AudioSetService.LoadFile(archivePath);
		if (snapshot == null) return EditorOperationResult.Failed($"Voice set not found: {archivePath}");
		string expectedRevision = item.Options.TryGetValue("VoiceSetRevision", out string? storedRevision) && !string.IsNullOrWhiteSpace(storedRevision)
			? storedRevision
			: snapshot.Revision;
		var requestedIds = new HashSet<string>(versionIds ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
		List<WorkflowVersion> generated = item.Versions
			.Where(version => string.Equals(version.Stage, "voice_set_audio", StringComparison.Ordinal) && File.Exists(version.OutputPath))
			.Where(version => requestedIds.Count == 0 || requestedIds.Contains(version.VersionId))
			.ToList();
		if (generated.Count == 0) return EditorOperationResult.Failed("No generated voice lines are available in this session.");

		var existingIds = new HashSet<string>(snapshot.Document.Clips.Select(clip => clip.ClipId), StringComparer.OrdinalIgnoreCase);
		var existingEntries = new HashSet<string>(snapshot.Document.Clips.Select(clip => clip.Entry), StringComparer.OrdinalIgnoreCase);
		var inputs = new List<AudioClipInput>();
		for (int index = 0; index < generated.Count; index++)
		{
			WorkflowVersion version = generated[index];
			if (existingIds.Contains(version.VersionId)) continue;
			if (!AudioConverter.TryReadOggBytes(version.OutputPath, out byte[] oggBytes, out string conversionError)) return EditorOperationResult.Failed(conversionError);
			string line = version.Metadata.TryGetValue("LineText", out string? storedLine) && !string.IsNullOrWhiteSpace(storedLine) ? storedLine.Trim() : version.Prompt ?? string.Empty;
			string baseEntry = NormalizeAudioSetName(line.Length > 0 ? line : "clip");
			if (baseEntry.Length > 24) baseEntry = baseEntry[..24].Trim('_');
			if (baseEntry.Length == 0) baseEntry = "clip_" + version.VersionId[..Math.Min(8, version.VersionId.Length)];
			string entry = baseEntry;
			int suffix = 2;
			while (existingEntries.Contains(entry)) entry = $"{baseEntry}_{suffix++}";
			existingEntries.Add(entry);
			string tags = clipEventTags != null && index < clipEventTags.Length
				? clipEventTags[index] ?? string.Empty
				: (version.Metadata.TryGetValue("EventTags", out string? storedTags) ? storedTags : string.Empty);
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
					["version_id"] = version.VersionId
				}
			});
		}
		if (inputs.Count == 0) return EditorOperationResult.Failed("The selected lines are already in the voice set.");
		AudioSetOperationResult addResult = AudioSetService.AddClips(archivePath, expectedRevision, inputs);
		if (!addResult.Success) return EditorOperationResult.Failed(addResult.Error);
		AfterAudioSetSaved(workspacePath, archivePath);
		AssetWorkflowQueueStore.UpdateItem(item.ItemId, storedItem =>
		{
			storedItem.Options["VoiceSetRevision"] = addResult.Snapshot?.Revision ?? string.Empty;
			return true;
		});
		return EditorOperationResult.Succeeded();
	}
}
