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
			ModelPackageCatalog.Flux2KleinId => TranslationServer.Translate("Image generation model for AI assets. Includes FLUX.2 Klein diffusion weights, Qwen3-4B text encoder, VAE, and the stable-diffusion.cpp runtime."),
			ModelPackageCatalog.QwenImage21Id => TranslationServer.Translate("Relighting model for 3D asset generation. Includes Qwen-Image 2.1 diffusion weights, vision-language encoder, VAE, and the stable-diffusion.cpp runtime."),
			ModelPackageCatalog.Ben3Id => TranslationServer.Translate("Background removal model used to create clean cutouts for 2D and 3D assets. Includes the BEN3 weights and its Python environment."),
			ModelPackageCatalog.Hunyuan3DId => TranslationServer.Translate("Image-to-3D mesh generation model. Includes Hunyuan3D-2mini Turbo weights and its Python environment."),
			ModelPackageCatalog.UltraTexId => TranslationServer.Translate("Texture painting model for generated 3D meshes. Includes UltraTex diffusion weights, LoRAs, VAE, and its Python environment."),
			ModelPackageCatalog.StableAudioSfxId => TranslationServer.Translate("Local sound effect generation model. Includes Stable Audio 3 Small SFX weights and the audio.cpp runtime."),
			ModelPackageCatalog.StableAudioMusicId => TranslationServer.Translate("Local music generation model. Includes Stable Audio 3 Medium weights and the audio.cpp runtime."),
			ModelPackageCatalog.Qwen3TtsVoiceDesignId => TranslationServer.Translate("Local text-to-speech model for voiced lines. Includes Qwen3 TTS VoiceDesign weights and the audio.cpp runtime."),
			ModelPackageCatalog.Qwen3TtsBaseId => TranslationServer.Translate("Local voice-cloning text-to-speech model. Includes Qwen3 TTS Base weights and the audio.cpp runtime."),
			_ => fallbackDescription
		};
	}
}
