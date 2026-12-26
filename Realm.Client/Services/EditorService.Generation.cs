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
using Realm.Shared.Generation.Workflows;
using Realm.Shared.Metadata;

namespace Realm.Client.Services;

public partial class EditorService
{
	private static readonly string[] ValidNoiseTypes = ["Perlin", "Simplex", "SimplexSmooth", "Cellular", "ValueCubic", "Value"];
	private static readonly string[] ValidFractalTypes = ["Fbm", "Ridged", "PingPong", "None"];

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
		bool teamColorMask = true)
	{
		if (!Enum.TryParse(assetKind, true, out ReferenceAssetKind kind))
		{
			return new AiAssetGenerationLaunchResult(false, $"Unknown asset kind '{assetKind}'. Allowed: Prop, Character, Building, Weapon, Projectile.", sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
		}

		if (!TryResolvePromptOptionValues("style", styleValues, GameSettings.ReferenceStyleSelections, out List<string> resolvedStyles, out string styleError))
			return new AiAssetGenerationLaunchResult(false, styleError, sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
		if (!TryResolvePromptOptionValues("gender", genderValues, null, out List<string> resolvedGenders, out string genderError))
			return new AiAssetGenerationLaunchResult(false, genderError, sessionId ?? string.Empty, string.Empty, Array.Empty<string>());

		var selections = new Dictionary<string, IReadOnlyList<string>>
		{
			["style"] = resolvedStyles,
			["gender"] = resolvedGenders
		};
		List<string> prompts = ReferencePromptBuilder.Expand(kind, subject, selections, randomizeOrder: true, teamColorMask: teamColorMask)
			.Select(prompt => prompt.Trim())
			.Where(prompt => prompt.Length > 0)
			.ToList();
		if (prompts.Count == 0)
			return new AiAssetGenerationLaunchResult(false, "No prompts were produced from the selected options.", sessionId ?? string.Empty, string.Empty, Array.Empty<string>());

		string resolvedSessionId = ResolveWorkflowSession(sessionId, out AssetWorkflowSession? session, out string sessionError);
		if (session == null)
			return new AiAssetGenerationLaunchResult(false, sessionError, sessionId ?? string.Empty, string.Empty, prompts.ToArray());

		List<string> fallbackPrompts = prompts;
		AssetWorkflowQueue.SetPaused(false);
		string jobId = AssetWorkflowService.QueuePromptEnhancement(resolvedSessionId, fallbackPrompts, WorkflowJobPriority.Foreground, enhancedPrompts =>
		{
			if (AssetWorkflowSessionStore.IsDeleted(resolvedSessionId) || AssetWorkflowSessionStore.Load(resolvedSessionId) == null) return;
			List<string> finalPrompts = enhancedPrompts != null && enhancedPrompts.Count > 0
				? enhancedPrompts.Select(prompt => prompt.Trim()).Where(prompt => prompt.Length > 0).ToList()
				: fallbackPrompts;
			if (finalPrompts.Count > 0)
			{
				AssetWorkflowService.QueueReferenceImageBatch(resolvedSessionId, finalPrompts, WorkflowJobPriority.Foreground, 1024, 1024, kind.ToString());
			}
		}, kind);

		return new AiAssetGenerationLaunchResult(true, string.Empty, resolvedSessionId, jobId, prompts.ToArray());
	}

	public AiAssetGenerationLaunchResult GenerateAiAsset(
		string workflowKind,
		string subject,
		string variant = "",
		string sessionId = "")
	{
		if (!AssetWorkflowDefinitions.TryGet(workflowKind, out AssetWorkflowDescriptor descriptor))
		{
			return new AiAssetGenerationLaunchResult(false, $"Unknown workflow kind '{workflowKind}'.", sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
		}
		if (descriptor.OutputKind == AssetWorkflowOutputKind.Reference3D)
		{
			return new AiAssetGenerationLaunchResult(false, "Use GenerateAiAssetImages and GenerateAiAssetMesh for the 3D mesh workflow.", sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
		}
		if (string.IsNullOrWhiteSpace(subject))
		{
			return new AiAssetGenerationLaunchResult(false, "Subject is empty.", sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
		}

		string resolvedSessionId = ResolveWorkflowSession(sessionId, workflowKind, out AssetWorkflowSession? session, out string sessionError);
		if (session == null)
		{
			return new AiAssetGenerationLaunchResult(false, sessionError, resolvedSessionId, string.Empty, Array.Empty<string>());
		}
		string normalizedVariant = AssetWorkflowDefinitions.NormalizeVariant(descriptor, variant);
		AssetWorkflowQueue.SetPaused(false);
		string jobId = AssetWorkflowService.QueueWorkflowGeneration(
			resolvedSessionId,
			workflowKind,
			subject,
			normalizedVariant,
			WorkflowJobPriority.Foreground);
		if (string.IsNullOrEmpty(jobId))
		{
			return new AiAssetGenerationLaunchResult(false, "The generation session was deleted or the workflow could not be queued.", resolvedSessionId, string.Empty, Array.Empty<string>());
		}
		return new AiAssetGenerationLaunchResult(true, string.Empty, resolvedSessionId, jobId, [subject.Trim()]);
	}

	public AiAssetGenerationLaunchResult GenerateAiAssetDecals(string subject, string sessionId = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Decals, subject, string.Empty, sessionId);

	public AiAssetGenerationLaunchResult GenerateAiAssetTilesheets(string subject, string sessionId = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Tilesheets, subject, string.Empty, sessionId);

	public AiAssetGenerationLaunchResult GenerateAiAssetIcons(string subject, string sessionId = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Icons, subject, string.Empty, sessionId);

	public AiAssetGenerationLaunchResult GenerateAiAssetSoundEffects(string subject, string sessionId = "") =>
		GenerateAiAsset(AssetWorkflowKinds.SoundEffects, subject, string.Empty, sessionId);

	public AiAssetGenerationLaunchResult GenerateAiAssetMusic(string subject, string sessionId = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Music, subject, string.Empty, sessionId);

	public AiAssetGenerationLaunchResult GenerateAiAssetVoiceLines(string subject, string sessionId = "") =>
		GenerateAiAsset(AssetWorkflowKinds.VoiceLines, subject, string.Empty, sessionId);

	public AiAssetGenerationLaunchResult GenerateAiAssetSpellSpritesheets(string subject, string sessionId = "") =>
		GenerateAiAsset(AssetWorkflowKinds.SpellSpritesheets, subject, string.Empty, sessionId);

	public AiAssetGenerationLaunchResult GenerateAiAssetSkyboxes(string subject, string sessionId = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Skyboxes, subject, string.Empty, sessionId);

	public AiAssetGenerationLaunchResult GenerateAiAssetRibbons(string subject, string sessionId = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Ribbons, subject, string.Empty, sessionId);

	public AiAssetGenerationLaunchResult GenerateAiAssetVfx(string subject, string variant = AssetWorkflowDefinitions.RadialVariant, string sessionId = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Vfx, subject, variant, sessionId);

	public AiAssetGenerationLaunchResult GenerateAiAssetVfxRadial(string subject, string sessionId = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Vfx, subject, AssetWorkflowDefinitions.RadialVariant, sessionId);

	public AiAssetGenerationLaunchResult GenerateAiAssetVfxVertical(string subject, string sessionId = "") =>
		GenerateAiAsset(AssetWorkflowKinds.Vfx, subject, AssetWorkflowDefinitions.VerticalVariant, sessionId);

	public EditorOperationResult FinalizeAiAsset(
		string versionId = "",
		string assetName = "",
		string sessionId = "")
	{
		string resolvedSessionId = ResolveWorkflowSession(sessionId, string.Empty, out AssetWorkflowSession? session, out string sessionError);
		if (session == null) return EditorOperationResult.Failed(sessionError);
		string workspacePath = string.IsNullOrEmpty(_editingDirectory) ? GetWorkspacePath() : _editingDirectory;
		if (string.IsNullOrWhiteSpace(workspacePath)) return EditorOperationResult.Failed("No map workspace is open.");
		AssetWorkflowQueue.SetPaused(false);
		bool queued = AssetFinalizeService.QueueWorkflowFinalization(
			resolvedSessionId,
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
		string resolvedSessionId = ResolveWorkflowSession(sessionId, out AssetWorkflowSession? session, out string sessionError);
		if (session == null) return EditorOperationResult.Failed(sessionError);

		string resolvedVersionId = referenceVersionId?.Trim() ?? string.Empty;
		if (resolvedVersionId.Length == 0)
		{
			resolvedVersionId = session.Versions
				.LastOrDefault(version => version.Stage == AssetWorkflowService.ReferenceImageStage && File.Exists(version.OutputPath))
				?.VersionId ?? string.Empty;
		}

		if (resolvedVersionId.Length == 0) return EditorOperationResult.Failed("No reference image is available in the session. Run GenerateAiAssetImages first.");
		AssetWorkflowQueue.SetPaused(false);
		bool queued = AssetWorkflowService.QueueMeshPipeline(resolvedSessionId, resolvedVersionId, WorkflowJobPriority.Foreground);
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
		string sessionId = "")
	{
		string resolvedSessionId = ResolveWorkflowSession(sessionId, out AssetWorkflowSession? session, out string sessionError);
		if (session == null) return EditorOperationResult.Failed(sessionError);

		ReferenceAssetKind? requestedKind = null;
		if (!string.IsNullOrWhiteSpace(assetKind))
		{
			if (!Enum.TryParse(assetKind, true, out ReferenceAssetKind parsedKind))
			{
				return EditorOperationResult.Failed($"Unknown asset kind '{assetKind}'. Allowed: Prop, Character, Building, Weapon, Projectile.");
			}
			requestedKind = parsedKind;
		}

		string workspacePath = string.IsNullOrEmpty(_editingDirectory) ? GetWorkspacePath() : _editingDirectory;
		if (string.IsNullOrWhiteSpace(workspacePath)) return EditorOperationResult.Failed("No map workspace is open.");
		AssetWorkflowQueue.SetPaused(false);
		bool queued = AssetFinalizeService.QueueFinalization(
			resolvedSessionId,
			texturedVersionId ?? string.Empty,
			workspacePath,
			assetName ?? string.Empty,
			requestedKind,
			autoRig,
			applyPlayerColor,
			maskColor,
			WorkflowJobPriority.Foreground,
			out string queueError);
		return queued ? EditorOperationResult.Succeeded() : EditorOperationResult.Failed(queueError);
	}

	public AiAssetGenerationStatus GetAiAssetGenerationStatus(string sessionId = "", string workflowKind = "")
	{
		AssetWorkflowSession? session;
		if (string.IsNullOrWhiteSpace(sessionId))
		{
			string lookupKind = string.IsNullOrWhiteSpace(workflowKind) ? AssetWorkflowService.Reference3DWorkflowKind : workflowKind.Trim();
			session = AssetWorkflowSessionStore.List(lookupKind).FirstOrDefault();
			if (session == null) return CreateStatusFailure(string.Empty, "NotFound", "No generation session exists yet.");
		}
		else
		{
			session = AssetWorkflowSessionStore.Load(sessionId.Trim());
			if (session == null) return CreateStatusFailure(sessionId, "NotFound", $"Generation session '{sessionId}' was not found.");
		}

		AiAssetGenerationJobInfo[] jobs = AssetWorkflowQueue.GetJobs(session.SessionId)
			.Select(job => new AiAssetGenerationJobInfo(job.JobId, job.Title, job.Stage, job.State.ToString(), job.Error ?? string.Empty, job.StatusText ?? string.Empty))
			.ToArray();
		AiAssetGenerationVersionInfo[] referenceImages = session.Versions
			.Where(version => version.Stage == AssetWorkflowService.ReferenceImageStage)
			.Select(ToVersionInfo)
			.ToArray();
		AiAssetGenerationVersionInfo[] texturedModels = session.Versions
			.Where(version => version.Stage == AssetWorkflowService.TexturedMeshStage)
			.Select(ToVersionInfo)
			.ToArray();
		AiAssetGenerationVersionInfo[] finalizedAssets = session.Versions
			.Where(version => version.Stage == AssetWorkflowService.FinalizeStage)
			.Select(ToVersionInfo)
			.ToArray();
		AiAssetGenerationVersionInfo[] generatedOutputs;
		if (AssetWorkflowDefinitions.TryGet(session.WorkflowKind, out AssetWorkflowDescriptor descriptor))
		{
			string outputStage = descriptor.OutputKind == AssetWorkflowOutputKind.Reference3D
				? AssetWorkflowService.TexturedMeshStage
				: descriptor.OutputStage;
			generatedOutputs = session.Versions
				.Where(version => string.Equals(version.Stage, outputStage, StringComparison.Ordinal))
				.Select(ToVersionInfo)
				.ToArray();
		}
		else
		{
			generatedOutputs = Array.Empty<AiAssetGenerationVersionInfo>();
		}

		bool active = jobs.Any(job => job.State == nameof(WorkflowJobState.Queued) || job.State == nameof(WorkflowJobState.Running));
		string[] failedErrors = jobs
			.Where(job => job.State == nameof(WorkflowJobState.Failed))
			.Select(job => string.IsNullOrWhiteSpace(job.Error) ? job.Title : $"{job.Title}: {job.Error}")
			.ToArray();
		string state = active
			? nameof(WorkflowJobState.Running)
			: failedErrors.Length > 0
				? nameof(WorkflowJobState.Failed)
				: jobs.Any(job => job.State == nameof(WorkflowJobState.Succeeded))
					? nameof(WorkflowJobState.Succeeded)
					: "Idle";
		string error = failedErrors.Length > 0 ? string.Join("; ", failedErrors) : string.Empty;

		return new AiAssetGenerationStatus(
			session.SessionId,
			state,
			error,
			jobs,
			referenceImages,
			texturedModels,
			finalizedAssets.Where(version => string.Equals(session.WorkflowKind, AssetWorkflowService.Reference3DWorkflowKind, StringComparison.Ordinal)).ToArray(),
			session.WorkflowKind,
			generatedOutputs,
			finalizedAssets);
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

	private static string ResolveWorkflowSession(string sessionId, out AssetWorkflowSession? session, out string error)
	{
		return ResolveWorkflowSession(sessionId, AssetWorkflowService.Reference3DWorkflowKind, out session, out error);
	}

	private static string ResolveWorkflowSession(string sessionId, string workflowKind, out AssetWorkflowSession? session, out string error)
	{
		error = string.Empty;
		if (string.IsNullOrWhiteSpace(sessionId))
		{
			string resolvedKind = string.IsNullOrWhiteSpace(workflowKind) ? AssetWorkflowService.Reference3DWorkflowKind : workflowKind.Trim();
			session = AssetWorkflowService.StartOrResume(resolvedKind);
			return session.SessionId;
		}

		string trimmedSessionId = sessionId.Trim();
		session = AssetWorkflowSessionStore.Load(trimmedSessionId);
		if (session == null)
		{
			error = $"Generation session '{trimmedSessionId}' was not found.";
			return trimmedSessionId;
		}
		if (!string.IsNullOrWhiteSpace(workflowKind) && !string.Equals(session.WorkflowKind, workflowKind.Trim(), StringComparison.Ordinal))
		{
			error = $"Generation session '{trimmedSessionId}' belongs to workflow '{session.WorkflowKind}', not '{workflowKind}'.";
			session = null;
			return trimmedSessionId;
		}

		return trimmedSessionId;
	}

	private static AiAssetGenerationVersionInfo ToVersionInfo(WorkflowVersion version) =>
		new(
			version.VersionId,
			version.Stage,
			version.ParentVersionId ?? string.Empty,
			version.OutputPath,
			version.Prompt ?? string.Empty,
			version.Tags ?? string.Empty,
			version.CreatedUtc);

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
