using System.Text.Json;
using Realm.Shared.Distribution;
using Realm.Shared.Services;

namespace Realm.Shared.Generation.Workflows;

public static class AssetWorkflowService
{
	public const string Reference3DWorkflowKind = AssetWorkflowKinds.Reference3D;
	public const string ReferenceSourceStage = "reference_source";
	public const string ReferenceRawStage = "reference_raw";
	public const string ReferenceReposedStage = "reference_reposed";
	public const string ReferenceImageStage = "reference_image";
	public const string DelightRawStage = "delight_raw";
	public const string MeshRawStage = "mesh_raw";
	public const string MeshStage = "mesh";
	public const string DelightStage = "delight";
	public const string TexturedMeshStage = "textured_mesh";
	public const string FinalizeStage = "finalize";
	public const string PromptEnhanceStage = "prompt_enhance";
	public const string GenerateImageStage = "generate_image";
	public const string RemoveTextStage = "remove_text";
	public const string ReposeImageStage = "repose_image";
	public const string PrepareSourceImageStage = "prepare_source_image";
	public const string RemoveBackgroundStage = "remove_background";
	public const string RelightImageStage = "relight_image";
	public const string GenerateMeshStage = "generate_mesh";
	public const string PostprocessMeshStage = "postprocess_mesh";
	public const string PaintTextureStage = "texture_mesh";
	public const string GenerateAudioStage = "generate_audio";
	public const string GenerateVoiceStage = "generate_voice";
	public const string ReferenceAnalysisStage = "reference_analysis";
	public const string SearchTagsStage = "search_tags";
	public const string Finalize3DStage = "finalize_3d";
	public const string FinalizeAssetStage = "finalize_asset";

	private const string ReferenceNegativePrompt = "text, watermark, border, frame, multiple objects, blurry, low quality, cast shadow, scenery";

	static AssetWorkflowService()
	{
		RegisterStepExecutors();
	}

	public static void EnsureStepExecutorsRegistered()
	{
	}

	private static void RegisterStepExecutors()
	{
		AssetWorkflowQueue.RegisterStepExecutor(PromptEnhanceStage, ExecutePromptEnhance);
		AssetWorkflowQueue.RegisterStepExecutor(GenerateImageStage, ExecuteGenerateImage);
		AssetWorkflowQueue.RegisterStepExecutor(RemoveTextStage, ExecuteRemoveText);
		AssetWorkflowQueue.RegisterStepExecutor(PrepareSourceImageStage, ExecutePrepareSourceImage);
		AssetWorkflowQueue.RegisterStepExecutor(ReposeImageStage, ExecuteReposeImage);
		AssetWorkflowQueue.RegisterStepExecutor(RemoveBackgroundStage, ExecuteRemoveBackground);
		AssetWorkflowQueue.RegisterStepExecutor(RelightImageStage, ExecuteRelightImage);
		AssetWorkflowQueue.RegisterStepExecutor(GenerateMeshStage, ExecuteGenerateMesh);
		AssetWorkflowQueue.RegisterStepExecutor(PostprocessMeshStage, ExecutePostprocessMesh);
		AssetWorkflowQueue.RegisterStepExecutor(PaintTextureStage, ExecutePaintTexture);
		AssetWorkflowQueue.RegisterStepExecutor(GenerateAudioStage, ExecuteGenerateAudio);
		AssetWorkflowQueue.RegisterStepExecutor(GenerateVoiceStage, ExecuteGenerateVoice);
		AssetWorkflowQueue.RegisterStepExecutor(ReferenceAnalysisStage, ExecuteReferenceAnalysis);
	}

	public static string ResolveMapName(string? workspacePath)
	{
		if (string.IsNullOrWhiteSpace(workspacePath)) return string.Empty;
		try
		{
			MapManifest manifest = MapFileService.LoadManifest(workspacePath);
			if (!string.IsNullOrWhiteSpace(manifest.MapName)) return manifest.MapName.Trim();
		}
		catch
		{
		}

		string trimmedPath = workspacePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
		return Path.GetFileName(trimmedPath);
	}

	public static string QueueReference3DWorkflow(
		string workspacePath,
		string mapName,
		ReferenceAssetKind assetKind,
		string? sourceImagePath,
		string fallbackPrompt,
		bool riggedHumanoid,
		bool applyPlayerColor,
		string maskColor,
		string assetName,
		Action<string>? onImported = null,
		int width = 1024,
		int height = 1024,
		WorkflowJobPriority priority = WorkflowJobPriority.Foreground,
		bool improvePrompt = true)
	{
		bool sourceImageMode = !string.IsNullOrWhiteSpace(sourceImagePath) && File.Exists(sourceImagePath);
		bool isCharacter = assetKind == ReferenceAssetKind.Character;
		bool isRiggedCharacter = isCharacter && riggedHumanoid;
		string assetKindValue = assetKind.ToString();
		string trimmedPrompt = fallbackPrompt?.Trim() ?? string.Empty;
		if (!sourceImageMode && trimmedPrompt.Length == 0) return string.Empty;

		string itemId = NewItemId();
		var options = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			["WorkspacePath"] = workspacePath ?? string.Empty,
			["MapName"] = mapName ?? string.Empty,
			["AssetKind"] = assetKindValue,
			["AssetName"] = assetName ?? string.Empty,
			["RiggedHumanoid"] = riggedHumanoid.ToString(),
			["ApplyPlayerColor"] = applyPlayerColor.ToString(),
			["MaskColor"] = maskColor ?? string.Empty,
			["InputMode"] = sourceImageMode ? "source" : "prompt",
			["Prompt"] = trimmedPrompt,
			["Width"] = width.ToString(),
			["Height"] = height.ToString()
		};
		if (sourceImageMode)
		{
			options["SourceImagePath"] = sourceImagePath!.Trim();
		}

		var steps = new List<AssetWorkflowStep>();
		if (sourceImageMode)
		{
			steps.Add(CreateStep(PrepareSourceImageStage, AssetWorkflowModelKeys.LocalIo, "Prepare source image"));
			steps.Add(CreateStep(
				RemoveBackgroundStage,
				AssetWorkflowModelKeys.Ben3,
				"Remove Background",
				("InputStage", ReferenceSourceStage),
				("OutputStage", ReferenceImageStage)));
		}
		else
		{
			if (improvePrompt)
			{
				steps.Add(CreateStep(PromptEnhanceStage, AssetWorkflowModelKeys.Gemma, "Enhance prompt (Gemma 4)"));
			}
			steps.Add(CreateStep(GenerateImageStage, AssetWorkflowModelKeys.Flux2, "Generate reference image (FLUX.2)"));
			steps.Add(CreateStep(
				RemoveBackgroundStage,
				AssetWorkflowModelKeys.Ben3,
				"Remove Background",
				("InputStage", ReferenceRawStage),
				("OutputStage", ReferenceImageStage)));
		}

		if (isRiggedCharacter)
		{
			steps.Add(CreateStep(ReposeImageStage, AssetWorkflowModelKeys.Flux2, "Re-pose reference (FLUX.2)"));
			steps.Add(CreateStep(
				RemoveBackgroundStage,
				AssetWorkflowModelKeys.Ben3,
				"Remove Background",
				("InputStage", ReferenceReposedStage),
				("OutputStage", ReferenceImageStage)));
		}

		steps.Add(CreateStep(GenerateMeshStage, AssetWorkflowModelKeys.Hunyuan3D, "Generate mesh (Hunyuan3D 2.0 Mini Turbo)"));
		steps.Add(CreateStep(PostprocessMeshStage, AssetWorkflowModelKeys.Hunyuan3D, "Postprocess mesh (remesh, fill holes, decimate)"));
		steps.Add(CreateStep(RelightImageStage, AssetWorkflowModelKeys.QwenImage, "Relight reference (Qwen-Image-2.1)"));
		steps.Add(CreateStep(
			RemoveBackgroundStage,
			AssetWorkflowModelKeys.Ben3,
			"Remove Background",
			("InputStage", DelightRawStage),
			("OutputStage", DelightStage)));
		steps.Add(CreateStep(PaintTextureStage, AssetWorkflowModelKeys.UltraTex, "Paint texture (UltraTex)"));

		AssetWorkflowStep finalizeStep = CreateStep(
			Finalize3DStage,
			isRiggedCharacter ? AssetWorkflowModelKeys.SkinTokens : AssetWorkflowModelKeys.AssetFinalize,
			"Add to Asset Library",
			("WorkspacePath", workspacePath ?? string.Empty),
			("AssetName", assetName ?? string.Empty),
			("AssetKind", assetKindValue),
			("AutoRig", isRiggedCharacter.ToString()),
			("ApplyPlayerColor", applyPlayerColor.ToString()),
			("MaskColor", maskColor ?? string.Empty));
		steps.Add(finalizeStep);

		string displayName = sourceImageMode
			? $"Reference image: {Truncate(Path.GetFileName(sourceImagePath!), 48)}"
			: $"Reference image: {Truncate(trimmedPrompt, 48)}";

		var item = new AssetWorkflowItem
		{
			ItemId = itemId,
			WorkflowKind = Reference3DWorkflowKind,
			DisplayName = displayName,
			MapName = mapName ?? string.Empty,
			WorkspacePath = workspacePath ?? string.Empty,
			Priority = priority,
			Steps = steps,
			Options = options
		};

		if (onImported != null)
		{
			AssetWorkflowQueue.RegisterStepCompletionCallback(finalizeStep.StepId, result =>
			{
				if (result.Success && !string.IsNullOrWhiteSpace(result.OutputPath))
				{
					onImported(Path.GetFileName(result.OutputPath));
				}
			});
		}

		return AssetWorkflowQueue.EnqueueItem(item);
	}

	public static string QueueReference3DReferenceStages(
		string? existingItemId,
		string workspacePath,
		string mapName,
		ReferenceAssetKind assetKind,
		IReadOnlyList<string> fallbackPrompts,
		bool riggedHumanoid,
		int width,
		int height,
		WorkflowJobPriority priority)
	{
		var cleanedPrompts = fallbackPrompts
			.Select(prompt => prompt?.Trim() ?? string.Empty)
			.Where(prompt => prompt.Length > 0)
			.ToList();
		if (cleanedPrompts.Count == 0) return string.Empty;
		string assetKindValue = assetKind.ToString();
		bool isRiggedCharacter = assetKind == ReferenceAssetKind.Character && riggedHumanoid;

		var options = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			["WorkspacePath"] = workspacePath ?? string.Empty,
			["MapName"] = mapName ?? string.Empty,
			["AssetKind"] = assetKindValue,
			["RiggedHumanoid"] = riggedHumanoid.ToString(),
			["InputMode"] = "prompt",
			["Prompt"] = cleanedPrompts[0],
			["Width"] = width.ToString(),
			["Height"] = height.ToString()
		};

		var steps = new List<AssetWorkflowStep>();
		foreach (string prompt in cleanedPrompts)
		{
			steps.Add(CreateStep(PromptEnhanceStage, AssetWorkflowModelKeys.Gemma, "Enhance prompt (Gemma 4)", ("PromptFallback", prompt)));
			steps.Add(CreateStep(GenerateImageStage, AssetWorkflowModelKeys.Flux2, "Generate reference image (FLUX.2)"));
			steps.Add(CreateStep(
				RemoveBackgroundStage,
				AssetWorkflowModelKeys.Ben3,
				"Remove Background",
				("InputStage", ReferenceRawStage),
				("OutputStage", ReferenceImageStage)));
			if (isRiggedCharacter)
			{
				steps.Add(CreateStep(ReposeImageStage, AssetWorkflowModelKeys.Flux2, "Re-pose reference (FLUX.2)"));
				steps.Add(CreateStep(
					RemoveBackgroundStage,
					AssetWorkflowModelKeys.Ben3,
					"Remove Background",
					("InputStage", ReferenceReposedStage),
					("OutputStage", ReferenceImageStage)));
			}
		}

		if (!string.IsNullOrWhiteSpace(existingItemId))
		{
			AssetWorkflowItem? existingItem = AssetWorkflowQueueStore.GetItem(existingItemId);
			if (existingItem == null || existingItem.IsCancelled
				|| !string.Equals(existingItem.WorkflowKind, Reference3DWorkflowKind, StringComparison.Ordinal))
			{
				return string.Empty;
			}

			bool updated = AssetWorkflowQueueStore.UpdateItem(existingItem.ItemId, storedItem =>
			{
				foreach (KeyValuePair<string, string> option in options) storedItem.Options[option.Key] = option.Value;
				storedItem.Steps.AddRange(steps);
				return true;
			});
			if (!updated) return string.Empty;
			AssetWorkflowQueue.Wake();
			return existingItem.ItemId;
		}

		var item = new AssetWorkflowItem
		{
			ItemId = NewItemId(),
			WorkflowKind = Reference3DWorkflowKind,
			DisplayName = $"Reference image: {Truncate(cleanedPrompts[0], 48)}",
			MapName = mapName ?? string.Empty,
			WorkspacePath = workspacePath ?? string.Empty,
			Priority = priority,
			Steps = steps,
			Options = options
		};
		return AssetWorkflowQueue.EnqueueItem(item);
	}

	public static bool AppendReference3DMeshStages(
		string itemId,
		string referenceVersionId,
		ReferenceAssetKind? fallbackAssetKind = null,
		bool skipDelight = false)
	{
		AssetWorkflowItem? item = AssetWorkflowQueueStore.GetItem(itemId);
		if (item == null || item.IsCancelled) return false;
		WorkflowVersion? referenceVersion = item.Versions.FirstOrDefault(version => string.Equals(version.VersionId, referenceVersionId, StringComparison.Ordinal));
		if (referenceVersion == null || !File.Exists(referenceVersion.OutputPath)) return false;
		ReferenceAssetKind assetKind = ResolveReferenceAssetKind(referenceVersion, fallbackAssetKind);
		var steps = new List<AssetWorkflowStep>
		{
			CreateStep(
				GenerateMeshStage,
				AssetWorkflowModelKeys.Hunyuan3D,
				"Generate mesh (Hunyuan3D 2.0 Mini Turbo)",
				("ReferenceVersionId", referenceVersion.VersionId),
				("AssetKind", assetKind.ToString())),
			CreateStep(
				PostprocessMeshStage,
				AssetWorkflowModelKeys.Hunyuan3D,
				"Postprocess mesh (remesh, fill holes, decimate)",
				("ReferenceVersionId", referenceVersion.VersionId),
				("AssetKind", assetKind.ToString()))
		};
		if (!skipDelight)
		{
			steps.Add(CreateStep(
				RelightImageStage,
				AssetWorkflowModelKeys.QwenImage,
				"Relight reference (Qwen-Image-2.1)",
				("ReferenceVersionId", referenceVersion.VersionId)));
			steps.Add(CreateStep(
				RemoveBackgroundStage,
				AssetWorkflowModelKeys.Ben3,
				"Remove Background",
				("InputStage", DelightRawStage),
				("OutputStage", DelightStage),
				("ReferenceVersionId", referenceVersion.VersionId)));
		}

		steps.Add(CreateStep(
			PaintTextureStage,
			AssetWorkflowModelKeys.UltraTex,
			"Paint texture (UltraTex)",
			("ReferenceVersionId", referenceVersion.VersionId),
			("AllowReferenceAsDelight", skipDelight.ToString())));

		bool updated = AssetWorkflowQueueStore.UpdateItem(item.ItemId, storedItem =>
		{
			storedItem.Options["AssetKind"] = assetKind.ToString();
			storedItem.Steps.AddRange(steps);
			return true;
		});
		if (!updated) return false;
		AssetWorkflowQueue.Wake();
		return true;
	}

	public static string QueueGenericWorkflow(
		string workflowKind,
		string subject,
		string? variant,
		string workspacePath,
		string mapName,
		WorkflowJobPriority priority,
		string? existingItemId = null)
	{
		if (!AssetWorkflowDefinitions.TryGet(workflowKind, out AssetWorkflowDescriptor descriptor)
			|| descriptor.OutputKind == AssetWorkflowOutputKind.Reference3D)
		{
			return string.Empty;
		}

		string normalizedSubject = string.IsNullOrWhiteSpace(subject) ? string.Empty : subject.Trim();
		if (normalizedSubject.Length == 0) return string.Empty;
		string normalizedVariant = AssetWorkflowDefinitions.NormalizeVariant(descriptor, variant);

		var options = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			["WorkspacePath"] = workspacePath ?? string.Empty,
			["MapName"] = mapName ?? string.Empty,
			["Subject"] = normalizedSubject,
			["Variant"] = normalizedVariant
		};

		var steps = new List<AssetWorkflowStep>
		{
			CreateStep(PromptEnhanceStage, AssetWorkflowModelKeys.Gemma, "Enhance prompt (Gemma 4)")
		};
		if (descriptor.OutputKind == AssetWorkflowOutputKind.Image)
		{
			string rawStage = $"{descriptor.Kind}_raw";
			steps.Add(CreateStep(GenerateImageStage, AssetWorkflowModelKeys.Flux2, "Generate image (FLUX.2)"));
			if (workflowKind == AssetWorkflowKinds.Icons)
			{
				steps.Add(CreateStep(
					RemoveTextStage,
					AssetWorkflowModelKeys.QwenImage,
					"Remove text (Qwen-Image-2.1)",
					("InputStage", rawStage)));
			}
			if (descriptor.RemoveBackground)
			{
				string backgroundInputStage = workflowKind == AssetWorkflowKinds.Icons ? RemoveTextStage : rawStage;
				steps.Add(CreateStep(
					RemoveBackgroundStage,
					AssetWorkflowModelKeys.Ben3,
					"Remove Background",
					("InputStage", backgroundInputStage),
					("OutputStage", descriptor.OutputStage)));
			}
		}
		else if (workflowKind == AssetWorkflowKinds.VoiceLines)
		{
			steps.Add(CreateStep(GenerateVoiceStage, AssetWorkflowModelKeys.Qwen3Tts, "Generate voice lines (Qwen3 TTS)"));
		}
		else
		{
			string audioModelKey = workflowKind == AssetWorkflowKinds.Music ? AssetWorkflowModelKeys.StableAudioMusic : AssetWorkflowModelKeys.StableAudioSfx;
			steps.Add(CreateStep(GenerateAudioStage, audioModelKey, "Generate audio (Stable Audio 3)"));
		}

		if (!string.IsNullOrWhiteSpace(existingItemId))
		{
			AssetWorkflowItem? existingItem = AssetWorkflowQueueStore.GetItem(existingItemId);
			if (existingItem == null || existingItem.IsCancelled
				|| !string.Equals(existingItem.WorkflowKind, workflowKind, StringComparison.Ordinal))
			{
				return string.Empty;
			}

			bool updated = AssetWorkflowQueueStore.UpdateItem(existingItem.ItemId, storedItem =>
			{
				foreach (KeyValuePair<string, string> option in options) storedItem.Options[option.Key] = option.Value;
				storedItem.Steps.AddRange(steps);
				return true;
			});
			if (!updated) return string.Empty;
			AssetWorkflowQueue.Wake();
			return existingItem.ItemId;
		}

		var item = new AssetWorkflowItem
		{
			ItemId = NewItemId(),
			WorkflowKind = workflowKind,
			DisplayName = $"{GetWorkflowJobTitle(workflowKind)}: {Truncate(normalizedSubject, 48)}",
			MapName = mapName ?? string.Empty,
			WorkspacePath = workspacePath ?? string.Empty,
			Priority = priority,
			Steps = steps,
			Options = options
		};
		return AssetWorkflowQueue.EnqueueItem(item);
	}

	public static string QueueReferenceAssetAnalysis(
		string workflowKind,
		string? imagePath,
		string referenceFileName,
		Action<string?> onCompleted)
	{
		if (!AssetWorkflowDefinitions.TryGet(workflowKind, out _)) return string.Empty;
		string? usableImagePath = !string.IsNullOrWhiteSpace(imagePath) && File.Exists(imagePath) ? imagePath : null;
		string promptRequest = AssetWorkflowPromptBuilder.BuildReferenceAnalysisRequest(workflowKind, referenceFileName, usableImagePath != null);
		string itemId = NewItemId();
		AssetWorkflowStep step = CreateStep(
			ReferenceAnalysisStage,
			AssetWorkflowModelKeys.Gemma,
			"Analyze reference asset (Gemma 4)",
			("PromptRequest", promptRequest),
			("ImagePath", usableImagePath ?? string.Empty),
			("WorkflowKind", workflowKind),
			("ReferenceFileName", referenceFileName));
		var item = new AssetWorkflowItem
		{
			ItemId = itemId,
			WorkflowKind = workflowKind,
			DisplayName = $"Analyze reference asset (Gemma): {Truncate(referenceFileName, 40)}",
			Priority = WorkflowJobPriority.Foreground,
			PersistToDisk = false,
			IsHidden = true,
			Steps = [step]
		};

		AssetWorkflowQueue.RegisterStepCompletionCallback(step.StepId, result =>
		{
			string? analysisPrompt = null;
			if (result.Success)
			{
				AssetWorkflowItem? completedItem = AssetWorkflowQueueStore.GetItem(itemId);
				if (completedItem != null && completedItem.Options.TryGetValue("AnalysisPrompt", out string? storedPrompt))
				{
					analysisPrompt = storedPrompt;
				}
			}

			onCompleted(analysisPrompt);
		});
		return AssetWorkflowQueue.EnqueueItem(item);
	}

	public static bool DeleteReferenceImage(string itemId, string versionId)
	{
		if (string.IsNullOrWhiteSpace(itemId) || string.IsNullOrWhiteSpace(versionId)) return false;
		var pathsToDelete = new List<string>();
		bool removed = AssetWorkflowQueueStore.UpdateItem(itemId, item =>
		{
			WorkflowVersion? version = item.Versions.FirstOrDefault(candidate =>
				string.Equals(candidate.VersionId, versionId, StringComparison.Ordinal)
				&& string.Equals(candidate.Stage, ReferenceImageStage, StringComparison.Ordinal));
			if (version == null) return false;
			pathsToDelete.Add(version.OutputPath);
			if (version.Metadata.TryGetValue("RawImagePath", out string? rawImagePath))
			{
				pathsToDelete.Add(rawImagePath);
			}

			item.Versions.Remove(version);
			return true;
		});
		if (!removed) return false;
		foreach (string path in pathsToDelete)
		{
			DeleteFileIfExists(path);
		}

		return true;
	}

	public static ReferenceAssetKind ResolveReferenceAssetKind(WorkflowVersion referenceVersion, ReferenceAssetKind? fallbackAssetKind)
	{
		if (referenceVersion.Metadata.TryGetValue("AssetKind", out string? storedKind)
			&& !string.IsNullOrWhiteSpace(storedKind)
			&& Enum.TryParse(storedKind, true, out ReferenceAssetKind parsedKind))
		{
			return parsedKind;
		}

		return fallbackAssetKind ?? ReferenceAssetKind.Prop;
	}

	private static GenerationResult ExecutePromptEnhance(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		long startTimestamp = WorkflowTiming.Start();
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();

		if (string.Equals(item.WorkflowKind, Reference3DWorkflowKind, StringComparison.Ordinal))
		{
			string fallbackPrompt = GetStepParameter(step, "PromptFallback");
			if (string.IsNullOrWhiteSpace(fallbackPrompt)) fallbackPrompt = GetOption(item, "Prompt");
			if (string.IsNullOrWhiteSpace(fallbackPrompt))
			{
				return new GenerationResult(false, Error: "Prompt is empty.");
			}

			long enhanceStart = WorkflowTiming.Start();
			long enhanceSeed = RandomSeed();
			TextModelResult result = GemmaModel.Generate(new TextModelRequest(ReferencePromptBuilder.BuildEnhancementRequest(fallbackPrompt), Seed: enhanceSeed), log);
			WorkflowTiming.Record("gemma.prompt_enhance", enhanceStart, $"seed={enhanceSeed}, success={result.Success}", item.ItemId);
			string enhancedPrompt = result.Success && !string.IsNullOrWhiteSpace(result.Text) ? result.Text.Trim() : fallbackPrompt;
			AssetWorkflowQueueStore.UpdateItem(item.ItemId, storedItem =>
			{
				storedItem.Options["FinalPrompt"] = enhancedPrompt;
				return true;
			});
			WorkflowTiming.Record("stage.prompt_enhance", startTimestamp, string.Empty, item.ItemId);
			return new GenerationResult(true);
		}

		if (item.WorkflowKind == AssetWorkflowKinds.VoiceLines)
		{
			string subject = GetOption(item, "Subject");
			if (string.IsNullOrWhiteSpace(subject))
			{
				return new GenerationResult(false, Error: "Subject is empty.");
			}

			long voiceLinesSeed = RandomSeed();
			TextModelResult result = GemmaModel.Generate(new TextModelRequest(AssetWorkflowPromptBuilder.BuildVoiceLinesRequest(subject), Seed: voiceLinesSeed), log);
			VoiceLinePromptResult? parsed = result.Success
				? AssetWorkflowPromptBuilder.ParseVoiceLinesResponse(result.Text, subject)
				: null;
			string voiceInstruction = parsed?.VoiceDescription ?? $"A fitting voice for {subject}.";
			IReadOnlyList<string> lines = parsed?.Lines ?? new List<string> { subject };
			string serializedLines = JsonSerializer.Serialize(lines);
			AssetWorkflowQueueStore.UpdateItem(item.ItemId, storedItem =>
			{
				storedItem.Options["VoiceInstruction"] = voiceInstruction;
				storedItem.Options["VoiceLinesJson"] = serializedLines;
				return true;
			});
			return new GenerationResult(true);
		}

		if (!AssetWorkflowDefinitions.TryGet(item.WorkflowKind, out AssetWorkflowDescriptor descriptor))
		{
			return new GenerationResult(false, Error: $"Unknown workflow kind '{item.WorkflowKind}'.");
		}

		string subjectText = GetOption(item, "Subject");
		if (string.IsNullOrWhiteSpace(subjectText))
		{
			return new GenerationResult(false, Error: "Subject is empty.");
		}

		string variant = GetOption(item, "Variant");
		string enhancementRequest = AssetWorkflowPromptBuilder.BuildEnhancementRequest(descriptor.Kind, subjectText, variant);
		long enhancementSeed = RandomSeed();
		TextModelResult enhancementResult = GemmaModel.Generate(new TextModelRequest(enhancementRequest, Seed: enhancementSeed), log);
		string enhanced = enhancementResult.Success
			? AssetWorkflowPromptBuilder.ParseEnhancedPrompt(descriptor.Kind, enhancementResult.Text, subjectText)
			: subjectText;
		string finalPrompt = AssetWorkflowPromptBuilder.BuildFinalPrompt(descriptor.Kind, subjectText, enhanced, variant);
		AssetWorkflowQueueStore.UpdateItem(item.ItemId, storedItem =>
		{
			storedItem.Options["FinalPrompt"] = finalPrompt;
			return true;
		});
		return new GenerationResult(true);
	}

	private static GenerationResult ExecuteGenerateImage(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		long seed = RandomSeed();
		if (string.Equals(item.WorkflowKind, Reference3DWorkflowKind, StringComparison.Ordinal))
		{
			string finalPrompt = GetOption(item, "FinalPrompt");
			if (string.IsNullOrWhiteSpace(finalPrompt)) finalPrompt = GetOption(item, "Prompt");
			if (string.IsNullOrWhiteSpace(finalPrompt)) return new GenerationResult(false, Error: "Prompt is empty.");
			int width = ParseIntOption(item, "Width", 1024);
			int height = ParseIntOption(item, "Height", 1024);
			string rawPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, ReferenceRawStage, ".png");
			long imageStart = WorkflowTiming.Start();
			GenerationResult imageResult = Flux2KleinImageModel.Generate(
				new ImageGenerationRequest(
					Prompt: finalPrompt,
					OutputPath: rawPath,
					NegativePrompt: ReferenceNegativePrompt,
					Width: width,
					Height: height,
					Steps: 4,
					CfgScale: 1.0,
					Seed: seed),
				log);
			WorkflowTiming.Record("reference.flux_image", imageStart, $"seed={seed}", item.ItemId);
			if (!imageResult.Success) return imageResult;

			var referenceMetadata = new Dictionary<string, string>
			{
				["WorkflowKind"] = Reference3DWorkflowKind,
				["RawImagePath"] = rawPath,
				["Width"] = width.ToString(),
				["Height"] = height.ToString(),
				["AssetKind"] = GetOption(item, "AssetKind")
			};
			var referenceVersion = new WorkflowVersion
			{
				VersionId = NewVersionId(),
				Stage = ReferenceRawStage,
				OutputPath = rawPath,
				Prompt = finalPrompt,
				Seed = seed,
				CreatedUtc = DateTime.UtcNow.ToString("O"),
				Metadata = referenceMetadata
			};
			AddVersion(item, step, referenceVersion);
			return new GenerationResult(true, rawPath);
		}

		if (!AssetWorkflowDefinitions.TryGet(item.WorkflowKind, out AssetWorkflowDescriptor descriptor))
		{
			return new GenerationResult(false, Error: $"Unknown workflow kind '{item.WorkflowKind}'.");
		}

		string prompt = GetOption(item, "FinalPrompt");
		if (string.IsNullOrWhiteSpace(prompt)) prompt = GetOption(item, "Subject");
		string variant = GetOption(item, "Variant");
		string rawStage = $"{descriptor.Kind}_raw";
		string outputStage = descriptor.RemoveBackground ? rawStage : descriptor.OutputStage;
		string outputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, outputStage, ".png");
		GenerationResult result = Flux2KleinImageModel.Generate(
			new ImageGenerationRequest(
				Prompt: prompt,
				OutputPath: outputPath,
				NegativePrompt: GetWorkflowNegativePrompt(descriptor.Kind),
				Width: descriptor.ImageWidth,
				Height: descriptor.ImageHeight,
				Steps: 4,
				CfgScale: 1.0,
				Seed: seed),
			log);
		if (!result.Success) return result;

		var metadata = new Dictionary<string, string>
		{
			["WorkflowKind"] = descriptor.Kind,
			["RawImagePath"] = outputPath,
			["Width"] = descriptor.ImageWidth.ToString(),
			["Height"] = descriptor.ImageHeight.ToString(),
			["RemoveBackground"] = descriptor.RemoveBackground.ToString()
		};
		if (!string.IsNullOrEmpty(variant)) metadata["Variant"] = variant;
		var version = new WorkflowVersion
		{
			VersionId = NewVersionId(),
			Stage = outputStage,
			OutputPath = outputPath,
			Prompt = prompt,
			Seed = seed,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			Metadata = metadata
		};
		AddVersion(item, step, version);
		return new GenerationResult(true, outputPath);
	}

	private static GenerationResult ExecuteRemoveText(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		long jobStartTimestamp = WorkflowTiming.Start();
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		string inputStage = GetStepParameter(step, "InputStage");
		if (string.IsNullOrWhiteSpace(inputStage)) inputStage = $"{item.WorkflowKind}_raw";
		WorkflowVersion? inputVersion = FindLatestVersion(item, inputStage);
		if (inputVersion == null || !File.Exists(inputVersion.OutputPath))
		{
			return new GenerationResult(false, Error: "Skipped text removal because the generated image is missing.");
		}

		long seed = RandomSeed();
		string outputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, RemoveTextStage, ".png");
		long editStartTimestamp = WorkflowTiming.Start();
		GenerationResult editResult = QwenImageDelightModel.RemoveText(inputVersion.OutputPath, outputPath, seed, log: log);
		WorkflowTiming.Record("qwen.remove_text", editStartTimestamp, $"seed={seed}", item.ItemId);
		if (!editResult.Success) return editResult;

		var metadata = new Dictionary<string, string>(inputVersion.Metadata, StringComparer.Ordinal)
		{
			["RawImagePath"] = inputVersion.OutputPath,
			["RemoveText"] = "True"
		};
		var version = new WorkflowVersion
		{
			VersionId = NewVersionId(),
			Stage = RemoveTextStage,
			ParentVersionId = inputVersion.VersionId,
			OutputPath = outputPath,
			Prompt = QwenImageDelightModel.RemoveTextPrompt,
			Seed = seed,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			Metadata = metadata
		};
		AddVersion(item, step, version);
		WorkflowTiming.Record("stage.remove_text", jobStartTimestamp, $"seed={seed}", item.ItemId);
		return new GenerationResult(true, outputPath);
	}

	private static GenerationResult ExecutePrepareSourceImage(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		long jobStartTimestamp = WorkflowTiming.Start();
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		string sourcePath = GetOption(item, "SourceImagePath");
		if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
		{
			return new GenerationResult(false, Error: $"Source image not found: {sourcePath}");
		}

		string rawPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, ReferenceSourceStage, ".png");
		string sourceExtension = Path.GetExtension(sourcePath).ToLowerInvariant();
		bool isRtex = string.Equals(sourceExtension, ".rtex", StringComparison.Ordinal);
		if (isRtex)
		{
			Realm.Shared.Textures.TextureConversionResult extractionResult = Realm.Shared.Textures.TextureConverter.ExtractPngFromRtex(sourcePath, rawPath);
			if (!extractionResult.Success)
			{
				return new GenerationResult(false, Error: extractionResult.ErrorMessage);
			}
		}
		else
		{
			using SkiaSharp.SKBitmap? sourceBitmap = SkiaSharp.SKBitmap.Decode(sourcePath);
			if (sourceBitmap == null)
			{
				return new GenerationResult(false, Error: $"Could not decode source image: {Path.GetFileName(sourcePath)}");
			}

			using SkiaSharp.SKImage sourceImage = SkiaSharp.SKImage.FromBitmap(sourceBitmap);
			using SkiaSharp.SKData pngData = sourceImage.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
			using FileStream pngStream = File.Create(rawPath);
			pngData.SaveTo(pngStream);
		}

		int width = ParseIntOption(item, "Width", 1024);
		int height = ParseIntOption(item, "Height", 1024);
		var version = new WorkflowVersion
		{
			VersionId = NewVersionId(),
			Stage = ReferenceSourceStage,
			OutputPath = rawPath,
			Prompt = Path.GetFileName(sourcePath),
			Seed = 0,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			Metadata = new Dictionary<string, string>
			{
				["RawImagePath"] = rawPath,
				["Width"] = width.ToString(),
				["Height"] = height.ToString(),
				["AssetKind"] = GetOption(item, "AssetKind"),
				["SourceImagePath"] = sourcePath
			}
		};
		AddVersion(item, step, version);
		WorkflowTiming.Record("stage.reference_source", jobStartTimestamp, string.Empty, item.ItemId);
		return new GenerationResult(true, rawPath);
	}

	private static GenerationResult ExecuteReposeImage(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		WorkflowVersion? inputVersion = FindLatestVersion(item, ReferenceReposedStage, ReferenceImageStage, ReferenceRawStage, ReferenceSourceStage);
		if (inputVersion == null || !File.Exists(inputVersion.OutputPath))
		{
			return new GenerationResult(false, Error: "Skipped reference re-pose because the source image is missing.");
		}

		int width = ParseIntOption(item, "Width", 1024);
		int height = ParseIntOption(item, "Height", 1024);
		long repairSeed = RandomSeed();
		string repairedRawPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, ReferenceReposedStage, ".png");
		long repairStartTimestamp = WorkflowTiming.Start();
		GenerationResult repairResult = Flux2KleinImageModel.Generate(
			new ImageGenerationRequest(
				Prompt: ReferencePromptBuilder.CharacterReferenceRepairPrompt,
				OutputPath: repairedRawPath,
				ReferenceImagePath: inputVersion.OutputPath,
				Width: width,
				Height: height,
				Steps: 4,
				CfgScale: 1.0,
				Seed: repairSeed),
			log);
		WorkflowTiming.Record("reference.flux_repair", repairStartTimestamp, $"seed={repairSeed}", item.ItemId);
		if (!repairResult.Success) return repairResult;

		var metadata = new Dictionary<string, string>(inputVersion.Metadata, StringComparer.Ordinal)
		{
			["RawImagePath"] = repairedRawPath,
			["SourceRawPath"] = inputVersion.OutputPath
		};
		var version = new WorkflowVersion
		{
			VersionId = NewVersionId(),
			Stage = ReferenceReposedStage,
			ParentVersionId = inputVersion.VersionId,
			OutputPath = repairedRawPath,
			Prompt = inputVersion.Prompt,
			Seed = repairSeed,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			Metadata = metadata
		};
		AddVersion(item, step, version);
		return new GenerationResult(true, repairedRawPath);
	}

	private static GenerationResult ExecuteRemoveBackground(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		string outputStage = GetStepParameter(step, "OutputStage");
		if (string.IsNullOrWhiteSpace(outputStage))
		{
			return new GenerationResult(false, Error: "Background removal stage is missing.");
		}

		WorkflowVersion? inputVersion;
		string inputStage = GetStepParameter(step, "InputStage");
		if (!string.IsNullOrWhiteSpace(inputStage))
		{
			inputVersion = FindLatestVersion(item, inputStage);
		}
		else
		{
			string inputStages = GetStepParameter(step, "InputStages");
			string[] stageNames = inputStages.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
			inputVersion = FindLatestVersion(item, stageNames);
		}

		if (inputVersion == null || !File.Exists(inputVersion.OutputPath))
		{
			return new GenerationResult(false, Error: "Skipped background removal because the input image is missing.");
		}

		long cutoutStartTimestamp = WorkflowTiming.Start();
		long cutoutSeed = RandomSeed();
		string outputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, outputStage, ".png");
		GenerationResult cutoutResult = Ben3BackgroundRemovalModel.RemoveBackground(new BackgroundRemovalRequest(inputVersion.OutputPath, outputPath, Seed: cutoutSeed), log);
		WorkflowTiming.Record("ben3.background_removal", cutoutStartTimestamp, $"stage={outputStage}, seed={cutoutSeed}", item.ItemId);
		if (!cutoutResult.Success) return cutoutResult;

		WorkflowVersion version;
		if (string.Equals(outputStage, ReferenceImageStage, StringComparison.Ordinal))
		{
			var metadata = new Dictionary<string, string>(inputVersion.Metadata, StringComparer.Ordinal)
			{
				["RawImagePath"] = inputVersion.OutputPath
			};
			version = new WorkflowVersion
			{
				VersionId = NewVersionId(),
				Stage = ReferenceImageStage,
				ParentVersionId = inputVersion.VersionId,
				OutputPath = outputPath,
				Prompt = inputVersion.Prompt,
				Seed = cutoutSeed,
				CreatedUtc = DateTime.UtcNow.ToString("O"),
				Metadata = metadata
			};
		}
		else if (string.Equals(outputStage, DelightStage, StringComparison.Ordinal))
		{
			string referenceVersionId = GetStepParameter(step, "ReferenceVersionId");
			if (string.IsNullOrWhiteSpace(referenceVersionId)
				&& inputVersion.Metadata.TryGetValue("ReferenceVersionId", out string? storedReferenceId))
			{
				referenceVersionId = storedReferenceId;
			}

			WorkflowVersion? referenceVersion = item.Versions.LastOrDefault(candidate => string.Equals(candidate.VersionId, referenceVersionId, StringComparison.Ordinal))
				?? FindLatestVersion(item, ReferenceImageStage);
			string resolvedReferenceId = referenceVersion?.VersionId ?? referenceVersionId;
			version = new WorkflowVersion
			{
				VersionId = NewVersionId(),
				Stage = DelightStage,
				ParentVersionId = resolvedReferenceId,
				OutputPath = outputPath,
				Prompt = "Neutral relight reference",
				Seed = cutoutSeed,
				CreatedUtc = DateTime.UtcNow.ToString("O"),
				Metadata = new Dictionary<string, string>
				{
					["RawImagePath"] = inputVersion.OutputPath,
					["ReferenceVersionId"] = resolvedReferenceId
				}
			};
		}
		else
		{
			var metadata = new Dictionary<string, string>(inputVersion.Metadata, StringComparer.Ordinal)
			{
				["RawImagePath"] = inputVersion.OutputPath,
				["RemoveBackground"] = "True"
			};
			version = new WorkflowVersion
			{
				VersionId = NewVersionId(),
				Stage = outputStage,
				ParentVersionId = inputVersion.VersionId,
				OutputPath = outputPath,
				Prompt = inputVersion.Prompt,
				Seed = cutoutSeed,
				CreatedUtc = DateTime.UtcNow.ToString("O"),
				Metadata = metadata
			};
		}

		AddVersion(item, step, version);
		return new GenerationResult(true, outputPath);
	}

	private static GenerationResult ExecuteRelightImage(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		long jobStartTimestamp = WorkflowTiming.Start();
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		string referenceVersionId = GetStepParameter(step, "ReferenceVersionId");
		WorkflowVersion? referenceVersion = !string.IsNullOrWhiteSpace(referenceVersionId)
			? item.Versions.LastOrDefault(version => string.Equals(version.VersionId, referenceVersionId, StringComparison.Ordinal))
			: FindLatestVersion(item, ReferenceImageStage);
		if (referenceVersion == null || !File.Exists(referenceVersion.OutputPath))
		{
			return new GenerationResult(false, Error: "Skipped relighting because the reference image is missing.");
		}

		string preDelightBackupDirectory = AssetWorkflowQueueStore.CreateBackupDirectory(item.ItemId, "pre_delight");
		string preDelightBackupPath = Path.Combine(preDelightBackupDirectory, $"reference_before_delight_{referenceVersion.VersionId}.png");
		File.Copy(referenceVersion.OutputPath, preDelightBackupPath, true);
		log($"[Workflow] Backed up re-posed cropped reference before de-light: {preDelightBackupPath}");

		long delightSeed = RandomSeed();
		string delightRawPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, DelightRawStage, ".png");
		long relightStartTimestamp = WorkflowTiming.Start();
		GenerationResult delightResult = QwenImageDelightModel.Relight(new ImageDelightRequest(referenceVersion.OutputPath, delightRawPath, delightSeed), log);
		WorkflowTiming.Record("delight.qwen_relight", relightStartTimestamp, $"seed={delightSeed}", item.ItemId);
		if (!delightResult.Success) return delightResult;

		var version = new WorkflowVersion
		{
			VersionId = NewVersionId(),
			Stage = DelightRawStage,
			ParentVersionId = referenceVersion.VersionId,
			OutputPath = delightRawPath,
			Prompt = "Neutral relight reference",
			Seed = delightSeed,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			Metadata = new Dictionary<string, string>
			{
				["ReferenceVersionId"] = referenceVersion.VersionId,
				["PreDelightBackupPath"] = preDelightBackupPath
			}
		};
		AddVersion(item, step, version);
		WorkflowTiming.Record("stage.delight_relight", jobStartTimestamp, $"seed={delightSeed}", item.ItemId);
		return new GenerationResult(true, delightRawPath);
	}

	private static GenerationResult ExecuteGenerateMesh(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		long jobStartTimestamp = WorkflowTiming.Start();
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		string referenceVersionId = GetStepParameter(step, "ReferenceVersionId");
		WorkflowVersion? referenceVersion = !string.IsNullOrWhiteSpace(referenceVersionId)
			? item.Versions.LastOrDefault(version => string.Equals(version.VersionId, referenceVersionId, StringComparison.Ordinal))
			: FindLatestVersion(item, ReferenceImageStage);
		if (referenceVersion == null || !File.Exists(referenceVersion.OutputPath))
		{
			return new GenerationResult(false, Error: "Skipped mesh generation because the reference image is missing.");
		}

		ReferenceAssetKind? fallbackAssetKind = null;
		string stepAssetKind = GetStepParameter(step, "AssetKind");
		if (!string.IsNullOrWhiteSpace(stepAssetKind) && Enum.TryParse(stepAssetKind, true, out ReferenceAssetKind parsedKind))
		{
			fallbackAssetKind = parsedKind;
		}

		ReferenceAssetKind assetKind = ResolveReferenceAssetKind(referenceVersion, fallbackAssetKind);
		long meshSeed = RandomSeed();
		string meshPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, MeshRawStage, ".glb");
		long meshStartTimestamp = WorkflowTiming.Start();
		GenerationResult meshResult = Hunyuan3DMeshModel.GenerateMesh(
			new MeshGenerationRequest(
				referenceVersion.OutputPath,
				meshPath,
				meshSeed,
				OctreeResolution: ReferenceAssetRules.OctreeResolution),
			log);
		WorkflowTiming.Record("mesh.hunyuan", meshStartTimestamp, $"octree={ReferenceAssetRules.OctreeResolution}", item.ItemId);
		if (!meshResult.Success) return meshResult;

		var version = new WorkflowVersion
		{
			VersionId = NewVersionId(),
			Stage = MeshRawStage,
			ParentVersionId = referenceVersion.VersionId,
			OutputPath = meshPath,
			Seed = meshSeed,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			Metadata = new Dictionary<string, string>
			{
				["ReferenceVersionId"] = referenceVersion.VersionId,
				["AssetKind"] = assetKind.ToString()
			}
		};
		AddVersion(item, step, version);
		WorkflowTiming.Record("stage.mesh", jobStartTimestamp, $"octree={ReferenceAssetRules.OctreeResolution}", item.ItemId);
		return new GenerationResult(true, meshPath);
	}

	private static GenerationResult ExecutePostprocessMesh(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		long jobStartTimestamp = WorkflowTiming.Start();
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		string referenceVersionId = GetStepParameter(step, "ReferenceVersionId");
		WorkflowVersion? rawMeshVersion = !string.IsNullOrWhiteSpace(referenceVersionId)
			? item.Versions.LastOrDefault(version => string.Equals(version.Stage, MeshRawStage, StringComparison.Ordinal)
				&& version.Metadata.TryGetValue("ReferenceVersionId", out string? meshReferenceId)
				&& string.Equals(meshReferenceId, referenceVersionId, StringComparison.Ordinal))
			: FindLatestVersion(item, MeshRawStage);
		if (rawMeshVersion == null)
		{
			rawMeshVersion = FindLatestVersion(item, MeshRawStage);
		}

		if (rawMeshVersion == null || !File.Exists(rawMeshVersion.OutputPath))
		{
			return new GenerationResult(false, Error: "Skipped mesh post-processing because the generated mesh is missing.");
		}

		ReferenceAssetKind assetKind = ResolveMeshAssetKind(rawMeshVersion, GetStepParameter(step, "AssetKind"));
		int targetFaceCount = ReferenceAssetRules.GetTargetFaceCount(assetKind);
		long postprocessSeed = RandomSeed();
		string processedPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, MeshStage, ".glb");
		long postprocessStartTimestamp = WorkflowTiming.Start();
		GenerationResult postprocessResult = Hunyuan3DMeshModel.PostprocessMesh(
			new MeshPostprocessRequest(rawMeshVersion.OutputPath, processedPath, targetFaceCount, postprocessSeed),
			log);
		WorkflowTiming.Record("mesh.postprocess", postprocessStartTimestamp, $"targetFaces={targetFaceCount}, seed={postprocessSeed}", item.ItemId);
		if (!postprocessResult.Success) return postprocessResult;

		string resolvedReferenceVersionId = !string.IsNullOrWhiteSpace(referenceVersionId)
			? referenceVersionId
			: rawMeshVersion.Metadata.TryGetValue("ReferenceVersionId", out string? storedReferenceVersionId)
				? storedReferenceVersionId
				: string.Empty;
		var version = new WorkflowVersion
		{
			VersionId = NewVersionId(),
			Stage = MeshStage,
			ParentVersionId = rawMeshVersion.VersionId,
			OutputPath = processedPath,
			Prompt = rawMeshVersion.Prompt,
			Seed = postprocessSeed,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			Metadata = new Dictionary<string, string>
			{
				["ReferenceVersionId"] = resolvedReferenceVersionId,
				["RawMeshVersionId"] = rawMeshVersion.VersionId,
				["AssetKind"] = assetKind.ToString(),
				["TargetFaceCount"] = targetFaceCount.ToString()
			}
		};
		AddVersion(item, step, version);
		WorkflowTiming.Record("stage.mesh_postprocess", jobStartTimestamp, $"targetFaces={targetFaceCount}, seed={postprocessSeed}", item.ItemId);
		return new GenerationResult(true, processedPath);
	}

	private static ReferenceAssetKind ResolveMeshAssetKind(WorkflowVersion rawMeshVersion, string stepAssetKind)
	{
		if (rawMeshVersion.Metadata.TryGetValue("AssetKind", out string? storedKind)
			&& !string.IsNullOrWhiteSpace(storedKind)
			&& Enum.TryParse(storedKind, true, out ReferenceAssetKind storedAssetKind))
		{
			return storedAssetKind;
		}

		if (!string.IsNullOrWhiteSpace(stepAssetKind)
			&& Enum.TryParse(stepAssetKind, true, out ReferenceAssetKind parsedAssetKind))
		{
			return parsedAssetKind;
		}

		return ReferenceAssetKind.Prop;
	}

	private static GenerationResult ExecutePaintTexture(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		long jobStartTimestamp = WorkflowTiming.Start();
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		string referenceVersionId = GetStepParameter(step, "ReferenceVersionId");
		WorkflowVersion? referenceVersion = !string.IsNullOrWhiteSpace(referenceVersionId)
			? item.Versions.LastOrDefault(version => string.Equals(version.VersionId, referenceVersionId, StringComparison.Ordinal))
			: FindLatestVersion(item, ReferenceImageStage);
		WorkflowVersion? meshVersion = !string.IsNullOrWhiteSpace(referenceVersionId)
			? item.Versions.LastOrDefault(version => string.Equals(version.Stage, MeshStage, StringComparison.Ordinal)
				&& version.Metadata.TryGetValue("ReferenceVersionId", out string? meshReferenceId)
				&& string.Equals(meshReferenceId, referenceVersionId, StringComparison.Ordinal))
			: FindLatestVersion(item, MeshStage);
		if (meshVersion == null)
		{
			meshVersion = FindLatestVersion(item, MeshStage);
		}

		string resolvedReferenceId = referenceVersion?.VersionId ?? referenceVersionId;
		WorkflowVersion? delightVersion = !string.IsNullOrWhiteSpace(resolvedReferenceId)
			? item.Versions.LastOrDefault(version => string.Equals(version.Stage, DelightStage, StringComparison.Ordinal)
				&& (string.Equals(version.ParentVersionId, resolvedReferenceId, StringComparison.Ordinal)
					|| (version.Metadata.TryGetValue("ReferenceVersionId", out string? delightReferenceId)
						&& string.Equals(delightReferenceId, resolvedReferenceId, StringComparison.Ordinal))))
			: FindLatestVersion(item, DelightStage);
		if (delightVersion == null)
		{
			delightVersion = FindLatestVersion(item, DelightStage);
		}

		bool allowReferenceAsDelight = string.Equals(GetStepParameter(step, "AllowReferenceAsDelight"), "True", StringComparison.OrdinalIgnoreCase);
		string? delightPath = delightVersion?.OutputPath;
		string? delightVersionId = delightVersion?.VersionId;
		if (string.IsNullOrWhiteSpace(delightPath) && allowReferenceAsDelight)
		{
			delightPath = referenceVersion?.OutputPath;
			delightVersionId = string.Empty;
		}

		if (meshVersion == null || referenceVersion == null || string.IsNullOrWhiteSpace(delightPath)
			|| !File.Exists(meshVersion.OutputPath) || !File.Exists(referenceVersion.OutputPath) || !File.Exists(delightPath))
		{
			return new GenerationResult(false, Error: "Skipped texture painting because an earlier step failed.");
		}

		long textureSeed = RandomSeed();
		string texturedPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, TexturedMeshStage, ".glb");
		long textureStartTimestamp = WorkflowTiming.Start();
		GenerationResult textureResult = UltraTexTextureModel.PaintTexture(
			new MeshTexturingRequest(meshVersion.OutputPath, referenceVersion.OutputPath, texturedPath, textureSeed, RelightImagePath: delightPath),
			log);
		WorkflowTiming.Record("texture.ultratex", textureStartTimestamp, $"seed={textureSeed}", item.ItemId);
		if (!textureResult.Success) return textureResult;

		var version = new WorkflowVersion
		{
			VersionId = NewVersionId(),
			Stage = TexturedMeshStage,
			ParentVersionId = meshVersion.VersionId,
			OutputPath = texturedPath,
			Seed = textureSeed,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			Metadata = new Dictionary<string, string>
			{
				["ReferenceVersionId"] = referenceVersion.VersionId,
				["DelightVersionId"] = delightVersionId ?? string.Empty,
				["MeshVersionId"] = meshVersion.VersionId
			}
		};
		AddVersion(item, step, version);
		WorkflowTiming.Record("stage.textured_mesh", jobStartTimestamp, $"seed={textureSeed}", item.ItemId);
		return new GenerationResult(true, texturedPath);
	}

	private static GenerationResult ExecuteGenerateAudio(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		if (!AssetWorkflowDefinitions.TryGet(item.WorkflowKind, out AssetWorkflowDescriptor descriptor))
		{
			return new GenerationResult(false, Error: $"Unknown workflow kind '{item.WorkflowKind}'.");
		}

		string prompt = GetOption(item, "FinalPrompt");
		if (string.IsNullOrWhiteSpace(prompt)) prompt = GetOption(item, "Subject");
		string outputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, descriptor.OutputStage, ".wav");
		long seed = RandomSeed();
		AudioModelKind kind = descriptor.Kind == AssetWorkflowKinds.Music ? AudioModelKind.Music : AudioModelKind.Sfx;
		GenerationResult audioResult = StableAudio3Model.Generate(
			new AudioGenerationRequest(
				Kind: kind,
				Prompt: prompt,
				OutputPath: outputPath,
				DurationSeconds: descriptor.AudioDurationSeconds,
				Steps: 8,
				GuidanceScale: 1.0,
				Seed: seed),
			log);
		if (!audioResult.Success) return audioResult;

		var version = new WorkflowVersion
		{
			VersionId = NewVersionId(),
			Stage = descriptor.OutputStage,
			OutputPath = outputPath,
			Prompt = prompt,
			Seed = seed,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			Metadata = new Dictionary<string, string>
			{
				["WorkflowKind"] = descriptor.Kind,
				["AudioKind"] = kind.ToString(),
				["DurationSeconds"] = descriptor.AudioDurationSeconds.ToString()
			}
		};
		AddVersion(item, step, version);
		return new GenerationResult(true, outputPath);
	}

	private static GenerationResult ExecuteGenerateVoice(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		if (!AssetWorkflowDefinitions.TryGet(item.WorkflowKind, out AssetWorkflowDescriptor descriptor))
		{
			return new GenerationResult(false, Error: $"Unknown workflow kind '{item.WorkflowKind}'.");
		}

		string instruction = GetOption(item, "VoiceInstruction");
		if (string.IsNullOrWhiteSpace(instruction)) instruction = "A fitting voice.";
		var lines = new List<string>();
		string serializedLines = GetOption(item, "VoiceLinesJson");
		if (!string.IsNullOrWhiteSpace(serializedLines))
		{
			try
			{
				List<string>? parsedLines = JsonSerializer.Deserialize<List<string>>(serializedLines);
				if (parsedLines != null)
				{
					foreach (string line in parsedLines)
					{
						if (!string.IsNullOrWhiteSpace(line)) lines.Add(line.Trim());
					}
				}
			}
			catch
			{
			}
		}

		if (lines.Count == 0)
		{
			string subject = GetOption(item, "Subject");
			if (string.IsNullOrWhiteSpace(subject)) return new GenerationResult(false, Error: "Voice line text is empty.");
			lines.Add(subject);
		}

		string lastOutputPath = string.Empty;
		foreach (string line in lines)
		{
			AssetWorkflowQueue.WaitWhilePaused();
			AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
			string outputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, descriptor.OutputStage, ".wav");
			long seed = RandomSeed();
			GenerationResult speechResult = Qwen3TtsModel.GenerateSpeech(
				new VoiceGenerationRequest(
					Kind: VoiceModelKind.VoiceDesign,
					Text: line,
					OutputPath: outputPath,
					Instruction: instruction,
					Seed: seed),
				log);
			if (!speechResult.Success) return speechResult;
			lastOutputPath = outputPath;
			var version = new WorkflowVersion
			{
				VersionId = NewVersionId(),
				Stage = descriptor.OutputStage,
				OutputPath = outputPath,
				Prompt = line,
				Seed = seed,
				CreatedUtc = DateTime.UtcNow.ToString("O"),
				Metadata = new Dictionary<string, string>
				{
					["WorkflowKind"] = descriptor.Kind,
					["AudioKind"] = "VoiceDesign",
					["LineText"] = line,
					["VoiceInstruction"] = instruction
				}
			};
			AddVersion(item, step, version);
		}

		return new GenerationResult(true, lastOutputPath);
	}

	private static GenerationResult ExecuteReferenceAnalysis(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		string promptRequest = GetStepParameter(step, "PromptRequest");
		string imagePath = GetStepParameter(step, "ImagePath");
		string? usableImagePath = !string.IsNullOrWhiteSpace(imagePath) && File.Exists(imagePath) ? imagePath : null;
		long analysisSeed = RandomSeed();
		TextModelResult result = GemmaModel.Generate(new TextModelRequest(promptRequest, usableImagePath, Seed: analysisSeed), log);
		if (!result.Success) return new GenerationResult(false, Error: result.Error);
		string workflowKind = GetStepParameter(step, "WorkflowKind");
		string parsedPrompt = AssetWorkflowPromptBuilder.ParseEnhancedPrompt(workflowKind, result.Text, string.Empty);
		if (string.IsNullOrWhiteSpace(parsedPrompt))
		{
			return new GenerationResult(false, Error: "Gemma returned no prompt for the reference asset.");
		}

		string trimmedPrompt = parsedPrompt.Trim();
		AssetWorkflowQueueStore.UpdateItem(item.ItemId, storedItem =>
		{
			storedItem.Options["AnalysisPrompt"] = trimmedPrompt;
			return true;
		});
		return new GenerationResult(true, usableImagePath);
	}

	private static void AddVersion(AssetWorkflowItem item, AssetWorkflowStep step, WorkflowVersion version)
	{
		AssetWorkflowQueueStore.UpdateItem(item.ItemId, storedItem =>
		{
			storedItem.Versions.Add(version);
			return true;
		});
		AssetWorkflowQueueStore.UpdateStep(item.ItemId, step.StepId, currentStep =>
		{
			currentStep.OutputVersionId = version.VersionId;
		}, persist: false);
	}

	private static WorkflowVersion? FindLatestVersion(AssetWorkflowItem item, params string[] stages)
	{
		if (stages.Length == 0) return null;
		for (int index = item.Versions.Count - 1; index >= 0; index--)
		{
			WorkflowVersion version = item.Versions[index];
			foreach (string stage in stages)
			{
				if (string.Equals(version.Stage, stage, StringComparison.Ordinal)) return version;
			}
		}

		return null;
	}

	private static AssetWorkflowStep CreateStep(string stage, string modelKey, string displayName, params (string Key, string Value)[] parameters)
	{
		var parameterMap = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach ((string key, string value) in parameters)
		{
			parameterMap[key] = value ?? string.Empty;
		}

		return new AssetWorkflowStep
		{
			StepId = Guid.NewGuid().ToString("N"),
			Stage = stage,
			ModelKey = modelKey,
			DisplayName = displayName,
			State = AssetWorkflowStepState.Pending,
			Parameters = parameterMap
		};
	}

	private static string GetOption(AssetWorkflowItem item, string key)
	{
		return item.Options.TryGetValue(key, out string? value) ? value : string.Empty;
	}

	private static string GetStepParameter(AssetWorkflowStep step, string key)
	{
		return step.Parameters.TryGetValue(key, out string? value) ? value : string.Empty;
	}

	private static int ParseIntOption(AssetWorkflowItem item, string key, int fallback)
	{
		string value = GetOption(item, key);
		return int.TryParse(value, out int parsed) ? parsed : fallback;
	}

	private static string? GetWorkflowNegativePrompt(string workflowKind)
	{
		return workflowKind switch
		{
			AssetWorkflowKinds.Decals => "text, watermark, border, frame, multiple objects, blurry, low quality, cast shadow",
			AssetWorkflowKinds.Icons => "text, watermark, border, frame, multiple objects, blurry, low quality, cast shadow, scenery",
			AssetWorkflowKinds.SpellSpritesheets => "text, watermark, border, frame, blurry, low quality, scenery",
			AssetWorkflowKinds.Skyboxes => "text, watermark, border, frame, terrain, buildings, trees, ground, blurry, low quality",
			AssetWorkflowKinds.Ribbons => "text, watermark, multiple objects, blurry, low quality, white background",
			AssetWorkflowKinds.Vfx => "text, watermark, multiple objects, blurry, low quality, white background",
			_ => "text, watermark, border, frame, multiple objects, blurry, low quality"
		};
	}

	private static string GetWorkflowJobTitle(string workflowKind)
	{
		return workflowKind switch
		{
			AssetWorkflowKinds.Decals => "Generating decal",
			AssetWorkflowKinds.Tilesheets => "Generating tilesheet",
			AssetWorkflowKinds.Icons => "Generating icon",
			AssetWorkflowKinds.SoundEffects => "Generating sound effect",
			AssetWorkflowKinds.Music => "Generating music",
			AssetWorkflowKinds.VoiceLines => "Generating voice lines",
			AssetWorkflowKinds.SpellSpritesheets => "Generating spell spritesheet",
			AssetWorkflowKinds.Skyboxes => "Generating skybox",
			AssetWorkflowKinds.Ribbons => "Generating ribbon",
			AssetWorkflowKinds.Vfx => "Generating VFX texture",
			_ => "Generating asset"
		};
	}

	private static void DeleteFileIfExists(string? path)
	{
		if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
		try
		{
			File.Delete(path);
		}
		catch
		{
		}
	}

	private static string NewItemId() => $"{DateTime.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..8]}";

	private static string NewVersionId() => Guid.NewGuid().ToString("N");

	private static long RandomSeed() => Random.Shared.NextInt64(0, uint.MaxValue);

	private static string Truncate(string value, int maximumLength)
	{
		return value.Length <= maximumLength ? value : value[..maximumLength] + "...";
	}
}
