namespace Realm.Shared.Generation.Workflows;

public static class AssetWorkflowModelKeys
{
	public const string Gemma = "gemma4";
	public const string Flux2 = "flux2-klein-9b";
	public const string Ben3 = "ben3";
	public const string QwenImage = "qwen-image-2.1";
	public const string Hunyuan3D = "hunyuan3d-mini-turbo";
	public const string UltraTex = "ultratex";
	public const string StableAudioSfx = "stable-audio-sfx";
	public const string StableAudioMusic = "stable-audio-music";
	public const string Qwen3Tts = "qwen3-tts";
	public const string SkinTokens = "skintokens";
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
		AssetWorkflowModelKeys.QwenImage,
		AssetWorkflowModelKeys.Hunyuan3D,
		AssetWorkflowModelKeys.UltraTex,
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
		AssetWorkflowModelKeys.QwenImage,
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
			AssetWorkflowKinds.VoiceLines => VoiceWorkflowModels,
			_ => Array.Empty<string>()
		};
	}
}
