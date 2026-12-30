namespace Realm.Shared.Generation.Workflows;

public record WorkflowEstimateStep(int VramMegabytes, double Teraflops);

public static class AssetWorkflowEstimates
{
	private const double LogSixteen = 2.772588722239781;
	private const double PenaltyReferenceDeficit = 0.75;
	private const int BaseImageWidth = 1024;
	private const int BaseImageHeight = 1024;

	private const double PromptEnhanceTeraflops = 3.5;
	private const double PromptTranslateTeraflops = 2.1;
	private const double ImageGenerationTeraflops = 1050.0;
	private const double RemoveTextTeraflops = 1050.0;
	private const double ReposeTeraflops = 1050.0;
	private const double PhotorealReferenceTeraflops = 280.0;
	private const double RemoveBackgroundTeraflops = 42.0;
	private const double MeshGenerationTeraflops = 14000.0;
	private const double MeshPostprocessTeraflops = 35.0;
	private const double PbrEstimationTeraflops = 2100.0;
	private const double PaintTextureTeraflops = 6300.0;
	private const double SoundEffectTeraflops = 350.0;
	private const double MusicTeraflops = 2800.0;
	private const double VoiceTeraflops = 300.0;
	private const double Finalize3DTeraflops = 1500.0;
	private const double Finalize3DAutoRigTeraflops = 4000.0;
	private const double FinalizeGenericTeraflops = 100.0;
	private const int FinalizeAutoRigVramMegabytes = 4096;

	public static IReadOnlyList<WorkflowEstimateStep> GetSteps(string workflowKind, bool sourceImageMode = false, bool riggedCharacter = false)
	{
		if (string.Equals(workflowKind, AssetWorkflowKinds.Reference3D, StringComparison.Ordinal))
		{
			return BuildReference3DSteps(sourceImageMode, riggedCharacter);
		}
		return BuildGenericSteps(workflowKind);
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
		double scaledDeficit = deficit / PenaltyReferenceDeficit;
		return Math.Exp(LogSixteen * scaledDeficit * scaledDeficit);
	}

	public static double EstimateMinutes(IReadOnlyList<WorkflowEstimateStep> steps, double benchmarkTeraflops, int gpuVramMegabytes)
	{
		if (benchmarkTeraflops <= 0.0) return 0.0;
		double totalSeconds = 0.0;
		foreach (WorkflowEstimateStep step in steps)
		{
			if (step.Teraflops <= 0.0) continue;
			double penalty = GetPenaltyMultiplier(step.VramMegabytes, gpuVramMegabytes);
			totalSeconds += step.Teraflops / benchmarkTeraflops * penalty;
		}
		return totalSeconds / 60.0;
	}

	private static double ResolutionAreaScale(int width, int height)
	{
		double areaRatio = (double)width * height / ((double)BaseImageWidth * BaseImageHeight);
		return 0.25 + 0.75 * areaRatio;
	}

	private static int ScaleVramForResolution(int baseVramMegabytes, int width, int height)
	{
		double areaRatio = (double)width * height / ((double)BaseImageWidth * BaseImageHeight);
		double vramScale = 0.5 + 0.5 * areaRatio;
		return (int)Math.Round(baseVramMegabytes * vramScale);
	}

	private static IReadOnlyList<WorkflowEstimateStep> BuildReference3DSteps(bool sourceImageMode, bool riggedCharacter)
	{
		var steps = new List<WorkflowEstimateStep>();
		if (sourceImageMode)
		{
			steps.Add(new WorkflowEstimateStep(0, 0.0));
			steps.Add(new WorkflowEstimateStep(Ben3BackgroundRemovalModel.RecommendedVramMegabytes, RemoveBackgroundTeraflops));
		}
		else
		{
			steps.Add(new WorkflowEstimateStep(GemmaModel.RecommendedVramMegabytes, PromptEnhanceTeraflops));
			steps.Add(new WorkflowEstimateStep(GemmaModel.RecommendedVramMegabytes, PromptTranslateTeraflops));
			steps.Add(new WorkflowEstimateStep(Flux2KleinImageModel.RecommendedVramMegabytes, ImageGenerationTeraflops));
			steps.Add(new WorkflowEstimateStep(Ben3BackgroundRemovalModel.RecommendedVramMegabytes, RemoveBackgroundTeraflops));
		}
		if (riggedCharacter)
		{
			steps.Add(new WorkflowEstimateStep(Flux2KleinImageModel.RecommendedVramMegabytes, ReposeTeraflops));
			steps.Add(new WorkflowEstimateStep(Ben3BackgroundRemovalModel.RecommendedVramMegabytes, RemoveBackgroundTeraflops));
		}
		steps.Add(new WorkflowEstimateStep(Trellis2MeshModel.RecommendedVramMegabytes, MeshGenerationTeraflops));
		steps.Add(new WorkflowEstimateStep(0, MeshPostprocessTeraflops));
		steps.Add(new WorkflowEstimateStep(0, 0.0));
		steps.Add(new WorkflowEstimateStep(Flux2KleinImageModel.RecommendedVramMegabytes, PhotorealReferenceTeraflops));
		steps.Add(new WorkflowEstimateStep(SuperMatModel.RecommendedVramMegabytes, PbrEstimationTeraflops));
		steps.Add(new WorkflowEstimateStep(GameAssetTexModel.RecommendedVramMegabytes, PaintTextureTeraflops));
		steps.Add(new WorkflowEstimateStep(
			riggedCharacter ? FinalizeAutoRigVramMegabytes : 0,
			riggedCharacter ? Finalize3DAutoRigTeraflops : Finalize3DTeraflops));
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
			new(GemmaModel.RecommendedVramMegabytes, PromptEnhanceTeraflops)
		};
		if (descriptor.OutputKind == AssetWorkflowOutputKind.Image)
		{
			double resolutionScale = ResolutionAreaScale(descriptor.ImageWidth, descriptor.ImageHeight);
			int imageVramMegabytes = ScaleVramForResolution(Flux2KleinImageModel.RecommendedVramMegabytes, descriptor.ImageWidth, descriptor.ImageHeight);
			steps.Add(new WorkflowEstimateStep(imageVramMegabytes, ImageGenerationTeraflops * resolutionScale));
			if (workflowKind == AssetWorkflowKinds.Icons)
			{
				steps.Add(new WorkflowEstimateStep(imageVramMegabytes, RemoveTextTeraflops * resolutionScale));
			}
			if (descriptor.RemoveBackground)
			{
				steps.Add(new WorkflowEstimateStep(Ben3BackgroundRemovalModel.RecommendedVramMegabytes, RemoveBackgroundTeraflops));
			}
		}
		else if (workflowKind == AssetWorkflowKinds.VoiceLines)
		{
			steps.Add(new WorkflowEstimateStep(Qwen3TtsModel.RecommendedVramMegabytes, VoiceTeraflops));
		}
		else if (workflowKind == AssetWorkflowKinds.Music)
		{
			steps.Add(new WorkflowEstimateStep(StableAudio3Model.RecommendedVramMegabytes(AudioModelKind.Music), MusicTeraflops));
		}
		else if (workflowKind == AssetWorkflowKinds.SoundEffects)
		{
			steps.Add(new WorkflowEstimateStep(StableAudio3Model.RecommendedVramMegabytes(AudioModelKind.Sfx), SoundEffectTeraflops));
		}
		steps.Add(new WorkflowEstimateStep(0, FinalizeGenericTeraflops));
		return steps;
	}
}
