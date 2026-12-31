using Realm.Shared.Animation;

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
		new("trellis2-turbo", "TRELLIS.2 Turbo", Trellis2MeshModel.RecommendedVramMegabytes),
		new("gameasset-tex-4b", "GameAsset-Tex 4B", GameAssetTexModel.RecommendedVramMegabytes),
		new("supermat", "SuperMat", SuperMatModel.RecommendedVramMegabytes),
		new("skintokens", "SkinTokens", SkinTokensSetup.RecommendedVramMegabytes),
		new("gemma4", "Gemma 4 E2B", GemmaModel.RecommendedVramMegabytes)
	];

	private static readonly WorkflowVramModel[] ImageModels =
	[
		new("flux2-klein-4b", "FLUX.2 klein 4B", Flux2KleinImageModel.RecommendedVramMegabytes),
		new("ben3", "BEN3", Ben3BackgroundRemovalModel.RecommendedVramMegabytes),
		new("gemma4", "Gemma 4 E2B", GemmaModel.RecommendedVramMegabytes)
	];

	private static readonly WorkflowVramModel[] IconModels =
	[
		new("flux2-klein-4b", "FLUX.2 klein 4B", Flux2KleinImageModel.RecommendedVramMegabytes),
		new("ben3", "BEN3", Ben3BackgroundRemovalModel.RecommendedVramMegabytes),
		new("gemma4", "Gemma 4 E2B", GemmaModel.RecommendedVramMegabytes)
	];

	private static readonly WorkflowVramModel[] SoundEffectModels =
	[
		new("stable-audio-sfx", "Stable Audio 3 SFX", StableAudio3Model.RecommendedVramMegabytes(AudioModelKind.Sfx)),
		new("gemma4", "Gemma 4 E2B", GemmaModel.RecommendedVramMegabytes)
	];

	private static readonly WorkflowVramModel[] MusicModels =
	[
		new("stable-audio-music", "Stable Audio 3 Music", StableAudio3Model.RecommendedVramMegabytes(AudioModelKind.Music)),
		new("gemma4", "Gemma 4 E2B", GemmaModel.RecommendedVramMegabytes)
	];

	private static readonly WorkflowVramModel[] VoiceModels =
	[
		new("qwen3-tts", "Qwen3 TTS VoiceDesign", Qwen3TtsModel.RecommendedVramMegabytes),
		new("gemma4", "Gemma 4 E2B", GemmaModel.RecommendedVramMegabytes)
	];

	private static readonly WorkflowVramModel[] AnimationModels =
	[
		new("chimera-animation", "Chimera Animation (Wan 2.2 TI2V-5B NVFP4)", ChimeraAnimationModel.RecommendedVramMegabytes),
		new("gemma4", "Gemma 4 E2B", GemmaModel.RecommendedVramMegabytes)
	];

	public static WorkflowVramReport GetReport(string workflowKind)
	{
		IReadOnlyList<WorkflowVramModel> models = workflowKind switch
		{
			AssetWorkflowService.Reference3DWorkflowKind => Reference3DModels,
			AssetWorkflowKinds.Icons => IconModels,
			AssetWorkflowKinds.Decals or AssetWorkflowKinds.Tilesheets or AssetWorkflowKinds.SpellSpritesheets or AssetWorkflowKinds.Skyboxes or AssetWorkflowKinds.Ribbons or AssetWorkflowKinds.Vfx => ImageModels,
			AssetWorkflowKinds.SoundEffects => SoundEffectModels,
			AssetWorkflowKinds.Music => MusicModels,
			AssetWorkflowKinds.VoiceLines or AssetWorkflowKinds.VoiceSet => VoiceModels,
			AssetWorkflowKinds.Animation => AnimationModels,
			_ => Array.Empty<WorkflowVramModel>()
		};

		WorkflowVramModel highest = models.OrderByDescending(model => model.RecommendedVramMegabytes).FirstOrDefault()
			?? new WorkflowVramModel(string.Empty, string.Empty, 0);
		return new WorkflowVramReport(models, highest);
	}
}
