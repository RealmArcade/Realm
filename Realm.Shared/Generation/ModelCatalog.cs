using System.Runtime.InteropServices;

namespace Realm.Shared.Generation;

public static class ModelCatalog
{
	public const string Gemma4OllamaModel = "gemma4:e4b-it-q4_K_M";
	public const string Gemma4HuggingFaceRepo = "unsloth/gemma-4-E4B-it-GGUF";

	public static readonly HuggingFaceFile Flux2KleinDiffusion = new(
		"unsloth/FLUX.2-klein-4B-GGUF",
		"a09d5bb51ac4000ccd9643d10e9db3ed14200508",
		"flux-2-klein-4b-Q4_K_M.gguf",
		"flux-2-klein-4b-Q4_K_M.gguf");

	public static readonly HuggingFaceFile Flux2KleinTextEncoder = new(
		"unsloth/Qwen3-4B-GGUF",
		"22c9fc8a8c7700b76a1789366280a6a5a1ad1120",
		"Qwen3-4B-Q4_K_M.gguf",
		"Qwen3-4B-Q4_K_M.gguf");

	public static readonly HuggingFaceFile Flux2Vae = new(
		"Comfy-Org/Flux-2-Dev",
		"9630c1b4b6e690497ae0c19bb6b1b35d4ebedcb7",
		"split_files/vae/flux2-vae.safetensors",
		"flux2-vae.safetensors");

	public static readonly HuggingFaceFile StableAudioSfx = new(
		"audio-cpp/audio.cpp-gguf",
		"b0cc520b36ebcf0434a97184224a670677379895",
		"Stable-Audio-3-Small-SFX-GGUF/stable-audio-3-small-sfx-q8_0.gguf",
		"stable-audio-3-small-sfx-q8_0.gguf");

	public static readonly HuggingFaceFile StableAudioMusic = new(
		"audio-cpp/audio.cpp-gguf",
		"b0cc520b36ebcf0434a97184224a670677379895",
		"Stable-Audio-3-Medium-GGUF/stable-audio-3-medium-q8_0.gguf",
		"stable-audio-3-medium-q8_0.gguf");

	public static readonly HuggingFaceFile Qwen3TtsVoiceDesign = new(
		"audio-cpp/audio.cpp-gguf",
		"b0cc520b36ebcf0434a97184224a670677379895",
		"Qwen3-TTS-12Hz-1.7B-VoiceDesign-GGUF/qwen3-tts-12hz-1.7b-voicedesign-q8_0.gguf",
		"qwen3-tts-12hz-1.7b-voicedesign-q8_0.gguf");

	public static readonly HuggingFaceFile Qwen3TtsBase = new(
		"audio-cpp/audio.cpp-gguf",
		"b0cc520b36ebcf0434a97184224a670677379895",
		"Qwen3-TTS-12Hz-1.7B-Base-GGUF/qwen3-tts-12hz-1.7b-base-q8_0_v2.gguf",
		"qwen3-tts-12hz-1.7b-base-q8_0_v2.gguf");

	public static readonly HuggingFaceFile QwenImage21Diffusion = new(
		"unsloth/Qwen-Image-2.1-Turbo-GGUF",
		"bd53e520a64472adaff780da0b2f2d7eb1605e30",
		"qwen-image-2.1-turbo-Q4_K_M.gguf",
		"qwen-image-2.1-turbo-Q4_K_M.gguf");

	public static readonly HuggingFaceFile QwenImage21TextEncoder = new(
		"Qwen/Qwen3-VL-8B-Instruct-GGUF",
		"f982a07559d4a2f6c8744d840bf6fccab30eea96",
		"Qwen3VL-8B-Instruct-Q4_K_M.gguf",
		"Qwen3VL-8B-Instruct-Q4_K_M.gguf");

	public static readonly HuggingFaceFile QwenImage21VisionEncoder = new(
		"Qwen/Qwen3-VL-8B-Instruct-GGUF",
		"f982a07559d4a2f6c8744d840bf6fccab30eea96",
		"mmproj-Qwen3VL-8B-Instruct-F16.gguf",
		"mmproj-Qwen3VL-8B-Instruct-F16.gguf");

	public static readonly HuggingFaceFile QwenImage21Vae = new(
		"Comfy-Org/Qwen-Image-2.1",
		"aacf31a6d48e707f352ecba714cee0680da3479b",
		"vae/qwen_image_2.1_vae_bf16.safetensors",
		"qwen_image_2.1_vae_bf16.safetensors");

	public static readonly HuggingFaceFile Ben3Weights = new(
		"PramaLLC/BEN3",
		"65375e59851e9ce58ca5033bfa44f4ff75aa00d5",
		"ben3.safetensors",
		"ben3.safetensors");

	public static readonly HuggingFaceFile Hunyuan3DMiniTurboConfig = new(
		"tencent/Hunyuan3D-2mini",
		"f90a0f7df7d5e6f71109cf333f6a95a0ae3194a6",
		"hunyuan3d-dit-v2-mini-turbo/config.yaml",
		"hunyuan3d-dit-v2-mini-turbo/config.yaml");

	public static readonly HuggingFaceFile Hunyuan3DMiniTurboWeights = new(
		"tencent/Hunyuan3D-2mini",
		"f90a0f7df7d5e6f71109cf333f6a95a0ae3194a6",
		"hunyuan3d-dit-v2-mini-turbo/model.fp16.safetensors",
		"hunyuan3d-dit-v2-mini-turbo/model.fp16.safetensors");

	public static readonly HuggingFaceFile UltraTexDiffusion = new(
		"Comfy-Org/UltraTex",
		"42368baa82740df7888146a94989eb9f566651bd",
		"diffusion_models/flux-2-klein-base-9b_int8_convrot.safetensors",
		"diffusion_models/flux-2-klein-base-9b_int8_convrot.safetensors");

	public static readonly HuggingFaceFile UltraTexDistillLora = new(
		"Comfy-Org/UltraTex",
		"42368baa82740df7888146a94989eb9f566651bd",
		"loras/flux-2-klein-9b_distill_lora_avg_rank_345_bf16.safetensors",
		"loras/flux-2-klein-9b_distill_lora_avg_rank_345_bf16.safetensors");

	public static readonly HuggingFaceFile UltraTexAlbedoLora = new(
		"Comfy-Org/UltraTex",
		"42368baa82740df7888146a94989eb9f566651bd",
		"loras/ultratex_flux2_klein_9b_albedo_lora_bf16.safetensors",
		"loras/ultratex_flux2_klein_9b_albedo_lora_bf16.safetensors");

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

	private const string StableDiffusionRelease = "https://github.com/leejet/stable-diffusion.cpp/releases/download/master-1307-0a45f1e";
	private const string AudioCppRelease = "https://github.com/unslothai/audio.cpp/releases/download/v0.9.9-unsloth.2";

	public static string StableDiffusionExecutableName => OperatingSystem.IsWindows() ? "sd-cli.exe" : "sd-cli";

	public static IReadOnlyList<ToolArchive> StableDiffusionToolArchives()
	{
		if (OperatingSystem.IsWindows())
		{
			return
			[
				new ToolArchive($"{StableDiffusionRelease}/sd-master-0a45f1e-bin-win-cuda12-x64.zip", "sd-cli-win-cuda12.zip", MegabytesToBytes(430)),
				new ToolArchive($"{StableDiffusionRelease}/cudart-sd-bin-win-cu12-x64.zip", "cudart-win-cu12.zip", MegabytesToBytes(538))
			];
		}

		if (OperatingSystem.IsLinux())
		{
			return [new ToolArchive($"{StableDiffusionRelease}/sd-master-0a45f1e-bin-Linux-Ubuntu-24.04-x86_64-vulkan.zip", "sd-cli-linux-vulkan.zip", MegabytesToBytes(47))];
		}

		if (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
		{
			return [new ToolArchive($"{StableDiffusionRelease}/sd-master-0a45f1e-bin-Darwin-macOS-26.7.3-arm64.zip", "sd-cli-macos-arm64.zip", MegabytesToBytes(90))];
		}

		return [new ToolArchive($"{StableDiffusionRelease}/sd-master-0a45f1e-bin-win-cpu-x64.zip", "sd-cli-cpu.zip", MegabytesToBytes(80))];
	}

	public static string AudioCppExecutableName => OperatingSystem.IsWindows() ? "audiocpp_server.exe" : "audiocpp_server";

	public static IReadOnlyList<ToolArchive> AudioCppToolArchives()
	{
		if (OperatingSystem.IsWindows())
		{
			return
			[
				new ToolArchive($"{AudioCppRelease}/audio-v0.9.9-unsloth.2-bin-windows-x64-cuda12.zip", "audio-win-cuda12.zip", MegabytesToBytes(187)),
				new ToolArchive($"{AudioCppRelease}/audio-v0.9.9-unsloth.2-cudart-windows-x64-cuda12.zip", "audio-cudart-win-cuda12.zip", MegabytesToBytes(542))
			];
		}

		if (OperatingSystem.IsLinux())
		{
			return [new ToolArchive($"{AudioCppRelease}/audio-v0.9.9-unsloth.2-bin-ubuntu-x64-vulkan.tar.gz", "audio-linux-vulkan.tar.gz", MegabytesToBytes(58))];
		}

		if (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
		{
			return [new ToolArchive($"{AudioCppRelease}/audio-v0.9.9-unsloth.2-bin-macos-arm64-metal.tar.gz", "audio-macos-arm64-metal.tar.gz", MegabytesToBytes(70))];
		}

		return [new ToolArchive($"{AudioCppRelease}/audio-v0.9.9-unsloth.2-bin-macos-x64-metal.tar.gz", "audio-macos-x64-metal.tar.gz", MegabytesToBytes(75))];
	}

	private static long MegabytesToBytes(long megabytes) => megabytes * 1024L * 1024L;

	public static string AudioCppDefaultBackend
	{
		get
		{
			if (OperatingSystem.IsWindows()) return "cuda";
			if (OperatingSystem.IsLinux()) return "vulkan";
			return "metal";
		}
	}
}
