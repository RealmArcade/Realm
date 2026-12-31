namespace Realm.Shared.Generation.Workflows;

public static class AssetWorkflowModelKeys
{
	public const string Gemma = "gemma4";
	public const string Flux2 = "flux2-klein-4b";
	public const string Ben3 = "ben3";
	public const string Trellis2Turbo = "trellis2-turbo";
	public const string GameAssetTex = "gameasset-tex-4b";
	public const string SuperMat = "supermat";
	public const string StableAudioSfx = "stable-audio-sfx";
	public const string StableAudioMusic = "stable-audio-music";
	public const string Qwen3Tts = "qwen3-tts";
	public const string SkinTokens = "skintokens";
	public const string ChimeraAnimation = "chimera-animation";
	public const string AssetFinalize = "asset_finalize";
	public const string LocalIo = "local_io";
}

public static class AssetWorkflowModels
{
	private static readonly string[] Reference3DWorkflowModels =
	[
		AssetWorkflowModelKeys.Gemma,
		AssetWorkflowModelKeys.Flux2,
		AssetWorkflowModelKeys.Ben3,
		AssetWorkflowModelKeys.Trellis2Turbo,
		AssetWorkflowModelKeys.GameAssetTex,
		AssetWorkflowModelKeys.SuperMat,
		AssetWorkflowModelKeys.SkinTokens
	];

	private static readonly string[] ImageWorkflowModels =
	[
		AssetWorkflowModelKeys.Gemma,
		AssetWorkflowModelKeys.Flux2,
		AssetWorkflowModelKeys.Ben3
	];

	private static readonly string[] IconWorkflowModels =
	[
		AssetWorkflowModelKeys.Gemma,
		AssetWorkflowModelKeys.Flux2,
		AssetWorkflowModelKeys.Ben3
	];

	private static readonly string[] SimpleImageWorkflowModels =
	[
		AssetWorkflowModelKeys.Gemma,
		AssetWorkflowModelKeys.Flux2
	];

	private static readonly string[] SoundEffectWorkflowModels =
	[
		AssetWorkflowModelKeys.Gemma,
		AssetWorkflowModelKeys.StableAudioSfx
	];

	private static readonly string[] MusicWorkflowModels =
	[
		AssetWorkflowModelKeys.Gemma,
		AssetWorkflowModelKeys.StableAudioMusic
	];

	private static readonly string[] VoiceWorkflowModels =
	[
		AssetWorkflowModelKeys.Gemma,
		AssetWorkflowModelKeys.Qwen3Tts
	];

	private static readonly string[] AnimationWorkflowModels =
	[
		AssetWorkflowModelKeys.Gemma,
		AssetWorkflowModelKeys.ChimeraAnimation
	];

	public static IReadOnlyList<string> GetWorkflowModels(string workflowKind)
	{
		return workflowKind switch
		{
			AssetWorkflowKinds.Reference3D => Reference3DWorkflowModels,
			AssetWorkflowKinds.Icons => IconWorkflowModels,
			AssetWorkflowKinds.Decals or AssetWorkflowKinds.Ribbons => ImageWorkflowModels,
			AssetWorkflowKinds.Tilesheets or AssetWorkflowKinds.SpellSpritesheets or AssetWorkflowKinds.Skyboxes or AssetWorkflowKinds.Vfx => SimpleImageWorkflowModels,
			AssetWorkflowKinds.SoundEffects => SoundEffectWorkflowModels,
			AssetWorkflowKinds.Music => MusicWorkflowModels,
			AssetWorkflowKinds.VoiceLines or AssetWorkflowKinds.VoiceSet => VoiceWorkflowModels,
			AssetWorkflowKinds.Animation => AnimationWorkflowModels,
			_ => Array.Empty<string>()
		};
	}
}
