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
	public const string Flux2KleinId = "flux2-klein-9b";
	public const string QwenImage21Id = "qwen-image-2.1";
	public const string Ben3Id = "ben3";
	public const string Hunyuan3DId = "hunyuan3d-mini-turbo";
	public const string UltraTexId = "ultratex";
	public const string Gemma4Id = "gemma4";
	public const string StableAudioSfxId = "stable-audio-3-sfx";
	public const string StableAudioMusicId = "stable-audio-3-music";
	public const string Qwen3TtsVoiceDesignId = "qwen3-tts-voicedesign";
	public const string Qwen3TtsBaseId = "qwen3-tts-base";

	private const long Megabyte = 1024L * 1024L;
	private const long Gigabyte = 1024L * Megabyte;

	private static readonly long ComfyUiEnvironmentSize = Gigabytes(6.0);

	private static readonly ModelPackage Flux2KleinPackage = new(
		Flux2KleinId,
		"FLUX.2 Klein 9B",
		"Image generation model for AI assets. Includes NVFP4 FLUX.2 Klein 9B distilled diffusion weights, an FP4 Qwen3-8B text encoder, VAE, and the ComfyUI runtime.",
		[
			new ModelPackageFile("ultratex", ModelCatalog.Flux2KleinDiffusion, Gigabytes(5.4)),
			new ModelPackageFile("qwen3-8b", ModelCatalog.Flux2KleinTextEncoder, Gigabytes(6.3)),
			new ModelPackageFile("flux2-vae", ModelCatalog.Flux2Vae, Gigabytes(0.4))
		],
		null,
		PythonModelEnvironment.ComfyUiEnvironmentId,
		ComfyUiEnvironmentSize);

	private static readonly ModelPackage QwenImage21Package = new(
		QwenImage21Id,
		"Qwen-Image 2.1",
		"Relighting model for 3D asset generation. Includes NVFP4 Qwen-Image 2.1 diffusion weights, NVFP4 vision-language encoder, VAE, and the ComfyUI runtime.",
		[
			new ModelPackageFile("qwen-image-2.1", ModelCatalog.QwenImage21Diffusion, Gigabytes(5.3)),
			new ModelPackageFile("qwen3-vl-8b", ModelCatalog.QwenImage21TextEncoder, Gigabytes(8.7)),
			new ModelPackageFile("qwen-image-2.1-vae", ModelCatalog.QwenImage21Vae, Gigabytes(0.7))
		],
		null,
		PythonModelEnvironment.ComfyUiEnvironmentId,
		ComfyUiEnvironmentSize);

	private static readonly ModelPackage Ben3Package = new(
		Ben3Id,
		"BEN3 Background Removal",
		"Background removal model used to create clean cutouts for 2D and 3D assets. Includes the BEN3 ComfyUI weights and the ComfyUI runtime.",
		[new ModelPackageFile("ben3", ModelCatalog.Ben3Weights, 222 * Megabyte)],
		null,
		PythonModelEnvironment.ComfyUiEnvironmentId,
		ComfyUiEnvironmentSize);

	private static readonly ModelPackage Hunyuan3DPackage = new(
		Hunyuan3DId,
		"Hunyuan3D 2.0 Mini Turbo",
		"Image-to-3D mesh generation model. Includes the single-file Hunyuan3D 2.0 Mini Turbo ComfyUI checkpoint and the ComfyUI runtime.",
		[new ModelPackageFile("hunyuan3d-mini-turbo", ModelCatalog.Hunyuan3DWeights, Gigabytes(3.6))],
		null,
		PythonModelEnvironment.ComfyUiEnvironmentId,
		ComfyUiEnvironmentSize);

	private static readonly ModelPackage UltraTexPackage = new(
		UltraTexId,
		"UltraTex",
		"Texture painting model for generated 3D meshes. Includes NVFP4 FLUX.2 Klein 9B distilled diffusion weights, albedo and metallic-roughness LoRAs, VAE, and the ComfyUI runtime.",
		[
			new ModelPackageFile("ultratex", ModelCatalog.Flux2KleinDiffusion, Gigabytes(5.4)),
			new ModelPackageFile("ultratex", ModelCatalog.UltraTexAlbedoLora, Gigabytes(0.4)),
			new ModelPackageFile("ultratex", ModelCatalog.UltraTexMetallicRoughnessLora, Gigabytes(0.5)),
			new ModelPackageFile("ultratex", ModelCatalog.UltraTexVae, Gigabytes(0.3)),
			new ModelPackageFile("ultratex", ModelCatalog.UltraTexEmptyPrompt, Megabyte)
		],
		null,
		PythonModelEnvironment.ComfyUiEnvironmentId,
		ComfyUiEnvironmentSize);

	private static readonly ModelPackage Gemma4Package = new(
		Gemma4Id,
		"Gemma 4 E2B",
		"Text and vision model for prompt enhancement and tagging. Includes Gemma 4 E2B INT8 ConvRot weights and the ComfyUI runtime.",
		[new ModelPackageFile("gemma4", ModelCatalog.Gemma4TextEncoder, Gigabytes(4.85))],
		null,
		PythonModelEnvironment.ComfyUiEnvironmentId,
		ComfyUiEnvironmentSize);

	private static readonly ModelPackage StableAudioSfxPackage = new(
		StableAudioSfxId,
		"Stable Audio 3 SFX",
		"Local sound effect generation model. Includes Stable Audio 3 Small SFX weights, the T5Gemma text encoder, and the ComfyUI runtime.",
		[
			new ModelPackageFile("stable-audio-3", ModelCatalog.StableAudioSfx, Gigabytes(2.1)),
			new ModelPackageFile("stable-audio-3", ModelCatalog.StableAudioTextEncoder, Gigabytes(1.1))
		],
		null,
		PythonModelEnvironment.ComfyUiEnvironmentId,
		ComfyUiEnvironmentSize);

	private static readonly ModelPackage StableAudioMusicPackage = new(
		StableAudioMusicId,
		"Stable Audio 3 Music",
		"Local music generation model. Includes Stable Audio 3 Medium weights, the T5Gemma text encoder, and the ComfyUI runtime.",
		[
			new ModelPackageFile("stable-audio-3", ModelCatalog.StableAudioMusic, Gigabytes(8.6)),
			new ModelPackageFile("stable-audio-3", ModelCatalog.StableAudioTextEncoder, Gigabytes(1.1))
		],
		null,
		PythonModelEnvironment.ComfyUiEnvironmentId,
		ComfyUiEnvironmentSize);

	private static readonly ModelPackage Qwen3TtsVoiceDesignPackage = new(
		Qwen3TtsVoiceDesignId,
		"Qwen3 TTS VoiceDesign",
		"Local text-to-speech model for voiced lines. Includes Qwen3 TTS VoiceDesign weights, tokenizer files, and the ComfyUI runtime.",
		BuildQwen3TtsPackageFiles(ModelCatalog.Qwen3TtsVoiceDesignFiles, 3.58),
		null,
		PythonModelEnvironment.ComfyUiEnvironmentId,
		ComfyUiEnvironmentSize);

	private static readonly ModelPackage Qwen3TtsBasePackage = new(
		Qwen3TtsBaseId,
		"Qwen3 TTS Base",
		"Local voice-cloning text-to-speech model. Includes Qwen3 TTS Base weights, tokenizer files, and the ComfyUI runtime.",
		BuildQwen3TtsPackageFiles(ModelCatalog.Qwen3TtsBaseFiles, 3.60),
		null,
		PythonModelEnvironment.ComfyUiEnvironmentId,
		ComfyUiEnvironmentSize);

	private static IReadOnlyList<ModelPackageFile> BuildQwen3TtsPackageFiles(IReadOnlyList<HuggingFaceFile> modelFiles, double modelSizeGigabytes)
	{
		var files = new List<ModelPackageFile>();
		foreach (HuggingFaceFile file in modelFiles)
		{
			long size = file.LocalName.EndsWith("/model.safetensors", StringComparison.Ordinal)
				? file.LocalName.EndsWith("/speech_tokenizer/model.safetensors", StringComparison.Ordinal)
					? Gigabytes(0.64)
					: Gigabytes(modelSizeGigabytes)
				: Megabytes(4);
			files.Add(new ModelPackageFile("qwen3-tts", file, size));
		}
		foreach (HuggingFaceFile file in ModelCatalog.Qwen3TtsTokenizerFiles)
		{
			long size = file.LocalName.EndsWith("/model.safetensors", StringComparison.Ordinal) ? Gigabytes(0.64) : Megabytes(1);
			files.Add(new ModelPackageFile("qwen3-tts", file, size));
		}
		return files;
	}

	public static ModelPackage Get(string packageId)
	{
		return packageId switch
		{
			Flux2KleinId => Flux2KleinPackage,
			QwenImage21Id => QwenImage21Package,
			Ben3Id => Ben3Package,
			Hunyuan3DId => Hunyuan3DPackage,
			UltraTexId => UltraTexPackage,
			Gemma4Id => Gemma4Package,
			StableAudioSfxId => StableAudioSfxPackage,
			StableAudioMusicId => StableAudioMusicPackage,
			Qwen3TtsVoiceDesignId => Qwen3TtsVoiceDesignPackage,
			Qwen3TtsBaseId => Qwen3TtsBasePackage,
			_ => throw new ArgumentException($"Unknown model package: {packageId}", nameof(packageId))
		};
	}

	private static long Gigabytes(double gigabytes) => (long)(gigabytes * Gigabyte);
	private static long Megabytes(double megabytes) => (long)(megabytes * Megabyte);
}
