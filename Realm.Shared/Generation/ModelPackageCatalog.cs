namespace Realm.Shared.Generation;

public record ModelPackageFile(string DirectoryId, HuggingFaceFile File, long EstimatedSizeBytes);

public record ModelPackageTool(string ToolId, IReadOnlyList<ToolArchive> Archives, string ExecutableName, string OverrideEnvironmentVariable)
{
	public long EstimatedSizeBytes => Archives.Sum(archive => archive.EstimatedSizeBytes);
}

public record ModelPackage(
	string Id,
	string DisplayName,
	string Description,
	IReadOnlyList<ModelPackageFile> Files,
	ModelPackageTool? Tool = null,
	string? PythonEnvironmentId = null,
	long PythonEnvironmentEstimatedSizeBytes = 0);

public static class ModelPackageCatalog
{
	public const string Flux2KleinId = "flux2-klein-4b";
	public const string QwenImage21Id = "qwen-image-2.1";
	public const string Ben3Id = "ben3";
	public const string Hunyuan3DId = "hunyuan3d-mini-turbo";
	public const string UltraTexId = "ultratex";
	public const string StableAudioSfxId = "stable-audio-3-sfx";
	public const string StableAudioMusicId = "stable-audio-3-music";
	public const string Qwen3TtsVoiceDesignId = "qwen3-tts-voicedesign";
	public const string Qwen3TtsBaseId = "qwen3-tts-base";

	private const long Megabyte = 1024L * 1024L;
	private const long Gigabyte = 1024L * Megabyte;

	private static readonly ModelPackageTool StableDiffusionTool = new(
		"sd-cli",
		ModelCatalog.StableDiffusionToolArchives(),
		ModelCatalog.StableDiffusionExecutableName,
		"SD_CLI_PATH");

	private static readonly ModelPackageTool AudioCppTool = new(
		"audio-cpp",
		ModelCatalog.AudioCppToolArchives(),
		ModelCatalog.AudioCppExecutableName,
		"AUDIOCPP_SERVER_PATH");

	private static readonly ModelPackage Flux2KleinPackage = new(
		Flux2KleinId,
		"FLUX.2 Klein 4B",
		"Image generation model for AI assets. Includes FLUX.2 Klein diffusion weights, Qwen3-4B text encoder, VAE, and the stable-diffusion.cpp runtime.",
		[
			new ModelPackageFile("flux2-klein-4b", ModelCatalog.Flux2KleinDiffusion, Gigabytes(2.4)),
			new ModelPackageFile("qwen3-4b", ModelCatalog.Flux2KleinTextEncoder, Gigabytes(2.3)),
			new ModelPackageFile("flux2-vae", ModelCatalog.Flux2Vae, Gigabytes(0.3))
		],
		StableDiffusionTool);

	private static readonly ModelPackage QwenImage21Package = new(
		QwenImage21Id,
		"Qwen-Image 2.1",
		"Relighting model for 3D asset generation. Includes Qwen-Image 2.1 diffusion weights, vision-language encoder, VAE, and the stable-diffusion.cpp runtime.",
		[
			new ModelPackageFile("qwen-image-2.1", ModelCatalog.QwenImage21Diffusion, Gigabytes(3.9)),
			new ModelPackageFile("qwen3-vl-8b", ModelCatalog.QwenImage21TextEncoder, Gigabytes(4.7)),
			new ModelPackageFile("qwen3-vl-8b", ModelCatalog.QwenImage21VisionEncoder, Gigabytes(1.1)),
			new ModelPackageFile("qwen-image-2.1-vae", ModelCatalog.QwenImage21Vae, Gigabytes(0.6))
		],
		StableDiffusionTool);

	private static readonly ModelPackage Ben3Package = new(
		Ben3Id,
		"BEN3 Background Removal",
		"Background removal model used to create clean cutouts for 2D and 3D assets. Includes the BEN3 weights and its Python environment.",
		[new ModelPackageFile("ben3", ModelCatalog.Ben3Weights, Gigabytes(0.4))],
		null,
		PythonModelEnvironment.Ben3EnvironmentId,
		Gigabytes(3.2));

	private static readonly ModelPackage Hunyuan3DPackage = new(
		Hunyuan3DId,
		"Hunyuan3D-2mini Turbo",
		"Image-to-3D mesh generation model. Includes Hunyuan3D-2mini Turbo weights and its Python environment.",
		[
			new ModelPackageFile("hunyuan3d-mini-turbo", ModelCatalog.Hunyuan3DMiniTurboConfig, 16 * 1024),
			new ModelPackageFile("hunyuan3d-mini-turbo", ModelCatalog.Hunyuan3DMiniTurboWeights, Gigabytes(3.6))
		],
		null,
		PythonModelEnvironment.Hunyuan3DEnvironmentId,
		Gigabytes(4.2));

	private static readonly ModelPackage UltraTexPackage = new(
		UltraTexId,
		"UltraTex",
		"Texture painting model for generated 3D meshes. Includes UltraTex diffusion weights, LoRAs, VAE, and its Python environment.",
		[
			new ModelPackageFile("ultratex", ModelCatalog.UltraTexDiffusion, Gigabytes(8.8)),
			new ModelPackageFile("ultratex", ModelCatalog.UltraTexDistillLora, Gigabytes(1.8)),
			new ModelPackageFile("ultratex", ModelCatalog.UltraTexAlbedoLora, Gigabytes(0.4)),
			new ModelPackageFile("ultratex", ModelCatalog.UltraTexVae, Gigabytes(0.3)),
			new ModelPackageFile("ultratex", ModelCatalog.UltraTexEmptyPrompt, Megabyte)
		],
		null,
		PythonModelEnvironment.UltraTexEnvironmentId,
		Gigabytes(5.0));

	private static readonly ModelPackage StableAudioSfxPackage = new(
		StableAudioSfxId,
		"Stable Audio 3 SFX",
		"Local sound effect generation model. Includes Stable Audio 3 Small SFX weights and the audio.cpp runtime.",
		[new ModelPackageFile("stable-audio-3", ModelCatalog.StableAudioSfx, Gigabytes(1.6))],
		AudioCppTool);

	private static readonly ModelPackage StableAudioMusicPackage = new(
		StableAudioMusicId,
		"Stable Audio 3 Music",
		"Local music generation model. Includes Stable Audio 3 Medium weights and the audio.cpp runtime.",
		[new ModelPackageFile("stable-audio-3", ModelCatalog.StableAudioMusic, Gigabytes(3.3))],
		AudioCppTool);

	private static readonly ModelPackage Qwen3TtsVoiceDesignPackage = new(
		Qwen3TtsVoiceDesignId,
		"Qwen3 TTS VoiceDesign",
		"Local text-to-speech model for voiced lines. Includes Qwen3 TTS VoiceDesign weights and the audio.cpp runtime.",
		[new ModelPackageFile("qwen3-tts", ModelCatalog.Qwen3TtsVoiceDesign, Gigabytes(2.6))],
		AudioCppTool);

	private static readonly ModelPackage Qwen3TtsBasePackage = new(
		Qwen3TtsBaseId,
		"Qwen3 TTS Base",
		"Local voice-cloning text-to-speech model. Includes Qwen3 TTS Base weights and the audio.cpp runtime.",
		[new ModelPackageFile("qwen3-tts", ModelCatalog.Qwen3TtsBase, Gigabytes(2.5))],
		AudioCppTool);

	public static ModelPackage Get(string packageId)
	{
		return packageId switch
		{
			Flux2KleinId => Flux2KleinPackage,
			QwenImage21Id => QwenImage21Package,
			Ben3Id => Ben3Package,
			Hunyuan3DId => Hunyuan3DPackage,
			UltraTexId => UltraTexPackage,
			StableAudioSfxId => StableAudioSfxPackage,
			StableAudioMusicId => StableAudioMusicPackage,
			Qwen3TtsVoiceDesignId => Qwen3TtsVoiceDesignPackage,
			Qwen3TtsBaseId => Qwen3TtsBasePackage,
			_ => throw new ArgumentException($"Unknown model package: {packageId}", nameof(packageId))
		};
	}

	private static long Gigabytes(double gigabytes) => (long)(gigabytes * Gigabyte);
}
