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
		string sessionId = "")
	{
		if (!Enum.TryParse(assetKind, true, out ReferenceAssetKind kind))
		{
			return new AiAssetGenerationLaunchResult(false, $"Unknown asset kind '{assetKind}'. Allowed: Prop, Character.", sessionId ?? string.Empty, string.Empty, Array.Empty<string>());
		}

		if (!TryResolvePromptOptionValues("style", styleValues, out List<string> resolvedStyles, out string styleError))
			return new AiAssetGenerationLaunchResult(false, styleError, sessionId ?? string.Empty, string.Empty, Array.Empty<string>());

		var selections = new Dictionary<string, IReadOnlyList<string>>
		{
			["style"] = resolvedStyles
		};
		List<string> prompts = ReferencePromptBuilder.Expand(kind, subject, selections, randomizeOrder: true)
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
			List<string> finalPrompts = enhancedPrompts != null && enhancedPrompts.Count > 0
				? enhancedPrompts.Select(prompt => prompt.Trim()).Where(prompt => prompt.Length > 0).ToList()
				: fallbackPrompts;
			if (finalPrompts.Count > 0)
			{
				AssetWorkflowService.QueueReferenceImageBatch(resolvedSessionId, finalPrompts, WorkflowJobPriority.Foreground, 1024, 1024);
			}
		});

		return new AiAssetGenerationLaunchResult(true, string.Empty, resolvedSessionId, jobId, prompts.ToArray());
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

	public AiAssetGenerationStatus GetAiAssetGenerationStatus(string sessionId = "")
	{
		AssetWorkflowSession? session;
		if (string.IsNullOrWhiteSpace(sessionId))
		{
			session = AssetWorkflowSessionStore.List(AssetWorkflowService.Reference3DWorkflowKind).FirstOrDefault();
			if (session == null) return new AiAssetGenerationStatus(string.Empty, "NotFound", "No generation session exists yet.", Array.Empty<AiAssetGenerationJobInfo>(), Array.Empty<AiAssetGenerationVersionInfo>(), Array.Empty<AiAssetGenerationVersionInfo>());
		}
		else
		{
			session = AssetWorkflowSessionStore.Load(sessionId.Trim());
			if (session == null) return new AiAssetGenerationStatus(sessionId, "NotFound", $"Generation session '{sessionId}' was not found.", Array.Empty<AiAssetGenerationJobInfo>(), Array.Empty<AiAssetGenerationVersionInfo>(), Array.Empty<AiAssetGenerationVersionInfo>());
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

		return new AiAssetGenerationStatus(session.SessionId, state, error, jobs, referenceImages, texturedModels);
	}

	private static bool TryResolvePromptOptionValues(
		string groupKey,
		string[]? requestedValues,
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

		string[] requested = requestedValues ?? GameSettings.ReferenceStyleSelections.ToArray();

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
		error = string.Empty;
		if (string.IsNullOrWhiteSpace(sessionId))
		{
			session = AssetWorkflowService.StartOrResume(AssetWorkflowService.Reference3DWorkflowKind);
			return session.SessionId;
		}

		string trimmedSessionId = sessionId.Trim();
		session = AssetWorkflowSessionStore.Load(trimmedSessionId);
		if (session == null)
		{
			error = $"Generation session '{trimmedSessionId}' was not found.";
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
