using System;
using Godot;
using Realm.Shared.Generation;

namespace Realm.Client.UI;

public partial class UIManager
{
	private void SubscribeModelDownloadRequests()
	{
		ModelStore.ModelDownloadRequested -= OnModelDownloadRequested;
		ModelStore.ModelDownloadRequested += OnModelDownloadRequested;
	}

	private void UnsubscribeModelDownloadRequests()
	{
		ModelStore.ModelDownloadRequested -= OnModelDownloadRequested;
	}

	private void OnModelDownloadRequested(ModelDownloadRequest request)
	{
		Callable.From(() => ShowModelDownloadConfirmation(request)).CallDeferred();
	}

	private void ShowModelDownloadConfirmation(ModelDownloadRequest request)
	{
		if (!GodotObject.IsInstanceValid(this) || !IsInsideTree())
		{
			request.Cancel();
			return;
		}

		string description = GetModelPackageDescription(request.PackageId, request.Description);
		string message = string.Format(
			TranslationServer.Translate("Download {0}?\n\nEstimated download size: {1}\n\n{2}"),
			request.DisplayName,
			request.FormattedEstimatedSize,
			description);

		ShowConfirmationDialog(
			message,
			onConfirm: request.Confirm,
			confirmText: TranslationServer.Translate("DOWNLOAD"),
			cancelText: TranslationServer.Translate("CANCEL"),
			onCancel: request.Cancel,
			titleOverride: TranslationServer.Translate("DOWNLOAD AI MODEL"),
			destructiveConfirm: false);
	}

	private static string GetModelPackageDescription(string packageId, string fallbackDescription)
	{
		return packageId switch
		{
			ModelPackageCatalog.Flux2KleinId => TranslationServer.Translate("Image generation model for AI assets. Includes NVFP4 FLUX.2 Klein diffusion weights, FP4 Qwen3-4B text encoder, VAE, and the ComfyUI runtime."),
			ModelPackageCatalog.Ben3Id => TranslationServer.Translate("Background removal model used to create clean cutouts for 2D and 3D assets. Includes the BEN3 ComfyUI weights and the ComfyUI runtime."),
			ModelPackageCatalog.Trellis2TurboId => TranslationServer.Translate("Image-to-3D mesh generation model. Includes the single-file TRELLIS.2 Turbo INT8 ConvRot ComfyUI checkpoint, the shape VAE, the DINOv3 vision encoder, and the ComfyUI runtime."),
			ModelPackageCatalog.GameAssetTexId => TranslationServer.Translate("Texture painting model for generated 3D meshes. Includes NVFP4 FLUX.2 Klein diffusion weights, the GameAsset-Tex LoRA and decoder, VAE, empty conditioning, and the ComfyUI runtime."),
			ModelPackageCatalog.SuperMatId => TranslationServer.Translate("Material estimation model for converting photorealistic references into PBR maps. Includes the SuperMat checkpoint, Stable Diffusion 2.1 base weights, and the ComfyUI runtime."),
			ModelPackageCatalog.Gemma4Id => TranslationServer.Translate("Text and vision model for prompt enhancement and tagging. Includes Gemma 4 E2B INT8 ConvRot weights and the ComfyUI runtime."),
			ModelPackageCatalog.StableAudioSfxId => TranslationServer.Translate("Local sound effect generation model. Includes Stable Audio 3 Small SFX weights, the T5Gemma text encoder, and the ComfyUI runtime."),
			ModelPackageCatalog.StableAudioMusicId => TranslationServer.Translate("Local music generation model. Includes Stable Audio 3 Medium weights, the T5Gemma text encoder, and the ComfyUI runtime."),
			ModelPackageCatalog.Qwen3TtsVoiceDesignId => TranslationServer.Translate("Local text-to-speech model for voiced lines. Includes Qwen3 TTS VoiceDesign weights, tokenizer files, and the ComfyUI runtime."),
			ModelPackageCatalog.Qwen3TtsBaseId => TranslationServer.Translate("Local voice-cloning text-to-speech model. Includes Qwen3 TTS Base weights, tokenizer files, and the ComfyUI runtime."),
			ModelPackageCatalog.ChimeraAnimationId => TranslationServer.Translate("Prompt-driven skeletal animation for rigged creatures and characters. Includes Wan 2.2 TI2V-5B NVFP4 4-step video diffusion, the Wan 2.2 VAE, the UMT5-XXL INT8 ConvRot text encoder, the Chimera ComfyUI nodes, and the ComfyUI runtime. Based on Wan 2.2 (Apache-2.0); the 4-step NVFP4 checkpoint is a community quantization by auswolf. NVFP4 requires an NVIDIA Blackwell GPU (RTX 50 series)."),
			_ => fallbackDescription
		};
	}
}
