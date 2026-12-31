using Realm.Shared.Animation;

namespace Realm.Shared.Generation.Workflows;

public record WorkflowEstimateStep(string Stage, string ModelKey, int VramMegabytes, double Teraflops);

public static class AssetWorkflowEstimates
{
	private const double PenaltyCurveExponent = 12.580069;
	private const double PenaltyCurveScale = 103.424496;
	private const int ReferenceImageWidth = 1024;
	private const int ReferenceImageHeight = 1024;

	private const double PromptEnhanceTeraflops = 1170.5;
	private const double PromptTranslateTeraflops = 1170.5;
	private const double RemoveTextTeraflops = 2624.9;
	private const double SeamlessTeraflops = 6534.1;
	private const double ReposeTeraflops = 2624.9;
	private const int ImageEditVramMegabytes = 7319;
	private const int SeamlessVramMegabytes = 6582;
	private const double PhotorealReferenceTeraflops = 1542.3;
	private const int PhotorealReferenceVramMegabytes = 6614;
	private const double RemoveBackgroundTeraflops = 680.7;
	private const double MeshGenerationTeraflops = 7909.7;
	private const double MeshDecimationTeraflops = 4546.4;
	private const double PbrEstimationTeraflops = 6493.1;
	private const double PaintTextureTeraflops = 16786.5;
	private const double SoundEffectTeraflops = 1710.5;
	private const double MusicTeraflops = 1801.0;
	private const double VoiceTeraflops = 5998.2;
	private const double RiggingTeraflops = 18361.4;
	private const double GenericRiggingTeraflops = 33826.6;
	private const double AnimationGenerationTeraflops = 72504.8;
	private const double Finalize3DTeraflops = 108.6;
	private const double FinalizeGenericTeraflops = 188.3;
	private const double FinalizePbrTextureTeraflops = 1471.3;
	private const double FinalizeAnimationTeraflops = 38.9;

	private static readonly ImageResolutionEstimate[] ImageResolutionEstimates =
	[
		new(256, 256, 6438, 5058.8),
		new(512, 512, 6356, 1871.3),
		new(1024, 1024, 7062, 1667.8),
		new(2048, 1024, 7702, 2622.3),
		new(2048, 2048, 9078, 4910.6)
	];

	private readonly record struct ImageResolutionEstimate(int Width, int Height, int VramMegabytes, double Teraflops);

	public static IReadOnlyList<WorkflowEstimateStep> GetSteps(string workflowKind, bool sourceImageMode = false, RealmAnimationRigKind? rigKind = null)
	{
		if (string.Equals(workflowKind, AssetWorkflowKinds.Reference3D, StringComparison.Ordinal))
		{
			return BuildReference3DSteps(sourceImageMode, rigKind);
		}
		return BuildGenericSteps(workflowKind);
	}

	public static IReadOnlyList<WorkflowEstimateStep> GetStepsForItem(AssetWorkflowItem item)
	{
		if (!string.Equals(item.WorkflowKind, AssetWorkflowKinds.Reference3D, StringComparison.Ordinal))
		{
			return GetSteps(item.WorkflowKind);
		}

		bool sourceImageMode = item.Options.TryGetValue("InputMode", out string? inputMode)
			&& string.Equals(inputMode, "source", StringComparison.Ordinal);
		RealmAnimationRigKind? rigKind = ResolveItemRigKind(item);
		return GetSteps(item.WorkflowKind, sourceImageMode, rigKind);
	}

	private static RealmAnimationRigKind? ResolveItemRigKind(AssetWorkflowItem item)
	{
		if (!item.Options.TryGetValue("RigMode", out string? rigMode) || string.IsNullOrWhiteSpace(rigMode)) return null;
		if (string.Equals(rigMode, "Humanoid", StringComparison.OrdinalIgnoreCase)) return RealmAnimationRigKind.Humanoid;
		if (string.Equals(rigMode, "Generic", StringComparison.OrdinalIgnoreCase)) return RealmAnimationRigKind.Generic;
		return null;
	}

	public static int GetMaximumVramMegabytes(IReadOnlyList<WorkflowEstimateStep> steps)
	{
		int maximumMegabytes = 0;
		foreach (WorkflowEstimateStep step in steps)
		{
			if (step.VramMegabytes > maximumMegabytes) maximumMegabytes = step.VramMegabytes;
		}
		return maximumMegabytes;
	}

	public static double GetPenaltyMultiplier(int stepVramMegabytes, int gpuVramMegabytes)
	{
		if (stepVramMegabytes <= 0 || gpuVramMegabytes <= 0 || gpuVramMegabytes >= stepVramMegabytes) return 1.0;
		double deficit = (double)(stepVramMegabytes - gpuVramMegabytes) / stepVramMegabytes;
		return Math.Exp(PenaltyCurveScale * Math.Pow(deficit, PenaltyCurveExponent));
	}

	public static double EstimateStepSeconds(WorkflowEstimateStep step, double benchmarkTeraflops, int gpuVramMegabytes)
	{
		if (benchmarkTeraflops <= 0.0 || step.Teraflops <= 0.0) return 0.0;
		double penalty = GetPenaltyMultiplier(step.VramMegabytes, gpuVramMegabytes);
		return step.Teraflops / benchmarkTeraflops * penalty;
	}

	public static double? EstimateSessionMinutes(string workflowKind, IReadOnlyList<WorkflowEstimateStep> steps, double benchmarkTeraflops, int gpuVramMegabytes)
	{
		if (steps.Count == 0) return null;
		double totalSeconds = 0.0;
		foreach (WorkflowEstimateStep step in steps)
		{
			string stepKey = AssetWorkflowStepTimings.BuildStepKey(workflowKind, step.Stage, step.ModelKey);
			if (AssetWorkflowStepTimings.TryGetAverageSeconds(stepKey, out double averageSeconds))
			{
				totalSeconds += averageSeconds;
				continue;
			}
			if (step.Teraflops <= 0.0) continue;
			if (benchmarkTeraflops <= 0.0) return null;
			totalSeconds += EstimateStepSeconds(step, benchmarkTeraflops, gpuVramMegabytes);
		}
		return totalSeconds / 60.0;
	}

	public static double EstimateSessionStepSeconds(string workflowKind, AssetWorkflowStep step, IReadOnlyList<WorkflowEstimateStep> defaultSteps, double benchmarkTeraflops, int gpuVramMegabytes)
	{
		string stepKey = AssetWorkflowStepTimings.BuildStepKey(workflowKind, step.Stage, step.ModelKey);
		if (AssetWorkflowStepTimings.TryGetAverageSeconds(stepKey, out double averageSeconds)) return averageSeconds;
		WorkflowEstimateStep? defaultStep = FindDefaultStep(defaultSteps, step.Stage, step.ModelKey);
		if (defaultStep == null) return 0.0;
		return EstimateStepSeconds(defaultStep, benchmarkTeraflops, gpuVramMegabytes);
	}

	private static WorkflowEstimateStep? FindDefaultStep(IReadOnlyList<WorkflowEstimateStep> steps, string stage, string modelKey)
	{
		WorkflowEstimateStep? stageMatch = null;
		foreach (WorkflowEstimateStep step in steps)
		{
			if (!string.Equals(step.Stage, stage, StringComparison.Ordinal)) continue;
			if (string.Equals(step.ModelKey, modelKey, StringComparison.Ordinal)) return step;
			stageMatch ??= step;
		}
		return stageMatch;
	}

	private static ImageResolutionEstimate ResolveImageResolution(int width, int height)
	{
		double targetArea = (double)width * height;
		ImageResolutionEstimate first = ImageResolutionEstimates[0];
		if (targetArea <= (double)first.Width * first.Height) return first;
		ImageResolutionEstimate last = ImageResolutionEstimates[^1];
		if (targetArea >= (double)last.Width * last.Height) return last;
		for (int index = 1; index < ImageResolutionEstimates.Length; index++)
		{
			ImageResolutionEstimate lower = ImageResolutionEstimates[index - 1];
			ImageResolutionEstimate upper = ImageResolutionEstimates[index];
			double lowerArea = (double)lower.Width * lower.Height;
			double upperArea = (double)upper.Width * upper.Height;
			if (targetArea > upperArea) continue;
			double fraction = (targetArea - lowerArea) / (upperArea - lowerArea);
			int vramMegabytes = (int)Math.Round(lower.VramMegabytes + (upper.VramMegabytes - lower.VramMegabytes) * fraction);
			double teraflops = lower.Teraflops + (upper.Teraflops - lower.Teraflops) * fraction;
			return new ImageResolutionEstimate(width, height, vramMegabytes, teraflops);
		}
		return last;
	}

	private static IReadOnlyList<WorkflowEstimateStep> BuildReference3DSteps(bool sourceImageMode, RealmAnimationRigKind? rigKind)
	{
		bool riggedCharacter = rigKind.HasValue;
		bool riggedHumanoid = rigKind == RealmAnimationRigKind.Humanoid;
		var steps = new List<WorkflowEstimateStep>();
		if (sourceImageMode)
		{
			steps.Add(new WorkflowEstimateStep(AssetWorkflowService.PrepareSourceImageStage, AssetWorkflowModelKeys.LocalIo, 0, 0.0));
			steps.Add(new WorkflowEstimateStep(AssetWorkflowService.RemoveBackgroundStage, AssetWorkflowModelKeys.Ben3, Ben3BackgroundRemovalModel.RecommendedVramMegabytes, RemoveBackgroundTeraflops));
		}
		else
		{
			ImageResolutionEstimate referenceImage = ResolveImageResolution(ReferenceImageWidth, ReferenceImageHeight);
			steps.Add(new WorkflowEstimateStep(AssetWorkflowService.PromptEnhanceStage, AssetWorkflowModelKeys.Gemma, GemmaModel.RecommendedVramMegabytes, PromptEnhanceTeraflops));
			steps.Add(new WorkflowEstimateStep(AssetWorkflowService.PromptTranslateStage, AssetWorkflowModelKeys.Gemma, GemmaModel.RecommendedVramMegabytes, PromptTranslateTeraflops));
			steps.Add(new WorkflowEstimateStep(AssetWorkflowService.GenerateImageStage, AssetWorkflowModelKeys.Flux2, referenceImage.VramMegabytes, referenceImage.Teraflops));
			steps.Add(new WorkflowEstimateStep(AssetWorkflowService.RemoveBackgroundStage, AssetWorkflowModelKeys.Ben3, Ben3BackgroundRemovalModel.RecommendedVramMegabytes, RemoveBackgroundTeraflops));
		}
		if (riggedHumanoid)
		{
			steps.Add(new WorkflowEstimateStep(AssetWorkflowService.ReposeImageStage, AssetWorkflowModelKeys.Flux2, ImageEditVramMegabytes, ReposeTeraflops));
			steps.Add(new WorkflowEstimateStep(AssetWorkflowService.RemoveBackgroundStage, AssetWorkflowModelKeys.Ben3, Ben3BackgroundRemovalModel.RecommendedVramMegabytes, RemoveBackgroundTeraflops));
		}
		steps.Add(new WorkflowEstimateStep(AssetWorkflowService.GenerateMeshStage, AssetWorkflowModelKeys.Trellis2Turbo, Trellis2MeshModel.RecommendedVramMegabytes, MeshGenerationTeraflops + MeshDecimationTeraflops));
		steps.Add(new WorkflowEstimateStep(AssetWorkflowService.PbrAlbedoStage, AssetWorkflowModelKeys.LocalIo, 0, 0.0));
		steps.Add(new WorkflowEstimateStep(AssetWorkflowService.PhotorealReferenceStage, AssetWorkflowModelKeys.Flux2, PhotorealReferenceVramMegabytes, PhotorealReferenceTeraflops));
		steps.Add(new WorkflowEstimateStep(AssetWorkflowService.PbrReferenceStage, AssetWorkflowModelKeys.SuperMat, SuperMatModel.RecommendedVramMegabytes, PbrEstimationTeraflops));
		steps.Add(new WorkflowEstimateStep(AssetWorkflowService.PaintTextureStage, AssetWorkflowModelKeys.GameAssetTex, GameAssetTexModel.RecommendedVramMegabytes, PaintTextureTeraflops));
		double finalizeTeraflops = Finalize3DTeraflops;
		int finalizeVramMegabytes = 0;
		string finalizeModelKey = AssetWorkflowModelKeys.AssetFinalize;
		if (riggedCharacter)
		{
			finalizeTeraflops += rigKind == RealmAnimationRigKind.Generic ? GenericRiggingTeraflops : RiggingTeraflops;
			finalizeVramMegabytes = SkinTokensSetup.RecommendedVramMegabytes;
			finalizeModelKey = AssetWorkflowModelKeys.SkinTokens;
		}
		steps.Add(new WorkflowEstimateStep(AssetWorkflowService.Finalize3DStage, finalizeModelKey, finalizeVramMegabytes, finalizeTeraflops));
		return steps;
	}

	private static IReadOnlyList<WorkflowEstimateStep> BuildGenericSteps(string workflowKind)
	{
		if (!AssetWorkflowDefinitions.TryGet(workflowKind, out AssetWorkflowDescriptor descriptor))
		{
			return Array.Empty<WorkflowEstimateStep>();
		}

		var steps = new List<WorkflowEstimateStep>
		{
			new(AssetWorkflowService.PromptEnhanceStage, AssetWorkflowModelKeys.Gemma, GemmaModel.RecommendedVramMegabytes, PromptEnhanceTeraflops)
		};
		if (descriptor.OutputKind == AssetWorkflowOutputKind.Image)
		{
			ImageResolutionEstimate imageEstimate = ResolveImageResolution(descriptor.ImageWidth, descriptor.ImageHeight);
			steps.Add(new WorkflowEstimateStep(AssetWorkflowService.GenerateImageStage, AssetWorkflowModelKeys.Flux2, imageEstimate.VramMegabytes, imageEstimate.Teraflops));
			if (workflowKind == AssetWorkflowKinds.Icons)
			{
				steps.Add(new WorkflowEstimateStep(AssetWorkflowService.RemoveTextStage, AssetWorkflowModelKeys.Flux2, ImageEditVramMegabytes, RemoveTextTeraflops));
			}
			if (workflowKind == AssetWorkflowKinds.Tilesheets)
			{
				steps.Add(new WorkflowEstimateStep(AssetWorkflowService.SeamlessStage, AssetWorkflowModelKeys.Flux2, SeamlessVramMegabytes, SeamlessTeraflops));
			}
			if (descriptor.RemoveBackground)
			{
				steps.Add(new WorkflowEstimateStep(AssetWorkflowService.RemoveBackgroundStage, AssetWorkflowModelKeys.Ben3, Ben3BackgroundRemovalModel.RecommendedVramMegabytes, RemoveBackgroundTeraflops));
			}
		}
		else if (workflowKind == AssetWorkflowKinds.VoiceLines)
		{
			steps.Add(new WorkflowEstimateStep(AssetWorkflowService.GenerateVoiceStage, AssetWorkflowModelKeys.Qwen3Tts, Qwen3TtsModel.RecommendedVramMegabytes, VoiceTeraflops));
		}
		else if (workflowKind == AssetWorkflowKinds.VoiceSet)
		{
			steps.Add(new WorkflowEstimateStep(AssetWorkflowService.GenerateVoiceSetStage, AssetWorkflowModelKeys.Qwen3Tts, Qwen3TtsModel.RecommendedVramMegabytes, VoiceTeraflops));
		}
		else if (workflowKind == AssetWorkflowKinds.Music)
		{
			steps.Add(new WorkflowEstimateStep(AssetWorkflowService.GenerateAudioStage, AssetWorkflowModelKeys.StableAudioMusic, StableAudio3Model.RecommendedVramMegabytes(AudioModelKind.Music), MusicTeraflops));
		}
		else if (workflowKind == AssetWorkflowKinds.SoundEffects)
		{
			steps.Add(new WorkflowEstimateStep(AssetWorkflowService.GenerateAudioStage, AssetWorkflowModelKeys.StableAudioSfx, StableAudio3Model.RecommendedVramMegabytes(AudioModelKind.Sfx), SoundEffectTeraflops));
		}
		else if (descriptor.OutputKind == AssetWorkflowOutputKind.Animation)
		{
			steps.Add(new WorkflowEstimateStep(AssetWorkflowService.AnimationMotionStage, AssetWorkflowModelKeys.ChimeraAnimation, ChimeraAnimationModel.RecommendedVramMegabytes, AnimationGenerationTeraflops));
		}
		double finalizeTeraflops = workflowKind switch
		{
			AssetWorkflowKinds.Decals or AssetWorkflowKinds.Tilesheets => FinalizePbrTextureTeraflops,
			AssetWorkflowKinds.Animation => FinalizeAnimationTeraflops,
			_ => FinalizeGenericTeraflops
		};
		steps.Add(new WorkflowEstimateStep(AssetWorkflowService.FinalizeAssetStage, AssetWorkflowModelKeys.AssetFinalize, 0, finalizeTeraflops));
		return steps;
	}
}
