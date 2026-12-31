using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;
using Realm.Client.Core;
using Realm.Client.UI;
using Realm.Client.Utils;
using Realm.EditorAPI;
using Realm.Shared.Animation;
using Realm.Shared.Generation.Workflows;
using Realm.Shared.Metadata;

namespace Realm.Client.Services;

public partial class EditorService
{
	private static readonly string[] ValidNoiseTypes = ["Perlin", "Simplex", "SimplexSmooth", "Cellular", "ValueCubic", "Value"];
	private static readonly string[] ValidFractalTypes = ["Fbm", "Ridged", "PingPong", "None"];
	private static readonly string[] ValidAiAssetRigModes = ["None", "Humanoid", "Generic"];

	public EditorOperationResult GenerateNoiseTexture(
		string assetName = "",
		int resolution = 512,
		string noiseType = "Perlin",
		int seed = 1337,
		float frequency = 0.015f,
		string fractalType = "Fbm",
		int octaves = 5,
		float lacunarity = 2.0f,
		float gain = 0.5f,
		float weightedStrength = 0.0f,
		bool invert = false,
		bool normalize = true,
		bool flowMap = false,
		bool colorRamp = false,
		string colorA = "#000000",
		string colorB = "#FFFFFF")
	{
		string wsPath = string.IsNullOrEmpty(_editingDirectory) ? GetWorkspacePath() : _editingDirectory;
		if (string.IsNullOrWhiteSpace(wsPath)) return EditorOperationResult.Failed("No map workspace is open.");
		if (resolution is not (128 or 256 or 512 or 1024)) return EditorOperationResult.Failed("Resolution must be 128, 256, 512 or 1024.");
		if (!ValidNoiseTypes.Contains(noiseType, StringComparer.OrdinalIgnoreCase)) return EditorOperationResult.Failed($"Unknown noise type '{noiseType}'. Allowed: {string.Join(", ", ValidNoiseTypes)}.");
		if (!ValidFractalTypes.Contains(fractalType, StringComparer.OrdinalIgnoreCase)) return EditorOperationResult.Failed($"Unknown fractal type '{fractalType}'. Allowed: {string.Join(", ", ValidFractalTypes)}.");

		string canonicalNoiseType = ValidNoiseTypes.First(type => string.Equals(type, noiseType, StringComparison.OrdinalIgnoreCase));
		string canonicalFractalType = ValidFractalTypes.First(type => string.Equals(type, fractalType, StringComparison.OrdinalIgnoreCase));
		string cleanBase = string.IsNullOrWhiteSpace(assetName)
			? BuildUniqueNoiseBaseName(wsPath)
			: assetName.Trim().ToLowerInvariant().Replace(' ', '_').Replace(".rtex", string.Empty);
		if (string.IsNullOrWhiteSpace(cleanBase)) return EditorOperationResult.Failed("Asset name is empty after sanitizing.");

		string fileName = $"{cleanBase}.rtex";
		string outputDirectory = Path.Combine(wsPath, "Assets", "noise");
		string outputRtex = Path.Combine(outputDirectory, fileName);

		var config = new JsonObject
		{
			["asset_type"] = "Noise",
			["generator"] = "FastNoiseLite",
			["noise_type"] = canonicalNoiseType,
			["seed"] = seed,
			["frequency"] = frequency,
			["fractal_type"] = canonicalFractalType,
			["fractal_octaves"] = Math.Clamp(octaves, 1, 10),
			["fractal_lacunarity"] = lacunarity,
			["fractal_gain"] = gain,
			["fractal_weighted_strength"] = weightedStrength,
			["invert"] = invert,
			["normalize"] = normalize,
			["flow_map"] = flowMap,
			["is_flow_map"] = flowMap,
			["width"] = resolution,
			["height"] = resolution,
			["color_mode"] = colorRamp ? "ColorRamp" : "Grayscale"
		};

		if (colorRamp)
		{
			config["color_a"] = NormalizeHexColor(colorA);
			config["color_b"] = NormalizeHexColor(colorB);
		}

		try
		{
			Directory.CreateDirectory(outputDirectory);
			string blake3Hash = NoiseTextureGenerator.GenerateAndSaveRtex(config, outputRtex);
			MapAssetHelper.UpdateManifestAsset(wsPath, "Noise", fileName, blake3Hash);
			GameContext.MetadataService.UpdateMetadata(wsPath, metadata =>
			{
				metadata.NoiseTextures ??= new(StringComparer.OrdinalIgnoreCase);
				metadata.NoiseTextures[fileName] = new TextureMetadata
				{
					NoiseConfig = config.ToJsonString()
				};
			});
			GameContext.AssetIndexService?.RescanAllDirectories();
			GameContext.MapEditorHud?.ReadMetadataAndRefreshTextures();
			GameContext.MapEditorHud?.ShowFeedback(string.Format(TranslationServer.Translate("Generated noise texture '{0}' ({1}x{1})!"), fileName, resolution));
			return EditorOperationResult.Succeeded();
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[EditorService] GenerateNoiseTexture error: {ex.Message}");
			return EditorOperationResult.Failed(ex.Message);
		}
	}

	public AiAssetGenerationLaunchResult GenerateAiAssetImages(
		string subject,
		string assetKind = "Prop",
		string[]? styleValues = null,
		string sessionId = "",
		string[]? genderValues = null,
		bool teamColorMask = true,
		string rigMode = "",
		string regenerateReferenceAssetBlake3 = "")
	{
		if (!Enum.TryParse(assetKind, true, out ReferenceAssetKind kind))
		{
			return new AiAssetGenerationLaunchResult(false, $"Unknown asset kind '{assetKind}'. Allowed: Prop, Character, Building, Weapon, Projectile.", sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
		}
		if (!TryNormalizeAiAssetRigMode(rigMode, out string normalizedRigMode, out string rigModeError))
			return new AiAssetGenerationLaunchResult(false, rigModeError, sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
		if (normalizedRigMode.Length == 0) normalizedRigMode = "Humanoid";

		if (!TryResolvePromptOptionValues("style", styleValues, GameSettings.ReferenceStyleSelections, out List<string> resolvedStyles, out string styleError))
			return new AiAssetGenerationLaunchResult(false, styleError, sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
		if (!TryResolvePromptOptionValues("gender", genderValues, null, out List<string> resolvedGenders, out string genderError))
			return new AiAssetGenerationLaunchResult(false, genderError, sessionId ?? string.Empty, string.Empty, Array.Empty<string>());

		var selections = new Dictionary<string, IReadOnlyList<string>>
		{
			["style"] = resolvedStyles,
			["gender"] = resolvedGenders
		};
		string resolvedSubject = ReferencePromptBuilder.ResolveSubject(kind, subject);
		RealmAnimationRigKind? rigKind = normalizedRigMode switch
		{
			"Humanoid" => RealmAnimationRigKind.Humanoid,
			"Generic" => RealmAnimationRigKind.Generic,
			_ => null
		};
		List<string> prompts = ReferencePromptBuilder.Expand(kind, resolvedSubject, selections, randomizeOrder: true, teamColorMask: teamColorMask, rig: rigKind)
			.Select(prompt => prompt.Trim())
			.Where(prompt => prompt.Length > 0)
			.ToList();
		if (prompts.Count == 0)
			return new AiAssetGenerationLaunchResult(false, "No prompts were produced from the selected options.", sessionId ?? string.Empty, string.Empty, Array.Empty<string>());

		string workspacePath = ResolveAiWorkspacePath();
		string mapName = AssetWorkflowService.ResolveMapName(workspacePath);
		string existingItemId = sessionId?.Trim() ?? string.Empty;
		if (existingItemId.Length > 0)
		{
			AssetWorkflowItem? existingItem = AssetWorkflowQueueStore.GetItem(existingItemId);
			if (existingItem == null)
				return new AiAssetGenerationLaunchResult(false, $"Queued item '{existingItemId}' was not found.", existingItemId, string.Empty, prompts.ToArray());
			if (!string.Equals(existingItem.WorkflowKind, AssetWorkflowService.Reference3DWorkflowKind, StringComparison.Ordinal))
				return new AiAssetGenerationLaunchResult(false, $"Queued item '{existingItemId}' belongs to workflow '{existingItem.WorkflowKind}', not '{AssetWorkflowService.Reference3DWorkflowKind}'.", existingItemId, string.Empty, prompts.ToArray());
		}

		string itemId = AssetWorkflowService.QueueReference3DReferenceStages(
			existingItemId.Length > 0 ? existingItemId : null,
			workspacePath,
			mapName,
			kind,
			[resolvedSubject],
			selections,
			teamColorMask,
			ReferencePromptBuilder.DefaultTeamColorHex,
			riggedHumanoid: string.Equals(normalizedRigMode, "Humanoid", StringComparison.Ordinal),
			width: 1024,
			height: 1024,
			priority: WorkflowJobPriority.Foreground,
			rigMode: normalizedRigMode,
			regenerateReferenceAssetBlake3: regenerateReferenceAssetBlake3);
		if (string.IsNullOrEmpty(itemId))
			return new AiAssetGenerationLaunchResult(false, "The queued item was not found, was cancelled, or could not be queued.", existingItemId, string.Empty, prompts.ToArray());

		return new AiAssetGenerationLaunchResult(true, string.Empty, itemId, itemId, prompts.ToArray());
	}

	public AiAssetGenerationLaunchResult GenerateAiAsset(
		string workflowKind,
		string subject,
		string variant = "",
		string sessionId = "",
		string regenerateReferenceAssetBlake3 = "")
	{
		if (!AssetWorkflowDefinitions.TryGet(workflowKind, out AssetWorkflowDescriptor descriptor))
		{
			return new AiAssetGenerationLaunchResult(false, $"Unknown workflow kind '{workflowKind}'.", sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
		}
		if (string.Equals(descriptor.Kind, AssetWorkflowKinds.VoiceSet, StringComparison.Ordinal))
		{
			return GenerateAiAssetVoiceSet(subject, sessionId: sessionId);
		}
		if (descriptor.OutputKind == AssetWorkflowOutputKind.Reference3D)
		{
			return new AiAssetGenerationLaunchResult(false, "Use GenerateAiAssetImages and GenerateAiAssetMesh for the 3D mesh workflow.", sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
		}
		if (descriptor.OutputKind == AssetWorkflowOutputKind.Animation)
		{
			return new AiAssetGenerationLaunchResult(false, "Use GenerateAiAssetAnimation with a reference mesh for the animation workflow.", sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
		}
		if (string.IsNullOrWhiteSpace(subject))
		{
			return new AiAssetGenerationLaunchResult(false, "Subject is empty.", sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
		}

		string existingItemId = sessionId?.Trim() ?? string.Empty;
		if (existingItemId.Length > 0)
		{
			AssetWorkflowItem? existingItem = AssetWorkflowQueueStore.GetItem(existingItemId);
			if (existingItem == null)
				return new AiAssetGenerationLaunchResult(false, $"Queued item '{existingItemId}' was not found.", existingItemId, string.Empty, Array.Empty<string>());
			if (!string.Equals(existingItem.WorkflowKind, workflowKind, StringComparison.Ordinal))
				return new AiAssetGenerationLaunchResult(false, $"Queued item '{existingItemId}' belongs to workflow '{existingItem.WorkflowKind}', not '{workflowKind}'.", existingItemId, string.Empty, Array.Empty<string>());
		}

		string workspacePath = ResolveAiWorkspacePath();
		string mapName = AssetWorkflowService.ResolveMapName(workspacePath);
		string normalizedVariant = AssetWorkflowDefinitions.NormalizeVariant(descriptor, variant);
		string itemId = AssetWorkflowService.QueueGenericWorkflow(
			workflowKind,
			subject,
			normalizedVariant,
			workspacePath,
			mapName,
			WorkflowJobPriority.Foreground,
			existingItemId.Length > 0 ? existingItemId : null,
			assetName: string.Empty,
			regenerateReferenceAssetBlake3: regenerateReferenceAssetBlake3);
		if (string.IsNullOrEmpty(itemId))
		{
			return new AiAssetGenerationLaunchResult(false, "The queued item was not found, was cancelled, or the workflow could not be queued.", existingItemId, string.Empty, Array.Empty<string>());
		}
		return new AiAssetGenerationLaunchResult(true, string.Empty, itemId, itemId, [subject.Trim()]);
	}

	public AiAssetGenerationLaunchResult GenerateAiAssetDecals(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Decals, subject, string.Empty, sessionId, regenerateReferenceAssetBlake3);

	public AiAssetGenerationLaunchResult GenerateAiAssetTilesheets(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Tilesheets, subject, string.Empty, sessionId, regenerateReferenceAssetBlake3);

	public AiAssetGenerationLaunchResult GenerateAiAssetIcons(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Icons, subject, string.Empty, sessionId, regenerateReferenceAssetBlake3);

	public AiAssetGenerationLaunchResult GenerateAiAssetSoundEffects(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "") =>
		GenerateAiAsset(AssetWorkflowKinds.SoundEffects, subject, string.Empty, sessionId, regenerateReferenceAssetBlake3);

	public AiAssetGenerationLaunchResult GenerateAiAssetMusic(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Music, subject, string.Empty, sessionId, regenerateReferenceAssetBlake3);

	public AiAssetGenerationLaunchResult GenerateAiAssetVoiceLines(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "") =>
		GenerateAiAsset(AssetWorkflowKinds.VoiceLines, subject, string.Empty, sessionId, regenerateReferenceAssetBlake3);

	public AiAssetGenerationLaunchResult GenerateAiAssetSpellSpritesheets(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "") =>
		GenerateAiAsset(AssetWorkflowKinds.SpellSpritesheets, subject, string.Empty, sessionId, regenerateReferenceAssetBlake3);

	public AiAssetGenerationLaunchResult GenerateAiAssetSkyboxes(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Skyboxes, subject, string.Empty, sessionId, regenerateReferenceAssetBlake3);

	public AiAssetGenerationLaunchResult GenerateAiAssetRibbons(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Ribbons, subject, string.Empty, sessionId, regenerateReferenceAssetBlake3);

	public AiAssetGenerationLaunchResult GenerateAiAssetVfx(string subject, string variant = AssetWorkflowDefinitions.RadialVariant, string sessionId = "", string regenerateReferenceAssetBlake3 = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Vfx, subject, variant, sessionId, regenerateReferenceAssetBlake3);

	public AiAssetGenerationLaunchResult GenerateAiAssetVfxRadial(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Vfx, subject, AssetWorkflowDefinitions.RadialVariant, sessionId, regenerateReferenceAssetBlake3);

	public AiAssetGenerationLaunchResult GenerateAiAssetVfxVertical(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Vfx, subject, AssetWorkflowDefinitions.VerticalVariant, sessionId, regenerateReferenceAssetBlake3);

	public AiAssetGenerationLaunchResult GenerateAiAssetAnimation(
		string subject,
		string referenceMeshPath,
		string assetName = "",
		string sessionId = "",
		string regenerateReferenceAssetBlake3 = "")
	{
		string trimmedSubject = subject?.Trim() ?? string.Empty;
		string existingItemId = sessionId?.Trim() ?? string.Empty;
		if (trimmedSubject.Length == 0)
			return new AiAssetGenerationLaunchResult(false, "Subject is empty.", existingItemId, string.Empty, Array.Empty<string>());

		if (existingItemId.Length > 0)
		{
			AssetWorkflowItem? existingItem = AssetWorkflowQueueStore.GetItem(existingItemId);
			if (existingItem == null)
				return new AiAssetGenerationLaunchResult(false, $"Queued item '{existingItemId}' was not found.", existingItemId, string.Empty, Array.Empty<string>());
			if (!string.Equals(existingItem.WorkflowKind, AssetWorkflowKinds.Animation, StringComparison.Ordinal))
				return new AiAssetGenerationLaunchResult(false, $"Queued item '{existingItemId}' belongs to workflow '{existingItem.WorkflowKind}', not '{AssetWorkflowKinds.Animation}'.", existingItemId, string.Empty, Array.Empty<string>());
		}

		string workspacePath = ResolveAiWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath))
			return new AiAssetGenerationLaunchResult(false, "No map workspace is open.", existingItemId, string.Empty, Array.Empty<string>());
		string resolvedMeshPath = ResolveAiAnimationReferenceMeshPath(referenceMeshPath, workspacePath);
		if (resolvedMeshPath.Length == 0)
			return new AiAssetGenerationLaunchResult(false, $"Reference mesh not found: '{referenceMeshPath}'. Pass an existing .rmesh path, absolute or relative to the open map workspace.", existingItemId, string.Empty, Array.Empty<string>());

		string mapName = AssetWorkflowService.ResolveMapName(workspacePath);
		string itemId = AssetWorkflowService.QueueAnimationWorkflow(
			workspacePath,
			mapName,
			resolvedMeshPath,
			trimmedSubject,
			assetName?.Trim() ?? string.Empty,
			onImported: null,
			priority: WorkflowJobPriority.Foreground,
			existingItemId: existingItemId.Length > 0 ? existingItemId : null,
			regenerateReferenceAssetBlake3: regenerateReferenceAssetBlake3);
		if (string.IsNullOrEmpty(itemId))
			return new AiAssetGenerationLaunchResult(false, "The queued item was not found, was cancelled, or the animation workflow could not be queued.", existingItemId, string.Empty, Array.Empty<string>());
		return new AiAssetGenerationLaunchResult(true, string.Empty, itemId, itemId, [trimmedSubject]);
	}

	public EditorOperationResult FinalizeAiAsset(
		string versionId = "",
		string assetName = "",
		string sessionId = "")
	{
		AssetWorkflowItem? item = ResolveQueueItem(sessionId, string.Empty, out string queueItemError);
		if (item == null) return EditorOperationResult.Failed(queueItemError);
		string workspacePath = ResolveAiWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath)) return EditorOperationResult.Failed("No map workspace is open.");
		bool queued = AssetFinalizeService.QueueWorkflowFinalization(
			item.ItemId,
			versionId ?? string.Empty,
			workspacePath,
			assetName ?? string.Empty,
			WorkflowJobPriority.Foreground,
			null,
			out string queueError);
		return queued ? EditorOperationResult.Succeeded() : EditorOperationResult.Failed(queueError);
	}

	public EditorOperationResult GenerateAiAssetMesh(string referenceVersionId = "", string sessionId = "")
	{
		AssetWorkflowItem? item = ResolveQueueItem(sessionId, AssetWorkflowService.Reference3DWorkflowKind, out string queueItemError);
		if (item == null) return EditorOperationResult.Failed(queueItemError);

		string resolvedVersionId = referenceVersionId?.Trim() ?? string.Empty;
		if (resolvedVersionId.Length == 0)
		{
			resolvedVersionId = item.Versions
				.LastOrDefault(version => version.Stage == AssetWorkflowService.ReferenceImageStage && File.Exists(version.OutputPath))
				?.VersionId ?? string.Empty;
		}

		if (resolvedVersionId.Length == 0) return EditorOperationResult.Failed("No reference image is available in the queued item. Run GenerateAiAssetImages first.");
		bool queued = AssetWorkflowService.AppendReference3DMeshStages(item.ItemId, resolvedVersionId);
		return queued
			? EditorOperationResult.Succeeded()
			: EditorOperationResult.Failed("The selected reference image version was not found or its file is missing.");
	}

	public EditorOperationResult FinalizeAiAssetMesh(
		string texturedVersionId = "",
		string assetName = "",
		string assetKind = "",
		string maskColor = "#FF00FF",
		bool autoRig = true,
		bool applyPlayerColor = true,
		string sessionId = "",
		string rigMode = "")
	{
		AssetWorkflowItem? item = ResolveQueueItem(sessionId, AssetWorkflowService.Reference3DWorkflowKind, out string queueItemError);
		if (item == null) return EditorOperationResult.Failed(queueItemError);
		if (!TryNormalizeAiAssetRigMode(rigMode, out string normalizedRigMode, out string rigModeError))
			return EditorOperationResult.Failed(rigModeError);

		ReferenceAssetKind? requestedKind = null;
		if (!string.IsNullOrWhiteSpace(assetKind))
		{
			if (!Enum.TryParse(assetKind, true, out ReferenceAssetKind parsedKind))
			{
				return EditorOperationResult.Failed($"Unknown asset kind '{assetKind}'. Allowed: Prop, Character, Building, Weapon, Projectile.");
			}
			requestedKind = parsedKind;
		}

		string? effectiveRigMode = null;
		if (normalizedRigMode.Length > 0)
		{
			effectiveRigMode = normalizedRigMode;
		}
		else if (autoRig && item.Options.TryGetValue("RigMode", out string? storedRigMode))
		{
			TryNormalizeAiAssetRigMode(storedRigMode, out string normalizedStoredRigMode, out _);
			if (normalizedStoredRigMode.Length > 0) effectiveRigMode = normalizedStoredRigMode;
		}

		string workspacePath = ResolveAiWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath)) return EditorOperationResult.Failed("No map workspace is open.");
		bool queued = AssetFinalizeService.QueueFinalization(
			item.ItemId,
			texturedVersionId ?? string.Empty,
			workspacePath,
			assetName ?? string.Empty,
			requestedKind,
			autoRig,
			applyPlayerColor,
			maskColor,
			WorkflowJobPriority.Foreground,
			out string queueError,
			onImported: null,
			rigMode: effectiveRigMode);
		return queued ? EditorOperationResult.Succeeded() : EditorOperationResult.Failed(queueError);
	}

	public AiAssetGenerationStatus GetAiAssetGenerationStatus(string sessionId = "", string workflowKind = "")
	{
		AssetWorkflowItem? item;
		if (string.IsNullOrWhiteSpace(sessionId))
		{
			string lookupKind = string.IsNullOrWhiteSpace(workflowKind) ? AssetWorkflowService.Reference3DWorkflowKind : workflowKind.Trim();
			item = AssetWorkflowQueueStore.ListItems().LastOrDefault(candidate => string.Equals(candidate.WorkflowKind, lookupKind, StringComparison.Ordinal));
			if (item == null) return CreateStatusFailure(string.Empty, "NotFound", "No queued item exists yet.");
		}
		else
		{
			item = AssetWorkflowQueueStore.GetItem(sessionId.Trim());
			if (item == null) return CreateStatusFailure(sessionId, "NotFound", $"Queued item '{sessionId}' was not found.");
		}

		AiAssetGenerationJobInfo[] jobs = item.Steps
			.Select(step => new AiAssetGenerationJobInfo(
				step.StepId,
				step.DisplayName,
				step.Stage,
				ToWorkflowJobState(step.State).ToString(),
				step.Error ?? string.Empty,
				step.StatusText ?? string.Empty))
			.ToArray();
		AiAssetGenerationVersionInfo[] referenceImages = item.Versions
			.Where(version => version.Stage == AssetWorkflowService.ReferenceImageStage)
			.Select(ToVersionInfo)
			.ToArray();
		AiAssetGenerationVersionInfo[] texturedModels = item.Versions
			.Where(version => version.Stage == AssetWorkflowService.TexturedMeshStage)
			.Select(ToVersionInfo)
			.ToArray();
		AiAssetGenerationVersionInfo[] finalizedAssets = item.Versions
			.Where(version => version.Stage == AssetWorkflowService.FinalizeStage)
			.Select(ToVersionInfo)
			.ToArray();
		AiAssetGenerationVersionInfo[] generatedOutputs;
		if (AssetWorkflowDefinitions.TryGet(item.WorkflowKind, out AssetWorkflowDescriptor descriptor))
		{
			string outputStage = descriptor.OutputKind == AssetWorkflowOutputKind.Reference3D
				? AssetWorkflowService.TexturedMeshStage
				: descriptor.OutputStage;
			generatedOutputs = item.Versions
				.Where(version => string.Equals(version.Stage, outputStage, StringComparison.Ordinal))
				.Select(ToVersionInfo)
				.ToArray();
		}
		else
		{
			generatedOutputs = Array.Empty<AiAssetGenerationVersionInfo>();
		}

		bool active = item.Steps.Any(step => step.State is AssetWorkflowStepState.Pending or AssetWorkflowStepState.Queued or AssetWorkflowStepState.Running);
		string[] failedErrors = jobs
			.Where(job => job.State == nameof(WorkflowJobState.Failed))
			.Select(job => string.IsNullOrWhiteSpace(job.Error) ? job.Title : $"{job.Title}: {job.Error}")
			.ToArray();
		string state = item.IsCancelled
			? nameof(WorkflowJobState.Cancelled)
			: active
				? nameof(WorkflowJobState.Running)
				: failedErrors.Length > 0
					? nameof(WorkflowJobState.Failed)
					: jobs.Any(job => job.State == nameof(WorkflowJobState.Succeeded))
						? nameof(WorkflowJobState.Succeeded)
						: "Idle";
		string error = failedErrors.Length > 0 ? string.Join("; ", failedErrors) : string.Empty;

		return new AiAssetGenerationStatus(
			item.ItemId,
			state,
			error,
			jobs,
			referenceImages,
			texturedModels,
			finalizedAssets.Where(version => string.Equals(item.WorkflowKind, AssetWorkflowService.Reference3DWorkflowKind, StringComparison.Ordinal)).ToArray(),
			item.WorkflowKind,
			generatedOutputs,
			finalizedAssets);
	}

	private static WorkflowJobState ToWorkflowJobState(AssetWorkflowStepState state)
	{
		return state switch
		{
			AssetWorkflowStepState.Pending or AssetWorkflowStepState.Queued => WorkflowJobState.Queued,
			AssetWorkflowStepState.Running => WorkflowJobState.Running,
			AssetWorkflowStepState.Succeeded => WorkflowJobState.Succeeded,
			AssetWorkflowStepState.Failed => WorkflowJobState.Failed,
			AssetWorkflowStepState.Cancelled => WorkflowJobState.Cancelled,
			_ => WorkflowJobState.Queued
		};
	}

	private static bool TryNormalizeAiAssetRigMode(string? rigMode, out string normalizedRigMode, out string error)
	{
		normalizedRigMode = string.Empty;
		error = string.Empty;
		if (string.IsNullOrWhiteSpace(rigMode)) return true;
		string trimmedRigMode = rigMode.Trim();
		string? matchedRigMode = ValidAiAssetRigModes.FirstOrDefault(mode => string.Equals(mode, trimmedRigMode, StringComparison.OrdinalIgnoreCase));
		if (matchedRigMode == null)
		{
			error = $"Unknown rig mode '{rigMode}'. Allowed: None, Humanoid, Generic.";
			return false;
		}
		normalizedRigMode = matchedRigMode;
		return true;
	}

	private static string ResolveAiAnimationReferenceMeshPath(string? referenceMeshPath, string workspacePath)
	{
		string trimmedPath = referenceMeshPath?.Trim() ?? string.Empty;
		if (trimmedPath.Length == 0) return string.Empty;
		if (Path.IsPathRooted(trimmedPath))
		{
			return File.Exists(trimmedPath) ? Path.GetFullPath(trimmedPath) : string.Empty;
		}
		string workspaceCandidate = Path.GetFullPath(Path.Combine(workspacePath, trimmedPath));
		if (File.Exists(workspaceCandidate)) return workspaceCandidate;
		string assetsCandidate = Path.GetFullPath(Path.Combine(workspacePath, "Assets", trimmedPath));
		return File.Exists(assetsCandidate) ? assetsCandidate : string.Empty;
	}

	private string ResolveAiWorkspacePath()
	{
		return string.IsNullOrEmpty(_editingDirectory) ? GetWorkspacePath() : _editingDirectory;
	}

	private static AiAssetGenerationStatus CreateStatusFailure(string sessionId, string state, string error)
	{
		return new AiAssetGenerationStatus(
			sessionId,
			state,
			error,
			Array.Empty<AiAssetGenerationJobInfo>(),
			Array.Empty<AiAssetGenerationVersionInfo>(),
			Array.Empty<AiAssetGenerationVersionInfo>(),
			Array.Empty<AiAssetGenerationVersionInfo>(),
			string.Empty,
			Array.Empty<AiAssetGenerationVersionInfo>(),
			Array.Empty<AiAssetGenerationVersionInfo>());
	}

	private static bool TryResolvePromptOptionValues(
		string groupKey,
		string[]? requestedValues,
		IReadOnlyList<string>? fallbackValues,
		out List<string> resolvedValues,
		out string error)
	{
		resolvedValues = new List<string>();
		error = string.Empty;
		PromptOptionGroup? group = ReferencePromptBuilder.Groups.FirstOrDefault(candidate => candidate.Key == groupKey);
		if (group == null)
		{
			error = $"Prompt option group '{groupKey}' does not exist.";
			return false;
		}

		IReadOnlyList<string> requested = requestedValues ?? fallbackValues ?? Array.Empty<string>();

		foreach (string requestedValue in requested)
		{
			if (string.IsNullOrWhiteSpace(requestedValue)) continue;
			PromptOption? option = group.Options.FirstOrDefault(candidate => string.Equals(candidate.Value, requestedValue.Trim(), StringComparison.OrdinalIgnoreCase));
			if (option == null)
			{
				error = $"Unknown {groupKey} option '{requestedValue}'. Allowed: {string.Join(", ", group.Options.Select(candidate => candidate.Value))}.";
				return false;
			}
			if (!resolvedValues.Contains(option.Value)) resolvedValues.Add(option.Value);
		}

		return true;
	}

	private static AssetWorkflowItem? ResolveQueueItem(string sessionId, string workflowKind, out string error)
	{
		error = string.Empty;
		if (!string.IsNullOrWhiteSpace(sessionId))
		{
			string trimmedItemId = sessionId.Trim();
			AssetWorkflowItem? item = AssetWorkflowQueueStore.GetItem(trimmedItemId);
			if (item == null)
			{
				error = $"Queued item '{trimmedItemId}' was not found.";
				return null;
			}
			if (!string.IsNullOrWhiteSpace(workflowKind) && !string.Equals(item.WorkflowKind, workflowKind.Trim(), StringComparison.Ordinal))
			{
				error = $"Queued item '{trimmedItemId}' belongs to workflow '{item.WorkflowKind}', not '{workflowKind}'.";
				return null;
			}
			return item;
		}

		IReadOnlyList<AssetWorkflowItem> items = AssetWorkflowQueueStore.ListItems();
		if (!string.IsNullOrWhiteSpace(workflowKind))
		{
			string resolvedKind = workflowKind.Trim();
			AssetWorkflowItem? matchingItem = items.LastOrDefault(candidate => string.Equals(candidate.WorkflowKind, resolvedKind, StringComparison.Ordinal));
			if (matchingItem == null) error = "No queued item exists for that workflow yet.";
			return matchingItem;
		}

		AssetWorkflowItem? latestItem = items.LastOrDefault();
		if (latestItem == null) error = "No queued item exists yet.";
		return latestItem;
	}

	private static AiAssetGenerationVersionInfo ToVersionInfo(WorkflowVersion version) =>
		new(
			version.VersionId,
			version.Stage,
			version.ParentVersionId ?? string.Empty,
			version.OutputPath,
			version.Prompt ?? string.Empty,
			version.Tags ?? string.Empty,
			version.CreatedUtc,
			version.Metadata.TryGetValue("RigMode", out string? rigMode) ? rigMode : string.Empty);

	private static string BuildUniqueNoiseBaseName(string wsPath)
	{
		var assetsObj = MapAssetHelper.LoadAssets(wsPath);
		var noiseObj = assetsObj.GetCategory("Noise");
		int counter = 1;
		while (true)
		{
			string candidate = $"procedural_noise_{counter}";
			string candidateFileName = $"{candidate}.rtex";
			string candidatePath = Path.Combine(wsPath, "Assets", "noise", candidateFileName);
			if (!File.Exists(candidatePath) && (noiseObj == null || !noiseObj.ContainsKey(candidateFileName))) return candidate;
			counter++;
		}
	}

	private static string NormalizeHexColor(string color)
	{
		string trimmed = color?.Trim() ?? string.Empty;
		if (trimmed.Length == 0) return "#000000";
		return trimmed.StartsWith('#') ? trimmed : $"#{trimmed}";
	}
}
