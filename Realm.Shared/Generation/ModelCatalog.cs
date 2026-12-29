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
		"black-forest-labs/FLUX.2-klein-9b-nvfp4",
		"fc37b45e6c3a8c525b92c1c304a4411f97b37d90",
		"flux-2-klein-9b-nvfp4.safetensors",
		"diffusion_models/flux-2-klein-9b-nvfp4.safetensors");

	public static readonly HuggingFaceFile Flux2KleinTextEncoder = new(
		"Comfy-Org/Flux-2-Klein-9B",
		"1138ce884c8e977cdacacbe779784fec4426bb3f",
		"split_files/text_encoders/qwen_3_8b_fp4mixed.safetensors",
		"qwen_3_8b_fp4mixed.safetensors");

	public static readonly HuggingFaceFile Flux2Vae = new(
		"Comfy-Org/Flux-2-Klein-9B",
		"1138ce884c8e977cdacacbe779784fec4426bb3f",
		"split_files/vae/flux2-vae.safetensors",
		"flux2-vae.safetensors");

	public static readonly HuggingFaceFile QwenImage21Diffusion = new(
		"BennyDaBall/Qwen-Image-2.1-Turbo-NVFP4",
		"6ad5f127e6fc3dd147bed13f7f8c3948821af6d5",
		"diffusion_models/qwen_image_2.1_turbo_nvfp4_BdB_SR.safetensors",
		"qwen_image_2.1_turbo_nvfp4_BdB_SR.safetensors");

	public static readonly HuggingFaceFile QwenImage21TextEncoder = new(
		"BennyDaBall/Qwen-Image-2.1-Turbo-NVFP4",
		"6ad5f127e6fc3dd147bed13f7f8c3948821af6d5",
		"text_encoders/qwen3vl_8b_turbo_nvfp4.safetensors",
		"qwen3vl_8b_turbo_nvfp4.safetensors");

	public static readonly HuggingFaceFile QwenImage21Vae = new(
		"Comfy-Org/Qwen-Image-2.1",
		"aacf31a6d48e707f352ecba714cee0680da3479b",
		"vae/qwen_image_2.1_vae_bf16.safetensors",
		"qwen_image_2.1_vae_bf16.safetensors");

	public static readonly HuggingFaceFile Ben3Weights = new(
		"StudioYebisu-ship-it/BEN3-safetensors-ComfyUI",
		"43fbcc33bf6ccca8a71b661d478b3319240a4f8b",
		"ben3_fp16.safetensors",
		"ben3_fp16.safetensors");

	public static readonly HuggingFaceFile Hunyuan3DWeights = new(
		"tencent/Hunyuan3D-2mini",
		"f90a0f7df7d5e6f71109cf333f6a95a0ae3194a6",
		"hunyuan3d-dit-v2-mini-turbo/model.fp16.safetensors",
		"hunyuan3d-dit-v2-mini-turbo.safetensors");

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

	public static readonly HuggingFaceFile UltraTexAlbedoLora = new(
		"Comfy-Org/UltraTex",
		"42368baa82740df7888146a94989eb9f566651bd",
		"loras/ultratex_flux2_klein_9b_albedo_lora_bf16.safetensors",
		"loras/ultratex_flux2_klein_9b_albedo_lora_bf16.safetensors");

	public static readonly HuggingFaceFile UltraTexMetallicRoughnessLora = new(
		"Comfy-Org/UltraTex",
		"42368baa82740df7888146a94989eb9f566651bd",
		"loras/ultratex_flux2_klein_9b_metallic_roughness_lora_bf16.safetensors",
		"loras/ultratex_flux2_klein_9b_metallic_roughness_lora_bf16.safetensors");

	public static readonly HuggingFaceFile UltraTexVae = new(
		"Comfy-Org/UltraTex",
		"42368baa82740df7888146a94989eb9f566651bd",
		"vae/ultratex_flux2_vae_fp32.safetensors",
		"vae/ultratex_flux2_vae_fp32.safetensors");

	public static readonly HuggingFaceFile UltraTexEmptyPrompt = new(
		"Comfy-Org/UltraTex",
		"42368baa82740df7888146a94989eb9f566651bd",
		"embeddings/flux-2-klein-9b_empty_prompt.safetensors",
		"embeddings/flux-2-klein-9b_empty_prompt.safetensors");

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
