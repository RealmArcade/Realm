using System.Globalization;
using System.Text.Json;
using Realm.Shared.Animation;
using Realm.Shared.Audio;
using Realm.Shared.Distribution;
using Realm.Shared.ModelOptimization;
using Realm.Shared.Services;

namespace Realm.Shared.Generation.Workflows;

public static class AssetWorkflowService
{
	private const string RigModeNone = "None";
	private const string RigModeHumanoid = "Humanoid";
	private const string RigModeGeneric = "Generic";

	public const string Reference3DWorkflowKind = AssetWorkflowKinds.Reference3D;
	public const string ReferenceSourceStage = "reference_source";
	public const string ReferenceRawStage = "reference_raw";
	public const string ReferenceReposedStage = "reference_reposed";
	public const string ReferenceImageStage = "reference_image";
	public const string PbrAlbedoStage = "pbr_albedo_512";
	public const string PhotorealReferenceStage = "photoreal_reference_512";
	public const string PbrReferenceStage = "pbr_reference_512";
	public const string MeshStage = "mesh";
	public const string TexturedMeshStage = "textured_mesh";
	public const string RiggedMeshStage = "rigged_mesh";
	public const string LodMeshStage = "lod_mesh";
	public const string FinalizeStage = "finalize";
	public const string PromptEnhanceStage = "prompt_enhance";
	public const string PromptTranslateStage = "prompt_translate";
	public const string GenerateImageStage = "generate_image";
	public const string RemoveTextStage = "remove_text";
	public const string SeamlessStage = "seamless_image";
	public const string ReposeImageStage = "repose_image";
	public const string PrepareSourceImageStage = "prepare_source_image";
	public const string RemoveBackgroundStage = "remove_background";
	public const string GenerateMeshStage = "generate_mesh";
	public const string PaintTextureStage = "texture_mesh";
	public const string GenerateAudioStage = "generate_audio";
	public const string AnimationMotionStage = "animation_motion";
	public const string GenerateVoiceStage = "generate_voice";
	public const string GenerateVoiceSetStage = "generate_voice_set";
	public const string VoiceSetReferenceSampleText = "Yes, commander? Standing ready.";
	public const string ReferenceAnalysisStage = "reference_analysis";
	public const string SearchTagsStage = "search_tags";
	public const string Finalize3DStage = "finalize_3d";
	public const string FinalizeAssetStage = "finalize_asset";
	public const string RegenerateReferenceAssetBlake3Option = "Regenerate_ReferenceAsset_Blake3";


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
		AssetWorkflowQueue.RegisterStepExecutor(PromptTranslateStage, ExecutePromptTranslate);
		AssetWorkflowQueue.RegisterStepExecutor(GenerateImageStage, ExecuteGenerateImage);
		AssetWorkflowQueue.RegisterStepExecutor(RemoveTextStage, ExecuteRemoveText);
		AssetWorkflowQueue.RegisterStepExecutor(SeamlessStage, ExecuteMakeSeamless);
		AssetWorkflowQueue.RegisterStepExecutor(PrepareSourceImageStage, ExecutePrepareSourceImage);
		AssetWorkflowQueue.RegisterStepExecutor(ReposeImageStage, ExecuteReposeImage);
		AssetWorkflowQueue.RegisterStepExecutor(RemoveBackgroundStage, ExecuteRemoveBackground);
		AssetWorkflowQueue.RegisterStepExecutor(GenerateMeshStage, ExecuteGenerateMesh);
		AssetWorkflowQueue.RegisterStepExecutor(PbrAlbedoStage, ExecutePreparePbrReference);
		AssetWorkflowQueue.RegisterStepExecutor(PhotorealReferenceStage, ExecutePhotorealReference);
		AssetWorkflowQueue.RegisterStepExecutor(PbrReferenceStage, ExecuteEstimatePbrMaterials);
		AssetWorkflowQueue.RegisterStepExecutor(PaintTextureStage, ExecutePaintTexture);
		AssetWorkflowQueue.RegisterStepExecutor(GenerateAudioStage, ExecuteGenerateAudio);
		AssetWorkflowQueue.RegisterStepExecutor(AnimationMotionStage, ExecuteGenerateAnimation);
		AssetWorkflowQueue.RegisterStepExecutor(GenerateVoiceStage, ExecuteGenerateVoice);
		AssetWorkflowQueue.RegisterStepExecutor(GenerateVoiceSetStage, ExecuteGenerateVoiceSet);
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
		string initialPrompt,
		bool riggedHumanoid,
		bool applyPlayerColor,
		string maskColor,
		string assetName,
		Action<string>? onImported = null,
		int width = 1024,
		int height = 1024,
		WorkflowJobPriority priority = WorkflowJobPriority.Foreground,
		IReadOnlyDictionary<string, IReadOnlyList<string>>? promptOptionSelections = null,
		string? rigMode = null,
		string? regenerateReferenceAssetBlake3 = null)
	{
		bool sourceImageMode = !string.IsNullOrWhiteSpace(sourceImagePath) && File.Exists(sourceImagePath);
		bool isCharacter = assetKind == ReferenceAssetKind.Character;
		string normalizedRigMode = NormalizeRigModeOption(rigMode, riggedHumanoid);
		bool isRiggedCharacter = isCharacter && normalizedRigMode != RigModeNone;
		bool isRiggedHumanoid = isCharacter && normalizedRigMode == RigModeHumanoid;
		bool rigGeneric = normalizedRigMode == RigModeGeneric;
		string assetKindValue = assetKind.ToString();
		string trimmedInitialPrompt = initialPrompt?.Trim() ?? string.Empty;
		if (!sourceImageMode && trimmedInitialPrompt.Length == 0) return string.Empty;

		string itemId = NewItemId();
		var options = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			["WorkspacePath"] = workspacePath ?? string.Empty,
			["MapName"] = mapName ?? string.Empty,
			["AssetKind"] = assetKindValue,
			["AssetName"] = assetName ?? string.Empty,
			["RiggedHumanoid"] = (normalizedRigMode == RigModeHumanoid).ToString(),
			["RigMode"] = normalizedRigMode,
			["ApplyPlayerColor"] = applyPlayerColor.ToString(),
			["MaskColor"] = maskColor ?? string.Empty,
			["InputMode"] = sourceImageMode ? "source" : "prompt",
			["Prompt"] = trimmedInitialPrompt,
			["PromptOptions"] = SerializePromptOptionSelections(promptOptionSelections),
			["Width"] = width.ToString(),
			["Height"] = height.ToString()
		};
		if (sourceImageMode)
		{
			options["SourceImagePath"] = sourceImagePath!.Trim();
		}
		string normalizedReferenceBlake3 = NormalizeRegenerateReferenceBlake3Option(regenerateReferenceAssetBlake3);
		if (normalizedReferenceBlake3.Length > 0) options[RegenerateReferenceAssetBlake3Option] = normalizedReferenceBlake3;

		var steps = new List<AssetWorkflowStep>();
		if (sourceImageMode)
		{
			steps.Add(CreateStep(PrepareSourceImageStage, AssetWorkflowModelKeys.LocalIo, "Prepare source image"));
			steps.Add(CreateStep(
				RemoveBackgroundStage,
				AssetWorkflowModelKeys.Ben3,
				"Remove Background",
				("InputStage", ReferenceSourceStage),
				("OutputStage", ReferenceImageStage),
				("CropPadResolution", "1024")));
		}
		else
		{
			steps.Add(CreateStep(PromptEnhanceStage, AssetWorkflowModelKeys.Gemma, "Enhance prompt (Gemma 4)"));
			steps.Add(CreateStep(PromptTranslateStage, AssetWorkflowModelKeys.Gemma, "Translate prompt (Gemma 4)"));
			steps.Add(CreateStep(GenerateImageStage, AssetWorkflowModelKeys.Flux2, "Generate reference image (FLUX.2)"));
			steps.Add(CreateStep(
				RemoveBackgroundStage,
				AssetWorkflowModelKeys.Ben3,
				"Remove Background",
				("InputStage", ReferenceRawStage),
				("OutputStage", ReferenceImageStage)));
		}

		if (isRiggedHumanoid)
		{
			steps.Add(CreateStep(ReposeImageStage, AssetWorkflowModelKeys.Flux2, "Re-pose reference (FLUX.2)"));
			steps.Add(CreateStep(
				RemoveBackgroundStage,
				AssetWorkflowModelKeys.Ben3,
				"Remove Background",
				("InputStage", ReferenceReposedStage),
				("OutputStage", ReferenceImageStage)));
		}

		steps.Add(CreateStep(GenerateMeshStage, AssetWorkflowModelKeys.Trellis2Turbo, "Generate mesh (TRELLIS.2 Turbo)"));
		steps.Add(CreateStep(PbrAlbedoStage, AssetWorkflowModelKeys.LocalIo, "Downscale PBR reference (512)"));
		steps.Add(CreateStep(PhotorealReferenceStage, AssetWorkflowModelKeys.Flux2, "Photoreal pre-pass (FLUX.2)"));
		steps.Add(CreateStep(PbrReferenceStage, AssetWorkflowModelKeys.SuperMat, "Estimate PBR maps (SuperMat)"));
		steps.Add(CreateStep(PaintTextureStage, AssetWorkflowModelKeys.GameAssetTex, "Paint texture (GameAsset-Tex 4B)"));

		AssetWorkflowStep finalizeStep = CreateStep(
			Finalize3DStage,
			isRiggedCharacter ? AssetWorkflowModelKeys.SkinTokens : AssetWorkflowModelKeys.AssetFinalize,
			"Add to Asset Library",
			("WorkspacePath", workspacePath ?? string.Empty),
			("AssetName", assetName ?? string.Empty),
			("AssetKind", assetKindValue),
			("AutoRig", isRiggedCharacter.ToString()),
			("RigMode", isRiggedCharacter ? normalizedRigMode : RigModeNone),
			("RigGeneric", (isRiggedCharacter && rigGeneric).ToString()),
			("ApplyPlayerColor", applyPlayerColor.ToString()),
			("MaskColor", maskColor ?? string.Empty));
		steps.Add(finalizeStep);

		string displayName = sourceImageMode
			? $"Reference image: {Truncate(Path.GetFileName(sourceImagePath!), 48)}"
			: $"Reference image: {Truncate(trimmedInitialPrompt, 48)}";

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

	private static string NormalizeRigModeOption(string? rigMode, bool legacyRiggedHumanoid)
	{
		if (!string.IsNullOrWhiteSpace(rigMode))
		{
			if (rigMode.Trim().Equals(RigModeGeneric, StringComparison.OrdinalIgnoreCase)) return RigModeGeneric;
			if (rigMode.Trim().Equals(RigModeHumanoid, StringComparison.OrdinalIgnoreCase)) return RigModeHumanoid;
			return RigModeNone;
		}

		return legacyRiggedHumanoid ? RigModeHumanoid : RigModeNone;
	}

	public static string QueueAnimationWorkflow(
		string workspacePath,
		string mapName,
		string referenceMeshPath,
		string initialPrompt,
		string assetName,
		Action<string>? onImported = null,
		WorkflowJobPriority priority = WorkflowJobPriority.Foreground,
		string? existingItemId = null,
		string? regenerateReferenceAssetBlake3 = null)
	{
		string trimmedPrompt = initialPrompt?.Trim() ?? string.Empty;
		if (trimmedPrompt.Length == 0) return string.Empty;
		if (string.IsNullOrWhiteSpace(referenceMeshPath) || !File.Exists(referenceMeshPath)) return string.Empty;
		string cleanAssetName = NormalizeAssetName(string.IsNullOrWhiteSpace(assetName) ? trimmedPrompt : assetName, Guid.NewGuid().ToString("N"));

		var options = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			["WorkspacePath"] = workspacePath ?? string.Empty,
			["MapName"] = mapName ?? string.Empty,
			["Subject"] = trimmedPrompt,
			["AssetName"] = cleanAssetName,
			["ReferenceMeshPath"] = Path.GetFullPath(referenceMeshPath)
		};
		string normalizedReferenceBlake3 = NormalizeRegenerateReferenceBlake3Option(regenerateReferenceAssetBlake3);
		if (normalizedReferenceBlake3.Length > 0) options[RegenerateReferenceAssetBlake3Option] = normalizedReferenceBlake3;

		AssetWorkflowStep finalizeStep = CreateStep(
			FinalizeAssetStage,
			AssetWorkflowModelKeys.AssetFinalize,
			$"Finalizing asset: {cleanAssetName}",
			("VersionId", string.Empty),
			("WorkspacePath", workspacePath ?? string.Empty),
			("AssetName", cleanAssetName));
		var steps = new List<AssetWorkflowStep>
		{
			CreateStep(PromptEnhanceStage, AssetWorkflowModelKeys.Gemma, "Enhance motion prompt (Gemma 4)"),
			CreateStep(AnimationMotionStage, AssetWorkflowModelKeys.ChimeraAnimation, "Generate animation (Chimera)"),
			finalizeStep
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

		if (!string.IsNullOrWhiteSpace(existingItemId))
		{
			AssetWorkflowItem? existingItem = AssetWorkflowQueueStore.GetItem(existingItemId);
			if (existingItem == null || existingItem.IsCancelled
				|| !string.Equals(existingItem.WorkflowKind, AssetWorkflowKinds.Animation, StringComparison.Ordinal))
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
			WorkflowKind = AssetWorkflowKinds.Animation,
			DisplayName = $"{GetWorkflowJobTitle(AssetWorkflowKinds.Animation)}: {Truncate(trimmedPrompt, 48)}",
			MapName = mapName ?? string.Empty,
			WorkspacePath = workspacePath ?? string.Empty,
			Priority = priority,
			Steps = steps,
			Options = options
		};
		return AssetWorkflowQueue.EnqueueItem(item);
	}

	private static GenerationResult ExecuteGenerateAnimation(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		long jobStartTimestamp = WorkflowTiming.Start();
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();

		string referenceMeshPath = GetOption(item, "ReferenceMeshPath");
		if (string.IsNullOrWhiteSpace(referenceMeshPath) || !File.Exists(referenceMeshPath))
		{
			return new GenerationResult(false, Error: $"Reference mesh not found: {referenceMeshPath}");
		}

		string prompt = GetOption(item, "FinalPrompt");
		if (string.IsNullOrWhiteSpace(prompt)) prompt = GetOption(item, "EnhancedPrompt");
		if (string.IsNullOrWhiteSpace(prompt)) prompt = GetOption(item, "Subject");
		if (string.IsNullOrWhiteSpace(prompt))
		{
			return new GenerationResult(false, Error: "Prompt is empty.");
		}

		string clipName = GetOption(item, "AssetName");
		if (string.IsNullOrWhiteSpace(clipName)) clipName = "motion";
		long seed = RandomSeed();
		string outputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, AnimationMotionStage, WorkflowIntermediateStore.MeshExtension);
		string tempDirectory = WorkflowIntermediateStore.CreateTempDirectory();
		try
		{
			string tempGlbPath = Path.Combine(tempDirectory, "generic.glb");
			string referenceExtension = Path.GetExtension(referenceMeshPath).ToLowerInvariant();
			if (referenceExtension is ".glb" or ".gltf")
			{
				File.Copy(referenceMeshPath, tempGlbPath, true);
			}
			else if (referenceExtension == ".rmesh")
			{
				byte[]? glbBytes = RmeshFile.GetGlbBytesFromFile(referenceMeshPath);
				if (glbBytes == null || glbBytes.Length == 0)
				{
					return new GenerationResult(false, Error: $"Reference mesh has no embedded GLB data: {referenceMeshPath}");
				}
				File.WriteAllBytes(tempGlbPath, glbBytes);
			}
			else
			{
				GenerationResult prepareResult = WorkflowIntermediateStore.ExtractMeshAsGlb(referenceMeshPath, tempGlbPath);
				if (!prepareResult.Success) return prepareResult;
			}

			string rawOutputPath = Path.Combine(tempDirectory, "motion.glb");
			long generateStartTimestamp = WorkflowTiming.Start();
			GenerationResult generateResult = ChimeraAnimationModel.GenerateAnimation(
				new AnimationGenerationRequest(tempGlbPath, prompt, rawOutputPath, clipName, seed),
				log);
			WorkflowTiming.Record("animation.chimera", generateStartTimestamp, $"seed={seed}", item.ItemId);
			if (!generateResult.Success) return generateResult;

			GenerationResult storeResult = WorkflowIntermediateStore.StoreRawGlb(rawOutputPath, outputPath);
			if (!storeResult.Success) return storeResult;

			var version = new WorkflowVersion
			{
				VersionId = NewVersionId(),
				Stage = AnimationMotionStage,
				OutputPath = outputPath,
				Prompt = prompt,
				Seed = seed,
				CreatedUtc = DateTime.UtcNow.ToString("O"),
				Metadata = new Dictionary<string, string>
				{
					["WorkflowKind"] = AssetWorkflowKinds.Animation,
					["ReferenceMeshPath"] = referenceMeshPath,
					["ClipName"] = clipName
				}
			};
			AddVersion(item, step, version);
			WorkflowTiming.Record("stage.animation_motion", jobStartTimestamp, $"seed={seed}", item.ItemId);
			return new GenerationResult(true, outputPath);
		}
		finally
		{
			WorkflowIntermediateStore.DeleteTempDirectory(tempDirectory);
		}
	}

	public static string QueueReference3DReferenceStages(
		string? existingItemId,
		string workspacePath,
		string mapName,
		ReferenceAssetKind assetKind,
		IReadOnlyList<string> initialPrompts,
		IReadOnlyDictionary<string, IReadOnlyList<string>>? promptOptionSelections,
		bool teamColorMask,
		string maskColor,
		bool riggedHumanoid,
		int width,
		int height,
		WorkflowJobPriority priority,
		string? rigMode = null,
		string? regenerateReferenceAssetBlake3 = null)
	{
		var cleanedPrompts = initialPrompts
			.Select(prompt => prompt?.Trim() ?? string.Empty)
			.Where(prompt => prompt.Length > 0)
			.ToList();
		if (cleanedPrompts.Count == 0) return string.Empty;
		string assetKindValue = assetKind.ToString();
		string normalizedRigMode = NormalizeRigModeOption(rigMode, riggedHumanoid);
		bool isRiggedHumanoid = assetKind == ReferenceAssetKind.Character && normalizedRigMode == RigModeHumanoid;

		var options = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			["WorkspacePath"] = workspacePath ?? string.Empty,
			["MapName"] = mapName ?? string.Empty,
			["AssetKind"] = assetKindValue,
			["RiggedHumanoid"] = (normalizedRigMode == RigModeHumanoid).ToString(),
			["RigMode"] = normalizedRigMode,
			["ApplyPlayerColor"] = teamColorMask.ToString(),
			["MaskColor"] = maskColor ?? string.Empty,
			["InputMode"] = "prompt",
			["Prompt"] = cleanedPrompts[0],
			["PromptOptions"] = SerializePromptOptionSelections(promptOptionSelections),
			["Width"] = width.ToString(),
			["Height"] = height.ToString()
		};
		string normalizedReferenceBlake3 = NormalizeRegenerateReferenceBlake3Option(regenerateReferenceAssetBlake3);
		if (normalizedReferenceBlake3.Length > 0) options[RegenerateReferenceAssetBlake3Option] = normalizedReferenceBlake3;

		var steps = new List<AssetWorkflowStep>();
		foreach (string prompt in cleanedPrompts)
		{
			steps.Add(CreateStep(PromptEnhanceStage, AssetWorkflowModelKeys.Gemma, "Enhance prompt (Gemma 4)", ("PromptFallback", prompt)));
			steps.Add(CreateStep(PromptTranslateStage, AssetWorkflowModelKeys.Gemma, "Translate prompt (Gemma 4)"));
			steps.Add(CreateStep(GenerateImageStage, AssetWorkflowModelKeys.Flux2, "Generate reference image (FLUX.2)"));
			steps.Add(CreateStep(
				RemoveBackgroundStage,
				AssetWorkflowModelKeys.Ben3,
				"Remove Background",
				("InputStage", ReferenceRawStage),
				("OutputStage", ReferenceImageStage)));
			if (isRiggedHumanoid)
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
		ReferenceAssetKind? fallbackAssetKind = null)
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
				AssetWorkflowModelKeys.Trellis2Turbo,
				"Generate mesh (TRELLIS.2 Turbo)",
				("ReferenceVersionId", referenceVersion.VersionId),
				("AssetKind", assetKind.ToString())),
			CreateStep(
				PbrAlbedoStage,
				AssetWorkflowModelKeys.LocalIo,
				"Downscale PBR reference (512)",
				("ReferenceVersionId", referenceVersion.VersionId)),
			CreateStep(
				PhotorealReferenceStage,
				AssetWorkflowModelKeys.Flux2,
				"Photoreal pre-pass (FLUX.2)",
				("ReferenceVersionId", referenceVersion.VersionId)),
			CreateStep(
				PbrReferenceStage,
				AssetWorkflowModelKeys.SuperMat,
				"Estimate PBR maps (SuperMat)",
				("ReferenceVersionId", referenceVersion.VersionId)),
			CreateStep(
				PaintTextureStage,
				AssetWorkflowModelKeys.GameAssetTex,
				"Paint texture (GameAsset-Tex 4B)",
				("ReferenceVersionId", referenceVersion.VersionId))
		};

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

	private static string NormalizeRegenerateReferenceBlake3Option(string? value)
	{
		if (string.IsNullOrWhiteSpace(value)) return string.Empty;
		string normalized = ContentAddressableStorage.NormalizeBlake3Hash(value.Trim());
		return normalized.Length == 64 ? normalized : string.Empty;
	}

	public static string NormalizeAssetName(string? assetName, string fallback)
	{
		string source = string.IsNullOrWhiteSpace(assetName) ? $"generated_asset_{fallback}" : assetName.Trim();
		string sourceExtension = Path.GetExtension(source);
		if (sourceExtension.Length > 0 && sourceExtension is ".rmesh" or ".glb" or ".rtex" or ".raud" or ".ranim" or ".png" or ".wav" or ".ogg")
		{
			source = source[..^sourceExtension.Length];
		}
		char[] invalidCharacters = Path.GetInvalidFileNameChars();
		var cleanedCharacters = new List<char>(source.Length);
		foreach (char character in source)
		{
			if (char.IsWhiteSpace(character) || character == '-')
			{
				cleanedCharacters.Add('_');
				continue;
			}
			if (char.IsLetterOrDigit(character) || character == '_')
			{
				cleanedCharacters.Add(char.ToLowerInvariant(character));
				continue;
			}
			if (invalidCharacters.Contains(character)) continue;
			cleanedCharacters.Add('_');
		}

		string cleaned = new string(cleanedCharacters.ToArray());
		while (cleaned.Contains("__", StringComparison.Ordinal)) cleaned = cleaned.Replace("__", "_", StringComparison.Ordinal);
		return cleaned.Trim('_');
	}

	public static string QueueGenericWorkflow(
		string workflowKind,
		string subject,
		string? variant,
		string workspacePath,
		string mapName,
		WorkflowJobPriority priority,
		string? existingItemId = null,
		string assetName = "",
		string? regenerateReferenceAssetBlake3 = null)
	{
		if (!AssetWorkflowDefinitions.TryGet(workflowKind, out AssetWorkflowDescriptor descriptor)
			|| descriptor.OutputKind is AssetWorkflowOutputKind.Reference3D or AssetWorkflowOutputKind.Animation)
		{
			return string.Empty;
		}

		string normalizedSubject = string.IsNullOrWhiteSpace(subject) ? string.Empty : subject.Trim();
		if (normalizedSubject.Length == 0) return string.Empty;
		string normalizedVariant = AssetWorkflowDefinitions.NormalizeVariant(descriptor, variant);
		string cleanAssetName = NormalizeAssetName(string.IsNullOrWhiteSpace(assetName) ? normalizedSubject : assetName, Guid.NewGuid().ToString("N"));

		var options = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			["WorkspacePath"] = workspacePath ?? string.Empty,
			["MapName"] = mapName ?? string.Empty,
			["Subject"] = normalizedSubject,
			["Variant"] = normalizedVariant,
			["AssetName"] = cleanAssetName
		};
		string normalizedReferenceBlake3 = NormalizeRegenerateReferenceBlake3Option(regenerateReferenceAssetBlake3);
		if (normalizedReferenceBlake3.Length > 0) options[RegenerateReferenceAssetBlake3Option] = normalizedReferenceBlake3;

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
					AssetWorkflowModelKeys.Flux2,
					"Remove text (FLUX.2)",
					("InputStage", rawStage)));
			}
			if (workflowKind == AssetWorkflowKinds.Tilesheets)
			{
				steps.Add(CreateStep(
					SeamlessStage,
					AssetWorkflowModelKeys.Flux2,
					"Make seamless (FLUX.2)",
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

		steps.Add(CreateStep(
			FinalizeAssetStage,
			AssetWorkflowModelKeys.AssetFinalize,
			$"Finalizing asset: {cleanAssetName}",
			("VersionId", string.Empty),
			("WorkspacePath", workspacePath ?? string.Empty),
			("AssetName", cleanAssetName)));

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
				&& candidate.Stage is ReferenceImageStage or ReferenceReposedStage or ReferenceSourceStage);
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
			string initialPrompt = GetStepParameter(step, "PromptFallback");
			if (string.IsNullOrWhiteSpace(initialPrompt)) initialPrompt = GetOption(item, "Prompt");
			if (string.IsNullOrWhiteSpace(initialPrompt))
			{
				return new GenerationResult(false, Error: "Prompt is empty.");
			}

			string enhancementPrompt = BuildReferenceEnhancementPrompt(item, initialPrompt);
			long enhanceStart = WorkflowTiming.Start();
			long enhanceSeed = RandomSeed();
			TextModelResult result = GemmaModel.Generate(new TextModelRequest(ReferencePromptBuilder.BuildEnhancementRequest(enhancementPrompt), Seed: enhanceSeed), log);
			WorkflowTiming.Record("gemma.prompt_enhance", enhanceStart, $"seed={enhanceSeed}, success={result.Success}", item.ItemId);
			string enhancedSubject = result.Success && !string.IsNullOrWhiteSpace(result.Text) ? ReferencePromptBuilder.NormalizeEnhancedResponse(result.Text, initialPrompt) : initialPrompt;
			AssetWorkflowQueueStore.UpdateItem(item.ItemId, storedItem =>
			{
				storedItem.Options["EnhancedPrompt"] = enhancedSubject;
				return true;
			});
			WorkflowTiming.Record("stage.prompt_enhance", startTimestamp, string.Empty, item.ItemId);
			return new GenerationResult(true);
		}

		if (item.WorkflowKind is AssetWorkflowKinds.VoiceLines or AssetWorkflowKinds.VoiceSet)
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
			storedItem.Options["EnhancedPrompt"] = enhanced;
			storedItem.Options["FinalPrompt"] = finalPrompt;
			return true;
		});
		return new GenerationResult(true);
	}

	private static GenerationResult ExecutePromptTranslate(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		long startTimestamp = WorkflowTiming.Start();
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();

		string upscaledPrompt = GetOption(item, "EnhancedPrompt");
		if (string.IsNullOrWhiteSpace(upscaledPrompt)) upscaledPrompt = GetOption(item, "Prompt");
		if (string.IsNullOrWhiteSpace(upscaledPrompt))
		{
			return new GenerationResult(false, Error: "Prompt is empty.");
		}

		long translationSeed = RandomSeed();
		string targetLanguage = ReferencePromptBuilder.GetSeedLanguage(translationSeed);
		string translatedPrompt = string.Empty;
		if (!string.Equals(targetLanguage, "English", StringComparison.OrdinalIgnoreCase))
		{
			long translateStart = WorkflowTiming.Start();
			TextModelResult result = GemmaModel.Generate(
				new TextModelRequest(
					ReferencePromptBuilder.BuildTranslationRequest(upscaledPrompt, targetLanguage),
					Seed: translationSeed),
				log);
			WorkflowTiming.Record("gemma.prompt_translate", translateStart, $"seed={translationSeed}, language={targetLanguage}, success={result.Success}", item.ItemId);
			translatedPrompt = result.Success
				? ReferencePromptBuilder.NormalizeTranslationResponse(result.Text, upscaledPrompt)
				: upscaledPrompt;
		}
		AssetWorkflowQueueStore.UpdateItem(item.ItemId, storedItem =>
		{
			storedItem.Options["TranslationLanguage"] = targetLanguage;
			storedItem.Options["TranslatedPrompt"] = translatedPrompt;
			return true;
		});
		WorkflowTiming.Record("stage.prompt_translate", startTimestamp, $"language={targetLanguage}", item.ItemId);
		return new GenerationResult(true);
	}

	private static GenerationResult ExecuteGenerateImage(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		long seed = RandomSeed();
		if (string.Equals(item.WorkflowKind, Reference3DWorkflowKind, StringComparison.Ordinal))
		{
			string finalPrompt = BuildReferenceFinalPrompt(item);
			if (string.IsNullOrWhiteSpace(finalPrompt)) return new GenerationResult(false, Error: "Prompt is empty.");
			int width = ParseIntOption(item, "Width", 1024);
			int height = ParseIntOption(item, "Height", 1024);
			string referenceOutputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, ReferenceRawStage, WorkflowIntermediateStore.ImageExtension);
			string referenceTempDirectory = WorkflowIntermediateStore.CreateTempDirectory();
			try
			{
				string rawPath = Path.Combine(referenceTempDirectory, "image.png");
				long imageStart = WorkflowTiming.Start();
				GenerationResult imageResult = Flux2KleinImageModel.Generate(
					new ImageGenerationRequest(
						Prompt: finalPrompt,
						OutputPath: rawPath,
						Width: width,
						Height: height,
						Steps: 4,
						CfgScale: 1.0,
						Seed: seed),
					log);
				WorkflowTiming.Record("reference.flux_image", imageStart, $"seed={seed}", item.ItemId);
				if (!imageResult.Success) return imageResult;
				GenerationResult storeResult = WorkflowIntermediateStore.StoreImage(rawPath, referenceOutputPath);
				if (!storeResult.Success) return storeResult;

				var referenceMetadata = new Dictionary<string, string>
				{
					["WorkflowKind"] = Reference3DWorkflowKind,
					["RawImagePath"] = referenceOutputPath,
					["Width"] = width.ToString(),
					["Height"] = height.ToString(),
					["AssetKind"] = GetOption(item, "AssetKind")
				};
				var referenceVersion = new WorkflowVersion
				{
					VersionId = NewVersionId(),
					Stage = ReferenceRawStage,
					OutputPath = referenceOutputPath,
					Prompt = finalPrompt,
					Seed = seed,
					CreatedUtc = DateTime.UtcNow.ToString("O"),
					Metadata = referenceMetadata
				};
				AddVersion(item, step, referenceVersion);
				return new GenerationResult(true, referenceOutputPath);
			}
			finally
			{
				WorkflowIntermediateStore.DeleteTempDirectory(referenceTempDirectory);
			}
		}

		if (!AssetWorkflowDefinitions.TryGet(item.WorkflowKind, out AssetWorkflowDescriptor descriptor))
		{
			return new GenerationResult(false, Error: $"Unknown workflow kind '{item.WorkflowKind}'.");
		}

		string prompt = GetOption(item, "FinalPrompt");
		if (string.IsNullOrWhiteSpace(prompt)) prompt = GetOption(item, "Subject");
		string variant = GetOption(item, "Variant");
		string rawStage = $"{descriptor.Kind}_raw";
		string outputStage = descriptor.RemoveBackground || item.WorkflowKind == AssetWorkflowKinds.Tilesheets ? rawStage : descriptor.OutputStage;
		string outputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, outputStage, WorkflowIntermediateStore.ImageExtension);
		string tempDirectory = WorkflowIntermediateStore.CreateTempDirectory();
		try
		{
			string rawPath = Path.Combine(tempDirectory, "image.png");
			GenerationResult result = Flux2KleinImageModel.Generate(
				new ImageGenerationRequest(
					Prompt: prompt,
					OutputPath: rawPath,
					Width: descriptor.ImageWidth,
					Height: descriptor.ImageHeight,
					Steps: 4,
					CfgScale: 1.0,
					Seed: seed),
				log);
			if (!result.Success) return result;
			GenerationResult storeResult = WorkflowIntermediateStore.StoreImage(rawPath, outputPath);
			if (!storeResult.Success) return storeResult;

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
		finally
		{
			WorkflowIntermediateStore.DeleteTempDirectory(tempDirectory);
		}
	}

	private static GenerationResult ExecuteMakeSeamless(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		long jobStartTimestamp = WorkflowTiming.Start();
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		if (!AssetWorkflowDefinitions.TryGet(item.WorkflowKind, out AssetWorkflowDescriptor descriptor))
		{
			return new GenerationResult(false, Error: $"Unknown workflow kind '{item.WorkflowKind}'.");
		}

		string inputStage = GetStepParameter(step, "InputStage");
		if (string.IsNullOrWhiteSpace(inputStage)) inputStage = $"{descriptor.Kind}_raw";
		WorkflowVersion? inputVersion = FindLatestVersion(item, inputStage);
		if (inputVersion == null || !File.Exists(inputVersion.OutputPath))
		{
			return new GenerationResult(false, Error: "Skipped seamless pass because the generated image is missing.");
		}

		string prompt = GetOption(item, "FinalPrompt");
		if (string.IsNullOrWhiteSpace(prompt)) prompt = GetOption(item, "Subject");
		if (string.IsNullOrWhiteSpace(prompt))
		{
			return new GenerationResult(false, Error: "Prompt is empty.");
		}

		long seed = RandomSeed();
		string outputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, descriptor.OutputStage, WorkflowIntermediateStore.ImageExtension);
		string tempDirectory = WorkflowIntermediateStore.CreateTempDirectory();
		try
		{
			string sourcePngPath = Path.Combine(tempDirectory, "source.png");
			GenerationResult prepareResult = WorkflowIntermediateStore.ExtractImageAsPng(inputVersion.OutputPath, sourcePngPath);
			if (!prepareResult.Success) return prepareResult;

			string maskedImagePath = Path.Combine(tempDirectory, "stitched_alpha.png");
			GenerationResult maskResult = SeamlessTextureProcessor.CreateMaskedSeamlessInput(sourcePngPath, maskedImagePath, seed);
			if (!maskResult.Success) return maskResult;

			string inpaintRawPath = Path.Combine(tempDirectory, "inpaint.png");
			long inpaintStartTimestamp = WorkflowTiming.Start();
			GenerationResult inpaintResult = Flux2KleinImageModel.Inpaint(
				new ImageGenerationRequest(
					Prompt: prompt,
					OutputPath: inpaintRawPath,
					ReferenceImagePath: maskedImagePath,
					Steps: 4,
					CfgScale: 1.0,
					Seed: seed,
					Strength: 0.8),
				log);
			WorkflowTiming.Record("flux2.seamless_inpaint", inpaintStartTimestamp, $"seed={seed}", item.ItemId);
			if (!inpaintResult.Success) return inpaintResult;

			string finalPngPath = Path.Combine(tempDirectory, "seamless.png");
			GenerationResult compositeResult = SeamlessTextureProcessor.CompositeSeamlessResult(sourcePngPath, inpaintRawPath, finalPngPath, seed);
			if (!compositeResult.Success) return compositeResult;

			GenerationResult storeResult = WorkflowIntermediateStore.StoreImage(finalPngPath, outputPath);
			if (!storeResult.Success) return storeResult;

			var metadata = new Dictionary<string, string>(inputVersion.Metadata, StringComparer.Ordinal)
			{
				["RawImagePath"] = inputVersion.OutputPath,
				["Seamless"] = "True",
				["SeamThickness"] = SeamlessTextureProcessor.DefaultSeamThickness.ToString(),
				["MaskBlurRadius"] = SeamlessTextureProcessor.DefaultMaskBlurRadius.ToString(CultureInfo.InvariantCulture)
			};
			var version = new WorkflowVersion
			{
				VersionId = NewVersionId(),
				Stage = descriptor.OutputStage,
				ParentVersionId = inputVersion.VersionId,
				OutputPath = outputPath,
				Prompt = prompt,
				Seed = seed,
				CreatedUtc = DateTime.UtcNow.ToString("O"),
				Metadata = metadata
			};
			AddVersion(item, step, version);
			WorkflowTiming.Record("stage.make_seamless", jobStartTimestamp, $"seed={seed}", item.ItemId);
			return new GenerationResult(true, outputPath);
		}
		finally
		{
			WorkflowIntermediateStore.DeleteTempDirectory(tempDirectory);
		}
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
		string outputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, RemoveTextStage, WorkflowIntermediateStore.ImageExtension);
		string tempDirectory = WorkflowIntermediateStore.CreateTempDirectory();
		try
		{
			string rawInputPath = Path.Combine(tempDirectory, "input.png");
			GenerationResult prepareResult = WorkflowIntermediateStore.ExtractImageAsPng(inputVersion.OutputPath, rawInputPath);
			if (!prepareResult.Success) return prepareResult;
			string rawOutputPath = Path.Combine(tempDirectory, "output.png");
			long editStartTimestamp = WorkflowTiming.Start();
			GenerationResult editResult = Flux2KleinImageModel.Generate(
				new ImageGenerationRequest(
					Prompt: Flux2KleinImageModel.RemoveTextPrompt,
					OutputPath: rawOutputPath,
					ReferenceImagePath: rawInputPath,
					Steps: 4,
					CfgScale: 1.0,
					Seed: seed),
				log);
			WorkflowTiming.Record("flux.remove_text", editStartTimestamp, $"seed={seed}", item.ItemId);
			if (!editResult.Success) return editResult;
			GenerationResult storeResult = WorkflowIntermediateStore.StoreImage(rawOutputPath, outputPath);
			if (!storeResult.Success) return storeResult;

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
				Prompt = Flux2KleinImageModel.RemoveTextPrompt,
				Seed = seed,
				CreatedUtc = DateTime.UtcNow.ToString("O"),
				Metadata = metadata
			};
			AddVersion(item, step, version);
			WorkflowTiming.Record("stage.remove_text", jobStartTimestamp, $"seed={seed}", item.ItemId);
			return new GenerationResult(true, outputPath);
		}
		finally
		{
			WorkflowIntermediateStore.DeleteTempDirectory(tempDirectory);
		}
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

		string rawPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, ReferenceSourceStage, WorkflowIntermediateStore.ImageExtension);
		GenerationResult storeResult = WorkflowIntermediateStore.ImportImage(sourcePath, rawPath);
		if (!storeResult.Success) return storeResult;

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
		bool isGenericRig = string.Equals(GetOption(item, "RigMode"), RigModeGeneric, StringComparison.OrdinalIgnoreCase);
		string repairPrompt = isGenericRig
			? ReferencePromptBuilder.GenericReferenceRepairPrompt
			: ReferencePromptBuilder.CharacterReferenceRepairPrompt;
		long repairSeed = RandomSeed();
		string repairedOutputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, ReferenceReposedStage, WorkflowIntermediateStore.ImageExtension);
		string tempDirectory = WorkflowIntermediateStore.CreateTempDirectory();
		try
		{
			string rawInputPath = Path.Combine(tempDirectory, "input.png");
			GenerationResult prepareResult = WorkflowIntermediateStore.ExtractImageAsPng(inputVersion.OutputPath, rawInputPath);
			if (!prepareResult.Success) return prepareResult;
			string repairedRawPath = Path.Combine(tempDirectory, "output.png");
			long repairStartTimestamp = WorkflowTiming.Start();
			GenerationResult repairResult = Flux2KleinImageModel.Generate(
				new ImageGenerationRequest(
					Prompt: repairPrompt,
					OutputPath: repairedRawPath,
					ReferenceImagePath: rawInputPath,
					Width: width,
					Height: height,
					Steps: 4,
					CfgScale: 1.0,
					Seed: repairSeed),
				log);
			WorkflowTiming.Record("reference.flux_repair", repairStartTimestamp, $"seed={repairSeed}", item.ItemId);
			if (!repairResult.Success) return repairResult;
			GenerationResult storeResult = WorkflowIntermediateStore.StoreImage(repairedRawPath, repairedOutputPath);
			if (!storeResult.Success) return storeResult;

			var metadata = new Dictionary<string, string>(inputVersion.Metadata, StringComparer.Ordinal)
			{
				["RawImagePath"] = repairedOutputPath,
				["SourceRawPath"] = inputVersion.OutputPath
			};
			var version = new WorkflowVersion
			{
				VersionId = NewVersionId(),
				Stage = ReferenceReposedStage,
				ParentVersionId = inputVersion.VersionId,
				OutputPath = repairedOutputPath,
				Prompt = inputVersion.Prompt,
				Seed = repairSeed,
				CreatedUtc = DateTime.UtcNow.ToString("O"),
				Metadata = metadata
			};
			AddVersion(item, step, version);
			return new GenerationResult(true, repairedOutputPath);
		}
		finally
		{
			WorkflowIntermediateStore.DeleteTempDirectory(tempDirectory);
		}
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

		long cutoutSeed = RandomSeed();
		string outputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, outputStage, WorkflowIntermediateStore.ImageExtension);
		string tempDirectory = WorkflowIntermediateStore.CreateTempDirectory();
		try
		{
			string rawInputPath = Path.Combine(tempDirectory, "input.png");
			GenerationResult prepareResult = WorkflowIntermediateStore.ExtractImageAsPng(inputVersion.OutputPath, rawInputPath);
			if (!prepareResult.Success) return prepareResult;
			string rawOutputPath = Path.Combine(tempDirectory, "output.png");
			long cutoutStartTimestamp = WorkflowTiming.Start();
			GenerationResult cutoutResult = Ben3BackgroundRemovalModel.RemoveBackground(new BackgroundRemovalRequest(rawInputPath, rawOutputPath, Seed: cutoutSeed), log);
			WorkflowTiming.Record("ben3.background_removal", cutoutStartTimestamp, $"stage={outputStage}, seed={cutoutSeed}", item.ItemId);
			if (!cutoutResult.Success) return cutoutResult;
			string imageToStorePath = rawOutputPath;
			if (int.TryParse(GetStepParameter(step, "CropPadResolution"), out int cropPadSize) && cropPadSize > 0)
			{
				string framedOutputPath = Path.Combine(tempDirectory, "framed.png");
				GenerationResult frameResult = WorkflowIntermediateStore.CropAndFitSquare(rawOutputPath, framedOutputPath, cropPadSize);
				if (!frameResult.Success) return frameResult;
				imageToStorePath = framedOutputPath;
			}
			GenerationResult storeResult = WorkflowIntermediateStore.StoreImage(imageToStorePath, outputPath);
			if (!storeResult.Success) return storeResult;
		}
		finally
		{
			WorkflowIntermediateStore.DeleteTempDirectory(tempDirectory);
		}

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
		int targetFaceCount = ReferenceAssetRules.GetTargetFaceCount(assetKind);
		long meshSeed = RandomSeed();
		string meshPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, MeshStage, WorkflowIntermediateStore.MeshExtension);
		string tempDirectory = WorkflowIntermediateStore.CreateTempDirectory();
		try
		{
			string rawInputPath = Path.Combine(tempDirectory, "input.png");
			GenerationResult prepareResult = WorkflowIntermediateStore.ExtractImageAsPng(referenceVersion.OutputPath, rawInputPath);
			if (!prepareResult.Success) return prepareResult;
			string rawMeshPath = Path.Combine(tempDirectory, "mesh.glb");
			long meshStartTimestamp = WorkflowTiming.Start();
			GenerationResult meshResult = Trellis2MeshModel.GenerateMesh(
				new MeshGenerationRequest(
					rawInputPath,
					rawMeshPath,
					meshSeed,
					TargetResolution: ReferenceAssetRules.MeshResolution,
					TargetFaceCount: targetFaceCount),
				log);
			WorkflowTiming.Record("mesh.trellis2", meshStartTimestamp, $"resolution={ReferenceAssetRules.MeshResolution}, targetFaces={targetFaceCount}", item.ItemId);
			if (!meshResult.Success) return meshResult;
			GenerationResult storeResult = WorkflowIntermediateStore.StoreMesh(rawMeshPath, meshPath);
			if (!storeResult.Success) return storeResult;
		}
		finally
		{
			WorkflowIntermediateStore.DeleteTempDirectory(tempDirectory);
		}

		var version = new WorkflowVersion
		{
			VersionId = NewVersionId(),
			Stage = MeshStage,
			ParentVersionId = referenceVersion.VersionId,
			OutputPath = meshPath,
			Seed = meshSeed,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			Metadata = new Dictionary<string, string>
			{
				["ReferenceVersionId"] = referenceVersion.VersionId,
				["AssetKind"] = assetKind.ToString(),
				["TargetFaceCount"] = targetFaceCount.ToString()
			}
		};
		AddVersion(item, step, version);
		WorkflowTiming.Record("stage.mesh", jobStartTimestamp, $"resolution={ReferenceAssetRules.MeshResolution}, targetFaces={targetFaceCount}", item.ItemId);
		return new GenerationResult(true, meshPath);
	}

	private static GenerationResult ExecutePreparePbrReference(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		long jobStartTimestamp = WorkflowTiming.Start();
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		string referenceVersionId = GetStepParameter(step, "ReferenceVersionId");
		WorkflowVersion? referenceVersion = !string.IsNullOrWhiteSpace(referenceVersionId)
			? item.Versions.LastOrDefault(version => string.Equals(version.VersionId, referenceVersionId, StringComparison.Ordinal))
			: FindLatestVersion(item, ReferenceImageStage, ReferenceRawStage, ReferenceSourceStage);
		if (referenceVersion == null || !File.Exists(referenceVersion.OutputPath))
		{
			return new GenerationResult(false, Error: "Skipped PBR reference preparation because the reference image is missing.");
		}

		string outputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, PbrAlbedoStage, WorkflowIntermediateStore.ImageExtension);
		string tempDirectory = WorkflowIntermediateStore.CreateTempDirectory();
		try
		{
			string rawInputPath = Path.Combine(tempDirectory, "input.png");
			GenerationResult prepareResult = WorkflowIntermediateStore.ExtractImageAsPng(referenceVersion.OutputPath, rawInputPath);
			if (!prepareResult.Success) return prepareResult;
			string rawOutputPath = Path.Combine(tempDirectory, "pbr_albedo.png");
			long resizeStartTimestamp = WorkflowTiming.Start();
			GenerationResult resizeResult = PbrReferenceImageProcessor.ResizeSquare(rawInputPath, rawOutputPath, PbrReferenceImageProcessor.ReferenceResolution);
			WorkflowTiming.Record("pbr.resize", resizeStartTimestamp, $"size={PbrReferenceImageProcessor.ReferenceResolution}", item.ItemId);
			if (!resizeResult.Success) return resizeResult;
			GenerationResult storeResult = WorkflowIntermediateStore.StoreImage(rawOutputPath, outputPath);
			if (!storeResult.Success) return storeResult;
		}
		finally
		{
			WorkflowIntermediateStore.DeleteTempDirectory(tempDirectory);
		}

		var version = new WorkflowVersion
		{
			VersionId = NewVersionId(),
			Stage = PbrAlbedoStage,
			ParentVersionId = referenceVersion.VersionId,
			OutputPath = outputPath,
			Prompt = referenceVersion.Prompt,
			Seed = 0,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			Metadata = new Dictionary<string, string>
			{
				["ReferenceVersionId"] = referenceVersion.VersionId,
				["RawImagePath"] = outputPath,
				["Width"] = PbrReferenceImageProcessor.ReferenceResolution.ToString(),
				["Height"] = PbrReferenceImageProcessor.ReferenceResolution.ToString()
			}
		};
		AddVersion(item, step, version);
		WorkflowTiming.Record("stage.pbr_albedo", jobStartTimestamp, $"size={PbrReferenceImageProcessor.ReferenceResolution}", item.ItemId);
		return new GenerationResult(true, outputPath);
	}

	private static GenerationResult ExecutePhotorealReference(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		long jobStartTimestamp = WorkflowTiming.Start();
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		WorkflowVersion? pbrAlbedoVersion = FindReferenceStageVersion(item, step, PbrAlbedoStage);
		if (pbrAlbedoVersion == null || !File.Exists(pbrAlbedoVersion.OutputPath))
		{
			return new GenerationResult(false, Error: "Skipped photorealistic reference because the downscaled reference image is missing.");
		}

		long photorealSeed = RandomSeed();
		string outputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, PhotorealReferenceStage, WorkflowIntermediateStore.ImageExtension);
		string tempDirectory = WorkflowIntermediateStore.CreateTempDirectory();
		try
		{
			string rawInputPath = Path.Combine(tempDirectory, "input.png");
			GenerationResult prepareResult = WorkflowIntermediateStore.ExtractImageAsPng(pbrAlbedoVersion.OutputPath, rawInputPath);
			if (!prepareResult.Success) return prepareResult;
			string rawOutputPath = Path.Combine(tempDirectory, "output.png");
			long photorealStartTimestamp = WorkflowTiming.Start();
			GenerationResult photorealResult = Flux2KleinImageModel.GeneratePhotorealReference(
				new PhotorealReferenceRequest(
					Prompt: ReferencePromptBuilder.PhotorealReferencePrompt,
					OutputPath: rawOutputPath,
					ReferenceImagePath: rawInputPath,
					Width: PbrReferenceImageProcessor.ReferenceResolution,
					Height: PbrReferenceImageProcessor.ReferenceResolution,
					Steps: 8,
					CfgScale: 1.0,
					Denoise: 0.65,
					Seed: photorealSeed),
				log);
			WorkflowTiming.Record("pbr.photoreal", photorealStartTimestamp, $"seed={photorealSeed}", item.ItemId);
			if (!photorealResult.Success) return photorealResult;
			GenerationResult storeResult = WorkflowIntermediateStore.StoreImage(rawOutputPath, outputPath);
			if (!storeResult.Success) return storeResult;
		}
		finally
		{
			WorkflowIntermediateStore.DeleteTempDirectory(tempDirectory);
		}

		var version = new WorkflowVersion
		{
			VersionId = NewVersionId(),
			Stage = PhotorealReferenceStage,
			ParentVersionId = pbrAlbedoVersion.VersionId,
			OutputPath = outputPath,
			Prompt = ReferencePromptBuilder.PhotorealReferencePrompt,
			Seed = photorealSeed,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			Metadata = new Dictionary<string, string>
			{
				["ReferenceVersionId"] = ResolveReferenceVersionId(pbrAlbedoVersion),
				["PbrAlbedoVersionId"] = pbrAlbedoVersion.VersionId,
				["Width"] = PbrReferenceImageProcessor.ReferenceResolution.ToString(),
				["Height"] = PbrReferenceImageProcessor.ReferenceResolution.ToString()
			}
		};
		AddVersion(item, step, version);
		WorkflowTiming.Record("stage.photoreal_reference", jobStartTimestamp, $"seed={photorealSeed}", item.ItemId);
		return new GenerationResult(true, outputPath);
	}

	private static GenerationResult ExecuteEstimatePbrMaterials(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		long jobStartTimestamp = WorkflowTiming.Start();
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		WorkflowVersion? photorealVersion = FindReferenceStageVersion(item, step, PhotorealReferenceStage);
		if (photorealVersion == null || !File.Exists(photorealVersion.OutputPath))
		{
			return new GenerationResult(false, Error: "Skipped PBR map estimation because the photorealistic reference image is missing.");
		}

		string outputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, PbrReferenceStage, WorkflowIntermediateStore.ImageExtension);
		string tempDirectory = WorkflowIntermediateStore.CreateTempDirectory();
		try
		{
			string rawInputPath = Path.Combine(tempDirectory, "input.png");
			GenerationResult prepareResult = WorkflowIntermediateStore.ExtractImageAsPng(photorealVersion.OutputPath, rawInputPath);
			if (!prepareResult.Success) return prepareResult;
			string rawOutputPath = Path.Combine(tempDirectory, "pbr_reference.png");
			long pbrStartTimestamp = WorkflowTiming.Start();
			GenerationResult pbrResult = SuperMatModel.EstimatePbrMaterials(
				new PbrMaterialRequest(rawInputPath, rawOutputPath, Size: PbrReferenceImageProcessor.ReferenceResolution),
				log);
			WorkflowTiming.Record("pbr.supermat", pbrStartTimestamp, $"size={PbrReferenceImageProcessor.ReferenceResolution}", item.ItemId);
			if (!pbrResult.Success) return pbrResult;
			GenerationResult storeResult = WorkflowIntermediateStore.StoreImage(rawOutputPath, outputPath);
			if (!storeResult.Success) return storeResult;
		}
		finally
		{
			WorkflowIntermediateStore.DeleteTempDirectory(tempDirectory);
		}

		var version = new WorkflowVersion
		{
			VersionId = NewVersionId(),
			Stage = PbrReferenceStage,
			ParentVersionId = photorealVersion.VersionId,
			OutputPath = outputPath,
			Prompt = photorealVersion.Prompt,
			Seed = 0,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			Metadata = new Dictionary<string, string>
			{
				["ReferenceVersionId"] = ResolveReferenceVersionId(photorealVersion),
				["PhotorealVersionId"] = photorealVersion.VersionId,
				["Width"] = PbrReferenceImageProcessor.ReferenceResolution.ToString(),
				["Height"] = PbrReferenceImageProcessor.ReferenceResolution.ToString()
			}
		};
		AddVersion(item, step, version);
		WorkflowTiming.Record("stage.pbr_reference", jobStartTimestamp, $"size={PbrReferenceImageProcessor.ReferenceResolution}", item.ItemId);
		return new GenerationResult(true, outputPath);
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

		WorkflowVersion? pbrReferenceVersion = FindReferenceStageVersion(item, step, PbrReferenceStage);
		if (meshVersion == null || referenceVersion == null || pbrReferenceVersion == null
			|| !File.Exists(meshVersion.OutputPath) || !File.Exists(referenceVersion.OutputPath) || !File.Exists(pbrReferenceVersion.OutputPath))
		{
			return new GenerationResult(false, Error: "Skipped texture painting because an earlier step failed.");
		}

		long textureSeed = RandomSeed();
		string texturedPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, TexturedMeshStage, WorkflowIntermediateStore.MeshExtension);
		string tempDirectory = WorkflowIntermediateStore.CreateTempDirectory();
		try
		{
			string rawMeshPath = Path.Combine(tempDirectory, "input.glb");
			GenerationResult meshPrepareResult = WorkflowIntermediateStore.ExtractMeshAsGlb(meshVersion.OutputPath, rawMeshPath);
			if (!meshPrepareResult.Success) return meshPrepareResult;
			string rawReferencePath = Path.Combine(tempDirectory, "reference.png");
			GenerationResult imagePrepareResult = WorkflowIntermediateStore.ExtractImageAsPng(referenceVersion.OutputPath, rawReferencePath);
			if (!imagePrepareResult.Success) return imagePrepareResult;
			string rawPbrReferencePath = Path.Combine(tempDirectory, "pbr_reference.png");
			GenerationResult pbrPrepareResult = WorkflowIntermediateStore.ExtractImageAsPng(pbrReferenceVersion.OutputPath, rawPbrReferencePath);
			if (!pbrPrepareResult.Success) return pbrPrepareResult;
			string rawOutputPath = Path.Combine(tempDirectory, "output.glb");
			long textureStartTimestamp = WorkflowTiming.Start();
			GenerationResult textureResult = GameAssetTexModel.PaintTexture(
				new MeshTexturingRequest(
					MeshPath: rawMeshPath,
					ReferenceImagePath: rawReferencePath,
					OutputMeshPath: rawOutputPath,
					Seed: textureSeed,
					PbrReferenceImagePath: rawPbrReferencePath,
					PbrResolution: PbrReferenceImageProcessor.ReferenceResolution),
				log);
			WorkflowTiming.Record("texture.gameasset_tex", textureStartTimestamp, $"seed={textureSeed}, pbr={pbrReferenceVersion.VersionId}", item.ItemId);
			if (!textureResult.Success) return textureResult;
			GenerationResult storeResult = WorkflowIntermediateStore.StoreMesh(rawOutputPath, texturedPath);
			if (!storeResult.Success) return storeResult;
		}
		finally
		{
			WorkflowIntermediateStore.DeleteTempDirectory(tempDirectory);
		}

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
				["MeshVersionId"] = meshVersion.VersionId,
				["PbrReferenceVersionId"] = pbrReferenceVersion.VersionId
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
		string outputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, descriptor.OutputStage, WorkflowIntermediateStore.AudioExtension);
		long seed = RandomSeed();
		AudioModelKind kind = descriptor.Kind == AssetWorkflowKinds.Music ? AudioModelKind.Music : AudioModelKind.Sfx;
		string tempDirectory = WorkflowIntermediateStore.CreateTempDirectory();
		try
		{
			string rawOutputPath = Path.Combine(tempDirectory, "audio.wav");
			GenerationResult audioResult = StableAudio3Model.Generate(
				new AudioGenerationRequest(
					Kind: kind,
					Prompt: prompt,
					OutputPath: rawOutputPath,
					DurationSeconds: descriptor.AudioDurationSeconds,
					Steps: 8,
					GuidanceScale: 1.0,
					Seed: seed),
				log);
			if (!audioResult.Success) return audioResult;
			GenerationResult storeResult = WorkflowIntermediateStore.StoreAudio(rawOutputPath, outputPath);
			if (!storeResult.Success) return storeResult;
		}
		finally
		{
			WorkflowIntermediateStore.DeleteTempDirectory(tempDirectory);
		}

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
		string tempDirectory = WorkflowIntermediateStore.CreateTempDirectory();
		try
		{
			foreach (string line in lines)
			{
				AssetWorkflowQueue.WaitWhilePaused();
				AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
				string outputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, descriptor.OutputStage, WorkflowIntermediateStore.AudioExtension);
				long seed = RandomSeed();
				string rawOutputPath = Path.Combine(tempDirectory, $"line_{Guid.NewGuid():N}.wav");
				GenerationResult speechResult = Qwen3TtsModel.GenerateSpeech(
					new VoiceGenerationRequest(
						Kind: VoiceModelKind.VoiceDesign,
						Text: line,
						OutputPath: rawOutputPath,
						Instruction: instruction,
						Seed: seed),
					log);
				if (!speechResult.Success) return speechResult;
				GenerationResult storeResult = WorkflowIntermediateStore.StoreAudio(rawOutputPath, outputPath);
				if (!storeResult.Success) return storeResult;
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
		finally
		{
			WorkflowIntermediateStore.DeleteTempDirectory(tempDirectory);
		}
	}

	public static string QueueVoiceSetWorkflow(
		string workspacePath,
		string mapName,
		string subject,
		string existingArchivePath,
		string suppliedReferenceClipPath,
		string assetName,
		WorkflowJobPriority priority = WorkflowJobPriority.Foreground,
		string? existingItemId = null,
		string eventTags = "",
		string profileId = "",
		string modelId = "",
		string referenceText = "",
		string language = "English")
	{
		string trimmedSubject = subject?.Trim() ?? string.Empty;
		if (trimmedSubject.Length == 0) return string.Empty;
		string cleanAssetName = NormalizeAssetName(string.IsNullOrWhiteSpace(assetName) ? trimmedSubject : assetName, Guid.NewGuid().ToString("N"));
		string resolvedExisting = string.Empty;
		string baseRevision = string.Empty;
		if (!string.IsNullOrWhiteSpace(existingArchivePath))
		{
			resolvedExisting = Path.IsPathRooted(existingArchivePath) ? Path.GetFullPath(existingArchivePath) : Path.GetFullPath(Path.Combine(workspacePath ?? string.Empty, existingArchivePath));
			if (!File.Exists(resolvedExisting)) return string.Empty;
			AudioSetSnapshot? snapshot = AudioSetService.LoadFile(resolvedExisting);
			if (snapshot?.Document.VoiceProfile == null) return string.Empty;
			baseRevision = snapshot.Revision;
			cleanAssetName = Path.GetFileNameWithoutExtension(resolvedExisting);
		}
		var options = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			["WorkspacePath"] = workspacePath ?? string.Empty,
			["MapName"] = mapName ?? string.Empty,
			["Subject"] = trimmedSubject,
			["AssetName"] = cleanAssetName,
			["VoiceSetArchivePath"] = resolvedExisting,
			["VoiceSetAddMode"] = (resolvedExisting.Length > 0).ToString(),
			["VoiceSetRevision"] = baseRevision,
			["ReferenceClipPath"] = string.IsNullOrWhiteSpace(suppliedReferenceClipPath) ? string.Empty : Path.GetFullPath(suppliedReferenceClipPath),
			["ReferenceText"] = referenceText ?? string.Empty,
			["VoiceLanguage"] = string.IsNullOrWhiteSpace(language) ? "English" : language.Trim(),
			["VoiceModelId"] = modelId ?? string.Empty,
			["VoiceProfileId"] = profileId ?? string.Empty,
			["VoiceSetEventTags"] = eventTags ?? string.Empty
		};
		AssetWorkflowStep finalizeStep = CreateStep(
			FinalizeAssetStage,
			AssetWorkflowModelKeys.AssetFinalize,
			$"Committing voice set: {cleanAssetName}",
			("VersionIds", string.Empty),
			("WorkspacePath", workspacePath ?? string.Empty),
			("AssetName", cleanAssetName));
		var steps = new List<AssetWorkflowStep>
		{
			CreateStep(PromptEnhanceStage, AssetWorkflowModelKeys.Gemma, "Design voice and lines (Gemma 4)"),
			CreateStep(GenerateVoiceSetStage, AssetWorkflowModelKeys.Qwen3Tts, resolvedExisting.Length > 0 ? "Generate lines with saved voice profile (Qwen3 TTS)" : "Create voice profile and generate lines (Qwen3 TTS)"),
			finalizeStep
		};
		if (!string.IsNullOrWhiteSpace(existingItemId))
		{
			AssetWorkflowItem? existingItem = AssetWorkflowQueueStore.GetItem(existingItemId);
			if (existingItem == null || existingItem.IsCancelled || !string.Equals(existingItem.WorkflowKind, AssetWorkflowKinds.VoiceSet, StringComparison.Ordinal)) return string.Empty;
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
			WorkflowKind = AssetWorkflowKinds.VoiceSet,
			DisplayName = $"{GetWorkflowJobTitle(AssetWorkflowKinds.VoiceSet)}: {Truncate(trimmedSubject, 48)}",
			MapName = mapName ?? string.Empty,
			WorkspacePath = workspacePath ?? string.Empty,
			Priority = priority,
			Steps = steps,
			Options = options
		};
		return AssetWorkflowQueue.EnqueueItem(item);
	}

	private static GenerationResult ExecuteGenerateVoiceSet(AssetWorkflowItem item, AssetWorkflowStep step, Action<string> log)
	{
		AssetWorkflowQueue.WaitWhilePaused();
		AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
		if (!AssetWorkflowDefinitions.TryGet(item.WorkflowKind, out AssetWorkflowDescriptor descriptor))
			return new GenerationResult(false, Error: $"Unknown workflow kind '{item.WorkflowKind}'.");

		string workspacePath = GetOption(item, "WorkspacePath");
		string archivePath = GetOption(item, "VoiceSetArchivePath");
		if (string.IsNullOrWhiteSpace(archivePath))
		{
			string assetName = NormalizeAssetName(GetOption(item, "AssetName"), Guid.NewGuid().ToString("N"));
			archivePath = Path.Combine(workspacePath, "Assets", "audio", "sfx", assetName + ".raud");
		}
		archivePath = Path.GetFullPath(archivePath);
		string instruction = GetOption(item, "VoiceInstruction");
		if (string.IsNullOrWhiteSpace(instruction)) instruction = $"A fitting voice for {GetOption(item, "Subject")}.";
		string language = GetOption(item, "VoiceLanguage");
		if (string.IsNullOrWhiteSpace(language)) language = "English";
		string referenceText = GetOption(item, "ReferenceText");
		string suppliedReferencePath = GetOption(item, "ReferenceClipPath");
		if (!string.IsNullOrWhiteSpace(suppliedReferencePath) && !File.Exists(suppliedReferencePath)) suppliedReferencePath = string.Empty;

		AudioSetSnapshot? existingSnapshot = File.Exists(archivePath) ? AudioSetService.LoadFile(archivePath) : null;
		if (existingSnapshot != null && existingSnapshot.Document.VoiceProfile == null && string.Equals(GetOption(item, "VoiceSetAddMode"), "True", StringComparison.OrdinalIgnoreCase))
			return new GenerationResult(false, Error: "The selected audio archive is not a voice set with a voice profile.");

		var lines = new List<string>();
		string serializedLines = GetOption(item, "VoiceLinesJson");
		if (!string.IsNullOrWhiteSpace(serializedLines))
		{
			try
			{
				List<string>? parsed = JsonSerializer.Deserialize<List<string>>(serializedLines);
				if (parsed != null)
				{
					foreach (string line in parsed) if (!string.IsNullOrWhiteSpace(line)) lines.Add(line.Trim());
				}
			}
			catch { }
		}
		if (lines.Count == 0)
		{
			string subject = GetOption(item, "Subject");
			if (string.IsNullOrWhiteSpace(subject)) return new GenerationResult(false, Error: "Voice line text is empty.");
			lines.Add(subject);
		}

		string tempDirectory = WorkflowIntermediateStore.CreateTempDirectory();
		try
		{
			AudioVoiceProfile profile;
			string expectedRevision;
			string referenceForModelPath;
			if (existingSnapshot != null)
			{
				profile = existingSnapshot.Document.VoiceProfile!;
				expectedRevision = existingSnapshot.Revision;
				string storedRevision = GetOption(item, "VoiceSetRevision");
				if (!string.IsNullOrWhiteSpace(storedRevision)) expectedRevision = storedRevision;
				else AssetWorkflowQueueStore.UpdateItem(item.ItemId, storedItem => { storedItem.Options["VoiceSetRevision"] = existingSnapshot.Revision; return true; });
				byte[]? referenceBytes = AudioSetService.GetClipBytes(existingSnapshot, profile.ReferenceClipId);
				if (referenceBytes == null || referenceBytes.Length == 0)
				{
					AudioClipRecord? refClip = existingSnapshot.Document.Clips.FirstOrDefault(c => string.Equals(c.Entry, profile.ReferenceEntry, StringComparison.OrdinalIgnoreCase));
					referenceBytes = refClip != null ? AudioSetService.GetClipBytes(existingSnapshot, refClip.ClipId) : null;
				}
				if (referenceBytes == null || referenceBytes.Length == 0)
					return new GenerationResult(false, Error: "The voice profile reference clip is missing from the archive.");
				referenceForModelPath = Path.Combine(tempDirectory, "profile_reference.ogg");
				File.WriteAllBytes(referenceForModelPath, referenceBytes);
				if (string.IsNullOrWhiteSpace(referenceText)) referenceText = profile.ReferenceText;
				if (string.IsNullOrWhiteSpace(instruction)) instruction = profile.Instruction;
				if (string.IsNullOrWhiteSpace(language)) language = profile.Language;
			}
			else
			{
				string referenceSourcePath = suppliedReferencePath;
				if (string.IsNullOrWhiteSpace(referenceSourcePath))
				{
					referenceSourcePath = Path.Combine(tempDirectory, "designed_reference.wav");
					GenerationResult designResult = Qwen3TtsModel.GenerateSpeech(
						new VoiceGenerationRequest(VoiceModelKind.VoiceDesign, VoiceSetReferenceSampleText, referenceSourcePath, Instruction: instruction, Language: language, Seed: RandomSeed()), log);
					if (!designResult.Success) return designResult;
					if (string.IsNullOrWhiteSpace(referenceText)) referenceText = VoiceSetReferenceSampleText;
				}
				if (!AudioConverter.TryReadOggBytes(referenceSourcePath, out byte[] referenceOgg, out string referenceError))
					return new GenerationResult(false, Error: referenceError);
				string configuredProfileId = GetOption(item, "VoiceProfileId");
				string configuredModelId = GetOption(item, "VoiceModelId");
				profile = new AudioVoiceProfile
				{
					ProfileId = string.IsNullOrWhiteSpace(configuredProfileId) ? Guid.NewGuid().ToString("N") : configuredProfileId,
					ModelId = string.IsNullOrWhiteSpace(configuredModelId) ? Qwen3TtsModel.ModelId : configuredModelId,
					ModelKind = "Base",
					Instruction = instruction,
					ReferenceEntry = "reference",
					ReferenceText = referenceText ?? string.Empty,
					Language = language,
					CreatedUtc = DateTime.UtcNow.ToString("O")
				};
				profile.Parameters["cloning"] = "Base";
				profile.Parameters["model_package"] = "qwen3-tts";
				AudioSetOperationResult createResult = AudioSetService.CreateVoiceSet(archivePath, profile, new AudioClipInput
				{
					Entry = "reference",
					DisplayName = "Reference voice",
					Transcript = referenceText ?? string.Empty,
					Source = string.IsNullOrWhiteSpace(suppliedReferencePath) ? "generated" : "supplied",
					AudioData = referenceOgg
				});
				if (!createResult.Success || createResult.Snapshot == null)
					return new GenerationResult(false, Error: createResult.Error);
				profile = createResult.Snapshot.Document.VoiceProfile!;
				expectedRevision = createResult.Snapshot.Revision;
				referenceForModelPath = referenceSourcePath;
			}

			AssetWorkflowQueueStore.UpdateItem(item.ItemId, storedItem =>
			{
				storedItem.Options["VoiceSetArchivePath"] = archivePath;
				storedItem.Options["VoiceSetRevision"] = expectedRevision;
				storedItem.Options["VoiceProfileId"] = profile.ProfileId;
				storedItem.Options["VoiceModelId"] = profile.ModelId;
				return true;
			});

			string lastOutputPath = string.Empty;
			string eventTagsOption = GetOption(item, "VoiceSetEventTags");
			int lineIndex = 0;
			foreach (string line in lines)
			{
				AssetWorkflowQueue.WaitWhilePaused();
				AssetWorkflowQueue.ThrowIfCurrentItemCancelled();
				lineIndex++;
				string outputPath = AssetWorkflowQueueStore.CreateStageOutputPath(item.ItemId, descriptor.OutputStage, WorkflowIntermediateStore.AudioExtension);
				long seed = RandomSeed();
				string rawOutputPath = Path.Combine(tempDirectory, $"line_{Guid.NewGuid():N}.wav");
				bool useBase = profile.ModelKind.Length == 0 || profile.ModelKind.Equals("Base", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(referenceForModelPath);
				GenerationResult speechResult = Qwen3TtsModel.GenerateSpeech(
					new VoiceGenerationRequest(
						Kind: useBase ? VoiceModelKind.Base : VoiceModelKind.VoiceDesign,
						Text: line,
						OutputPath: rawOutputPath,
						Instruction: string.IsNullOrWhiteSpace(profile.Instruction) ? instruction : profile.Instruction,
						VoiceReferencePath: referenceForModelPath,
						ReferenceText: string.IsNullOrWhiteSpace(profile.ReferenceText) ? referenceText : profile.ReferenceText,
						Language: string.IsNullOrWhiteSpace(profile.Language) ? language : profile.Language,
						Seed: seed),
					log);
				if (!speechResult.Success) return speechResult;
				GenerationResult storeResult = WorkflowIntermediateStore.StoreAudio(rawOutputPath, outputPath);
				if (!storeResult.Success) return storeResult;
				lastOutputPath = outputPath;
				var version = new WorkflowVersion
				{
					VersionId = Guid.NewGuid().ToString("N"),
					Stage = descriptor.OutputStage,
					OutputPath = outputPath,
					Prompt = line,
					Seed = seed,
					CreatedUtc = DateTime.UtcNow.ToString("O"),
					Metadata = new Dictionary<string, string>
					{
						["WorkflowKind"] = descriptor.Kind,
						["AudioKind"] = "VoiceSet",
						["LineText"] = line,
						["VoiceInstruction"] = profile.Instruction,
						["ProfileId"] = profile.ProfileId,
						["ModelId"] = profile.ModelId,
						["ModelKind"] = profile.ModelKind,
						["ArchivePath"] = archivePath,
						["ExpectedRevision"] = expectedRevision,
						["ReferencePath"] = string.IsNullOrWhiteSpace(suppliedReferencePath) && existingSnapshot == null && File.Exists(Path.Combine(tempDirectory, "designed_reference.wav")) ? string.Empty : referenceForModelPath,
						["ReferenceText"] = profile.ReferenceText,
						["Language"] = profile.Language,
						["EventTags"] = eventTagsOption
					}
				};
				AddVersion(item, step, version);
			}
			return new GenerationResult(true, lastOutputPath);
		}
		finally
		{
			WorkflowIntermediateStore.DeleteTempDirectory(tempDirectory);
		}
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

	private static WorkflowVersion? FindReferenceStageVersion(AssetWorkflowItem item, AssetWorkflowStep step, string stage)
	{
		string referenceVersionId = GetStepParameter(step, "ReferenceVersionId");
		if (!string.IsNullOrWhiteSpace(referenceVersionId))
		{
			WorkflowVersion? matchingVersion = item.Versions.LastOrDefault(version =>
				string.Equals(version.Stage, stage, StringComparison.Ordinal)
				&& version.Metadata.TryGetValue("ReferenceVersionId", out string? storedReferenceVersionId)
				&& string.Equals(storedReferenceVersionId, referenceVersionId, StringComparison.Ordinal));
			if (matchingVersion != null) return matchingVersion;
		}

		return FindLatestVersion(item, stage);
	}

	private static string ResolveReferenceVersionId(WorkflowVersion version)
	{
		if (version.Metadata.TryGetValue("ReferenceVersionId", out string? referenceVersionId)
			&& !string.IsNullOrWhiteSpace(referenceVersionId))
		{
			return referenceVersionId;
		}

		return version.ParentVersionId ?? version.VersionId;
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

	private static string BuildReferenceFinalPrompt(AssetWorkflowItem item)
	{
		string initialPrompt = GetOption(item, "Prompt");
		if (string.IsNullOrWhiteSpace(initialPrompt)) return string.Empty;
		string enhancedPrompt = GetOption(item, "EnhancedPrompt");
		if (string.IsNullOrWhiteSpace(enhancedPrompt)) return BuildReferenceFluxPrompt(item, initialPrompt);
		string hardCodedPrefixAndSuffix = BuildReferenceHardCodedPrefixAndSuffix(item);
		string translationLanguage = GetOption(item, "TranslationLanguage");
		string translatedPrompt = GetOption(item, "TranslatedPrompt");
		bool hasTranslation = !string.IsNullOrWhiteSpace(translatedPrompt)
			&& !string.Equals(translationLanguage, "English", StringComparison.OrdinalIgnoreCase);
		return hasTranslation
			? $"{translatedPrompt} {initialPrompt} {hardCodedPrefixAndSuffix} {enhancedPrompt}"
			: $"{initialPrompt} {hardCodedPrefixAndSuffix} {enhancedPrompt}";
	}

	private static string BuildReferenceFluxPrompt(AssetWorkflowItem item, string subject)
	{
		ReferenceAssetKind assetKind = ResolveItemReferenceAssetKind(item);
		bool teamColorMask = ResolveItemTeamColorMask(item);
		string maskColor = GetOption(item, "MaskColor");
		Dictionary<string, IReadOnlyList<string>> promptOptionSelections = DeserializePromptOptionSelections(GetOption(item, "PromptOptions"));
		return ReferencePromptBuilder.BuildPrompt(assetKind, subject, promptOptionSelections, teamColorMask, maskColor, ResolveItemReferenceRigKind(item));
	}

	private static string BuildReferenceHardCodedPrefixAndSuffix(AssetWorkflowItem item)
	{
		ReferenceAssetKind assetKind = ResolveItemReferenceAssetKind(item);
		bool teamColorMask = ResolveItemTeamColorMask(item);
		string maskColor = GetOption(item, "MaskColor");
		Dictionary<string, IReadOnlyList<string>> promptOptionSelections = DeserializePromptOptionSelections(GetOption(item, "PromptOptions"));
		return ReferencePromptBuilder.BuildHardCodedPrefixAndSuffix(assetKind, promptOptionSelections, teamColorMask, maskColor, ResolveItemReferenceRigKind(item));
	}

	private static ReferenceAssetKind ResolveItemReferenceAssetKind(AssetWorkflowItem item)
	{
		return Enum.TryParse(GetOption(item, "AssetKind"), true, out ReferenceAssetKind parsedAssetKind)
			? parsedAssetKind
			: ReferenceAssetKind.Prop;
	}

	private static RealmAnimationRigKind? ResolveItemReferenceRigKind(AssetWorkflowItem item)
	{
		bool legacyHumanoid = bool.TryParse(GetOption(item, "RiggedHumanoid"), out bool parsedRiggedHumanoid) && parsedRiggedHumanoid;
		string rigMode = NormalizeRigModeOption(GetOption(item, "RigMode"), legacyHumanoid);
		if (rigMode == RigModeHumanoid) return RealmAnimationRigKind.Humanoid;
		if (rigMode == RigModeGeneric) return RealmAnimationRigKind.Generic;
		return null;
	}

	private static bool ResolveItemTeamColorMask(AssetWorkflowItem item)
	{
		return bool.TryParse(GetOption(item, "ApplyPlayerColor"), out bool parsedTeamColorMask) && parsedTeamColorMask;
	}

	private static string BuildReferenceEnhancementPrompt(AssetWorkflowItem item, string initialPrompt)
	{
		ReferenceAssetKind assetKind = ResolveItemReferenceAssetKind(item);
		bool teamColorMask = ResolveItemTeamColorMask(item);
		if (!teamColorMask || assetKind is not (ReferenceAssetKind.Character or ReferenceAssetKind.Building))
		{
			return initialPrompt;
		}
		string teamColorInstruction = ReferencePromptBuilder.BuildTeamColorInstruction(GetOption(item, "MaskColor"));
		return teamColorInstruction.Length == 0 ? initialPrompt : $"{teamColorInstruction} {initialPrompt}";
	}

	private static string SerializePromptOptionSelections(IReadOnlyDictionary<string, IReadOnlyList<string>>? promptOptionSelections)
	{
		if (promptOptionSelections == null || promptOptionSelections.Count == 0) return string.Empty;
		var serializableSelections = new Dictionary<string, string[]>(StringComparer.Ordinal);
		foreach (KeyValuePair<string, IReadOnlyList<string>> selection in promptOptionSelections)
		{
			if (string.IsNullOrWhiteSpace(selection.Key) || selection.Value == null) continue;
			string[] values = selection.Value
				.Select(value => value?.Trim() ?? string.Empty)
				.Where(value => value.Length > 0)
				.ToArray();
			if (values.Length > 0) serializableSelections[selection.Key] = values;
		}
		return serializableSelections.Count == 0 ? string.Empty : JsonSerializer.Serialize(serializableSelections);
	}

	private static Dictionary<string, IReadOnlyList<string>> DeserializePromptOptionSelections(string serializedSelections)
	{
		if (string.IsNullOrWhiteSpace(serializedSelections)) return new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
		try
		{
			Dictionary<string, string[]>? parsedSelections = JsonSerializer.Deserialize<Dictionary<string, string[]>>(serializedSelections);
			if (parsedSelections == null) return new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
			var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
			foreach (KeyValuePair<string, string[]> selection in parsedSelections)
			{
				if (string.IsNullOrWhiteSpace(selection.Key) || selection.Value == null) continue;
				string[] values = selection.Value
					.Where(value => !string.IsNullOrWhiteSpace(value))
					.Select(value => value.Trim())
					.ToArray();
				if (values.Length > 0) result[selection.Key] = values;
			}
			return result;
		}
		catch (JsonException)
		{
			return new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
		}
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
			AssetWorkflowKinds.VoiceSet => "Generating voice set",
			AssetWorkflowKinds.SpellSpritesheets => "Generating spell spritesheet",
			AssetWorkflowKinds.Skyboxes => "Generating skybox",
			AssetWorkflowKinds.Ribbons => "Generating ribbon",
			AssetWorkflowKinds.Vfx => "Generating VFX texture",
			AssetWorkflowKinds.Animation => "Generating animation",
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
