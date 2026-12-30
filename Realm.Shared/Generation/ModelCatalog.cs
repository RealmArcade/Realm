// Model selection priority for every ComfyUI workflow stage:
// 1. NVFP4
// 2. INT8 ConvRot
// 3. FP8
// 4. FP16
// 5. GGUF Q8_0
// 6. FP32
// Use the highest-priority model file that passes the development test.
// Use one model file per model with no fallback, and download models only from HuggingFace.
// Switch to MXFP4 once ComfyUI has native support for it.
namespace Realm.Shared.Generation;

public static class ModelCatalog
{
	public static readonly HuggingFaceFile Flux2KleinDiffusion = new(
		"black-forest-labs/FLUX.2-klein-4b-nvfp4",
		"1db2b2f776c24b76f1122e5f69ab1949fc620068",
		"flux-2-klein-4b-nvfp4.safetensors",
		"flux-2-klein-4b-nvfp4.safetensors");

	public static readonly HuggingFaceFile Flux2KleinTextEncoder = new(
		"Comfy-Org/Flux-2-Klein-4B",
		"5b3abca5c0dc1ecd4eaf3340868d09063fc1c965",
		"split_files/text_encoders/qwen_3_4b_fp4_flux2.safetensors",
		"qwen_3_4b_fp4_flux2.safetensors");

	public static readonly HuggingFaceFile Flux2Vae = new(
		"Comfy-Org/Flux-2-Klein-4B",
		"5b3abca5c0dc1ecd4eaf3340868d09063fc1c965",
		"split_files/vae/flux2-vae.safetensors",
		"flux2-vae.safetensors");

	public static readonly HuggingFaceFile Ben3Weights = new(
		"StudioYebisu-ship-it/BEN3-safetensors-ComfyUI",
		"43fbcc33bf6ccca8a71b661d478b3319240a4f8b",
		"ben3_fp16.safetensors",
		"ben3_fp16.safetensors");

	public static readonly HuggingFaceFile Trellis2TurboWeights = new(
		"voyager-so/TRELLIS.2-Turbo",
		"8e7a565b9d7f931e77b329bf21daf916c1763485",
		"comfyui/trellis_2_turbo_int8_convrot.safetensors",
		"trellis_2_turbo_int8_convrot.safetensors");

	public static readonly HuggingFaceFile Trellis2ShapeVae = new(
		"Comfy-Org/TRELLIS.2",
		"430a9d09b2416687018c8fe8edced2ad4858a439",
		"vae/trellis_2_shape_vae_bf16.safetensors",
		"trellis_2_shape_vae_bf16.safetensors");

	public static readonly HuggingFaceFile Trellis2VisionEncoder = new(
		"Comfy-Org/TRELLIS.2",
		"430a9d09b2416687018c8fe8edced2ad4858a439",
		"clip_vision/dino_v3_vit_l.safetensors",
		"dino_v3_vit_l.safetensors");

	public static readonly HuggingFaceFile Gemma4TextEncoder = new(
		"Comfy-Org/gemma-4",
		"63d0f7c476756b88910170c1df75e2384ea1af31",
		"text_encoders/gemma4_e2b_it_int8_convrot.safetensors",
		"gemma4_e2b_it_int8_convrot.safetensors");

	public static readonly HuggingFaceFile StableAudioSfx = new(
		"Comfy-Org/stable-audio-3",
		"75aad8836271cb5a5123fb58304fae5d3bb4b0f9",
		"checkpoints/stable_audio_3_small_sfx.safetensors",
		"stable_audio_3_small_sfx.safetensors");

	public static readonly HuggingFaceFile StableAudioMusic = new(
		"Comfy-Org/stable-audio-3",
		"75aad8836271cb5a5123fb58304fae5d3bb4b0f9",
		"checkpoints/stable_audio_3_medium.safetensors",
		"stable_audio_3_medium.safetensors");

	public static readonly HuggingFaceFile StableAudioTextEncoder = new(
		"Comfy-Org/stable-audio-3",
		"75aad8836271cb5a5123fb58304fae5d3bb4b0f9",
		"text_encoders/t5gemma_b_b_ul2.safetensors",
		"t5gemma_b_b_ul2.safetensors");

	public static readonly HuggingFaceFile GameAssetTexLora = new(
		"GameAsset-dev/GameAsset-Tex-4B",
		"9aee3611cb70d55a79745618b7d938d7bd2a9a87",
		"comfyui/gameasset_tex_4b_lora_comfy.safetensors",
		"loras/gameasset_tex_4b_lora_comfy.safetensors");

	public static readonly HuggingFaceFile GameAssetTexDecoder = new(
		"GameAsset-dev/GameAsset-Tex-4B",
		"9aee3611cb70d55a79745618b7d938d7bd2a9a87",
		"vae/gameasset_tex_4b_decoder.pt",
		"gameasset_tex_4b_decoder.pt");

	public static readonly HuggingFaceFile GameAssetTexEmptyConditioning = new(
		"GameAsset-dev/GameAsset-Tex-4B",
		"9aee3611cb70d55a79745618b7d938d7bd2a9a87",
		"comfyui/empty_pos_4b.pt",
		"empty_pos_4b.pt");

	public static readonly HuggingFaceFile Ltx25Transformer = new(
		"Lightricks/LTX-2.5",
		"69ecadd4932572caf956135d41cbcdbd697aa442",
		"diffusion_models/ltx-2.5-22b-distilled-transformer-nvfp4.safetensors",
		"ltx-2.5-22b-distilled-transformer-nvfp4.safetensors");

	public static readonly HuggingFaceFile Ltx25VideoVae = new(
		"Lightricks/LTX-2.5",
		"69ecadd4932572caf956135d41cbcdbd697aa442",
		"vae/ltx-2.5-video-vae-bf16.safetensors",
		"ltx-2.5-video-vae-bf16.safetensors");

	public static readonly HuggingFaceFile Ltx25AudioVae = new(
		"Lightricks/LTX-2.5",
		"69ecadd4932572caf956135d41cbcdbd697aa442",
		"vae/ltx-2.5-audio-vae-bf16.safetensors",
		"ltx-2.5-audio-vae-bf16.safetensors");

	public static readonly HuggingFaceFile Ltx25TextEncoder = new(
		"Lightricks/LTX-2.5",
		"69ecadd4932572caf956135d41cbcdbd697aa442",
		"text_encoders/gemma4-12b-with-proj-ltx-2.5-comfy-int8-convrot.safetensors",
		"gemma4-12b-with-proj-ltx-2.5-comfy-int8-convrot.safetensors");

	public static readonly HuggingFaceFile Qwen38TextEncoder = new(
		"Comfy-Org/Qwen3.8-27B",
		"a5cd28c6adbf5e84d2367db27ce7ca8ba136b003",
		"text_encoders/qwen3.8_27b_w4a8.safetensors",
		"qwen3.8_27b_w4a8.safetensors");

	public const string SuperMatBaseDirectoryId = "supermat-sd21";

	public static readonly HuggingFaceFile SuperMatCheckpoint = new(
		"oyiya/SuperMat",
		"91ffb8edaf259a1e5bbcbcd53b702ad44d70b709",
		"supermat.pth",
		"supermat.pth");

	public static readonly IReadOnlyList<HuggingFaceFile> SuperMatBaseFiles = BuildSuperMatBaseFiles();

	public static readonly IReadOnlyList<HuggingFaceFile> Qwen3TtsVoiceDesignFiles = BuildQwen3TtsFiles(
		"Qwen/Qwen3-TTS-12Hz-1.7B-VoiceDesign",
		"5ecdb67327fd37bb2e042aab12ff7391903235d3",
		"Qwen3-TTS-12Hz-1.7B-VoiceDesign");

	public static readonly IReadOnlyList<HuggingFaceFile> Qwen3TtsBaseFiles = BuildQwen3TtsFiles(
		"Qwen/Qwen3-TTS-12Hz-1.7B-Base",
		"fd4b254389122332181a7c3db7f27e918eec64e3",
		"Qwen3-TTS-12Hz-1.7B-Base");

	public static readonly IReadOnlyList<HuggingFaceFile> Qwen3TtsTokenizerFiles =
	[
		new("Qwen/Qwen3-TTS-Tokenizer-12Hz", "7dd38ad4e9bad454aae9cd937d0cd577604fe229", "config.json", "Qwen3-TTS-Tokenizer-12Hz/config.json"),
		new("Qwen/Qwen3-TTS-Tokenizer-12Hz", "7dd38ad4e9bad454aae9cd937d0cd577604fe229", "configuration.json", "Qwen3-TTS-Tokenizer-12Hz/configuration.json"),
		new("Qwen/Qwen3-TTS-Tokenizer-12Hz", "7dd38ad4e9bad454aae9cd937d0cd577604fe229", "model.safetensors", "Qwen3-TTS-Tokenizer-12Hz/model.safetensors"),
		new("Qwen/Qwen3-TTS-Tokenizer-12Hz", "7dd38ad4e9bad454aae9cd937d0cd577604fe229", "preprocessor_config.json", "Qwen3-TTS-Tokenizer-12Hz/preprocessor_config.json")
	];

	private static IReadOnlyList<HuggingFaceFile> BuildSuperMatBaseFiles()
	{
		const string repository = "sd2-community/stable-diffusion-2-1";
		const string revision = "bb2154823665391b4fb29b0b9cf82a198964ee05";
		string[] names =
		[
			"feature_extractor/preprocessor_config.json",
			"model_index.json",
			"scheduler/scheduler_config.json",
			"text_encoder/config.json",
			"text_encoder/model.fp16.safetensors",
			"tokenizer/merges.txt",
			"tokenizer/special_tokens_map.json",
			"tokenizer/tokenizer_config.json",
			"tokenizer/vocab.json",
			"unet/config.json",
			"unet/diffusion_pytorch_model.fp16.safetensors",
			"vae/config.json",
			"vae/diffusion_pytorch_model.fp16.safetensors"
		];
		return names.Select(name => new HuggingFaceFile(repository, revision, name, name)).ToList();
	}

	private static IReadOnlyList<HuggingFaceFile> BuildQwen3TtsFiles(string repo, string revision, string folder)
	{
		string[] names =
		[
			"config.json",
			"generation_config.json",
			"merges.txt",
			"model.safetensors",
			"preprocessor_config.json",
			"speech_tokenizer/config.json",
			"speech_tokenizer/configuration.json",
			"speech_tokenizer/model.safetensors",
			"speech_tokenizer/preprocessor_config.json",
			"tokenizer_config.json",
			"vocab.json"
		];
		return names.Select(name => new HuggingFaceFile(repo, revision, name, $"{folder}/{name}")).ToList();
	}
}
