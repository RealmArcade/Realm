namespace Realm.Shared.Generation.Workflows;

public record WorkflowVramModel(string ModelKey, string DisplayName, int RecommendedVramMegabytes);

public record WorkflowVramReport(IReadOnlyList<WorkflowVramModel> Models, WorkflowVramModel HighestRequirement)
{
	public int MaximumRecommendedVramMegabytes => HighestRequirement.RecommendedVramMegabytes;
}

public static class AssetWorkflowVramRequirements
{
	private static readonly WorkflowVramModel[] Reference3DModels =
	[
		new("flux2-klein-4b", "FLUX.2 klein 4B", Flux2KleinImageModel.RecommendedVramMegabytes),
		new("ben3", "BEN3", Ben3BackgroundRemovalModel.RecommendedVramMegabytes),
		new("qwen-image-2.1", "Qwen-Image-2.1", QwenImageDelightModel.RecommendedVramMegabytes),
		new("hunyuan3d-mini-turbo", "Hunyuan3D-2mini Turbo", Hunyuan3DMeshModel.RecommendedVramMegabytes),
		new("ultratex", "UltraTex", UltraTexTextureModel.RecommendedVramMegabytes),
		new("gemma4", "Gemma 4 E4B", GemmaModel.RecommendedVramMegabytes)
	];

	public static WorkflowVramReport GetReport(string workflowKind)
	{
		IReadOnlyList<WorkflowVramModel> models = workflowKind switch
		{
			AssetWorkflowService.Reference3DWorkflowKind => Reference3DModels,
			_ => Array.Empty<WorkflowVramModel>()
		};

		WorkflowVramModel highest = models.OrderByDescending(model => model.RecommendedVramMegabytes).FirstOrDefault()
			?? new WorkflowVramModel(string.Empty, string.Empty, 0);
		return new WorkflowVramReport(models, highest);
	}
}
