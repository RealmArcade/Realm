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
	public const string Ben3Id = "ben3";
	public const string Trellis2TurboId = "trellis2-turbo";
	public const string GameAssetTexId = "gameasset-tex-4b";
	public const string SuperMatId = "supermat";
	public const string Gemma4Id = "gemma4";
	public const string StableAudioSfxId = "stable-audio-3-sfx";
	public const string StableAudioMusicId = "stable-audio-3-music";
	public const string Qwen3TtsVoiceDesignId = "qwen3-tts-voicedesign";
	public const string Qwen3TtsBaseId = "qwen3-tts-base";
	public const string ChimeraAnimationId = "chimera-animation";

	private const long Megabyte = 1024L * 1024L;
	private const long Gigabyte = 1024L * Megabyte;

	private static readonly long ComfyUiEnvironmentSize = Gigabytes(6.0);

	private static readonly ModelPackage ChimeraAnimationPackage = new(
		ChimeraAnimationId,
		"Chimera Animation",
		"Prompt-driven skeletal animation for rigged creatures and characters. Includes LTX-2.5 NVFP4 video diffusion, Gemma 4 12B INT8 ConvRot and Qwen3.8 27B text encoders, both LTX VAEs, the Chimera ComfyUI nodes, and the ComfyUI runtime. LTX-2.5 requires accepting the Lightricks community license on Hugging Face.",
		[
			new ModelPackageFile("ltx-2.5", ModelCatalog.Ltx25Transformer, Gigabytes(13.5)),
			new ModelPackageFile("ltx-2.5", ModelCatalog.Ltx25VideoVae, Gigabytes(0.9)),
			new ModelPackageFile("ltx-2.5", ModelCatalog.Ltx25AudioVae, Gigabytes(0.4)),
			new ModelPackageFile("ltx-2.5", ModelCatalog.Ltx25TextEncoder, Gigabytes(12.0)),
			new ModelPackageFile("qwen3.8", ModelCatalog.Qwen38TextEncoder, Gigabytes(16.0))
		],
		null,
		PythonModelEnvironment.ComfyUiEnvironmentId,
		ComfyUiEnvironmentSize);

	private static readonly ModelPackage Flux2KleinPackage = new(
		Flux2KleinId,
		"FLUX.2 Klein 4B",
		"Image generation model for AI assets. Includes NVFP4 FLUX.2 Klein diffusion weights, FP4 Qwen3-4B text encoder, VAE, and the ComfyUI runtime.",
		[
			new ModelPackageFile("flux2-klein-4b", ModelCatalog.Flux2KleinDiffusion, Gigabytes(2.3)),
			new ModelPackageFile("qwen3-4b", ModelCatalog.Flux2KleinTextEncoder, Gigabytes(3.6)),
			new ModelPackageFile("flux2-vae", ModelCatalog.Flux2Vae, Gigabytes(0.4))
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

	private static readonly ModelPackage Trellis2TurboPackage = new(
		Trellis2TurboId,
		"TRELLIS.2 Turbo",
		"Image-to-3D mesh generation model. Includes the single-file TRELLIS.2 Turbo INT8 ConvRot ComfyUI checkpoint, the shape VAE, the DINOv3 vision encoder, and the ComfyUI runtime.",
		[
			new ModelPackageFile("trellis2-turbo", ModelCatalog.Trellis2TurboWeights, Gigabytes(4.9)),
			new ModelPackageFile("trellis2-turbo", ModelCatalog.Trellis2ShapeVae, Gigabytes(1.02)),
			new ModelPackageFile("trellis2-turbo", ModelCatalog.Trellis2VisionEncoder, Gigabytes(1.13))
		],
		null,
		PythonModelEnvironment.ComfyUiEnvironmentId,
		ComfyUiEnvironmentSize);

	private static readonly ModelPackage GameAssetTexPackage = new(
		GameAssetTexId,
		"GameAsset-Tex 4B",
		"Texture painting model for generated 3D meshes. Includes NVFP4 FLUX.2 Klein diffusion weights, the GameAsset-Tex LoRA and decoder, VAE, empty conditioning, and the ComfyUI runtime.",
		[
			new ModelPackageFile("flux2-klein-4b", ModelCatalog.Flux2KleinDiffusion, Gigabytes(2.3)),
			new ModelPackageFile("ultratex", ModelCatalog.GameAssetTexLora, Gigabytes(1.4)),
			new ModelPackageFile("ultratex", ModelCatalog.GameAssetTexDecoder, Gigabytes(0.1)),
			new ModelPackageFile("ultratex", ModelCatalog.GameAssetTexEmptyConditioning, Megabyte),
			new ModelPackageFile("flux2-vae", ModelCatalog.Flux2Vae, Gigabytes(0.4))
		],
		null,
		PythonModelEnvironment.ComfyUiEnvironmentId,
		ComfyUiEnvironmentSize);

	private static readonly ModelPackage SuperMatPackage = new(
		SuperMatId,
		"SuperMat",
		"Material estimation model for converting photorealistic references into PBR maps. Includes the SuperMat checkpoint, Stable Diffusion 2.1 base weights, and the ComfyUI runtime.",
		BuildSuperMatPackageFiles(),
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

	private static IReadOnlyList<ModelPackageFile> BuildSuperMatPackageFiles()
	{
		var files = new List<ModelPackageFile>
		{
			new(SuperMatId, ModelCatalog.SuperMatCheckpoint, Gigabytes(3.30))
		};
		foreach (HuggingFaceFile file in ModelCatalog.SuperMatBaseFiles)
		{
			long size = file.LocalName switch
			{
				"unet/diffusion_pytorch_model.fp16.safetensors" => Gigabytes(1.61),
				"vae/diffusion_pytorch_model.fp16.safetensors" => Gigabytes(0.16),
				"text_encoder/model.fp16.safetensors" => Gigabytes(0.64),
				"tokenizer/vocab.json" or "tokenizer/merges.txt" => Megabytes(1),
				_ => 64 * 1024
			};
			files.Add(new ModelPackageFile(ModelCatalog.SuperMatBaseDirectoryId, file, size));
		}
		return files;
	}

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
			Ben3Id => Ben3Package,
			Trellis2TurboId => Trellis2TurboPackage,
			GameAssetTexId => GameAssetTexPackage,
			SuperMatId => SuperMatPackage,
			Gemma4Id => Gemma4Package,
			StableAudioSfxId => StableAudioSfxPackage,
			StableAudioMusicId => StableAudioMusicPackage,
			Qwen3TtsVoiceDesignId => Qwen3TtsVoiceDesignPackage,
			Qwen3TtsBaseId => Qwen3TtsBasePackage,
			ChimeraAnimationId => ChimeraAnimationPackage,
			_ => throw new ArgumentException($"Unknown model package: {packageId}", nameof(packageId))
		};
	}

	private static long Gigabytes(double gigabytes) => (long)(gigabytes * Gigabyte);
	private static long Megabytes(double megabytes) => (long)(megabytes * Megabyte);
}
