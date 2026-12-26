using System.Text.Json.Nodes;

namespace Realm.Shared.Generation;

public enum AudioModelKind
{
	Sfx,
	Music
}

public record AudioGenerationRequest(
	AudioModelKind Kind,
	string Prompt,
	string OutputPath,
	double DurationSeconds = 5,
	int Steps = 8,
	double GuidanceScale = 1.0,
	long Seed = -1,
	string? NegativePrompt = "low quality, average quality, noise, distortion",
	string? Backend = null);

public enum VoiceModelKind
{
	VoiceDesign,
	Base
}

public record VoiceGenerationRequest(
	VoiceModelKind Kind,
	string Text,
	string OutputPath,
	string? Instruction = null,
	string? VoiceReferencePath = null,
	string? ReferenceText = null,
	string Language = "English",
	long Seed = -1,
	string? Backend = null);

public static class StableAudio3Model
{
	public const string ModelId = "stable-audio-3";

	public static int RecommendedVramMegabytes(AudioModelKind kind) => kind == AudioModelKind.Music ? 8192 : 4096;

	public static string ResolveTool(Action<string>? log = null)
	{
		string? overridePath = ModelStore.ResolveExecutableOverride("AUDIOCPP_SERVER_PATH");
		if (!string.IsNullOrWhiteSpace(overridePath)) return overridePath;
		return ModelStore.ResolveToolPath("audio-cpp", ModelCatalog.AudioCppExecutableName);
	}

	public static GenerationResult Generate(AudioGenerationRequest request, Action<string>? log = null)
	{
		if (string.IsNullOrWhiteSpace(request.Prompt))
		{
			return new GenerationResult(false, Error: "Prompt is empty.");
		}

		try
		{
			string packageId = request.Kind == AudioModelKind.Music
				? ModelPackageCatalog.StableAudioMusicId
				: ModelPackageCatalog.StableAudioSfxId;
			ModelStore.EnsureModelPackage(packageId, log);
			HuggingFaceFile modelFile = request.Kind == AudioModelKind.Music ? ModelCatalog.StableAudioMusic : ModelCatalog.StableAudioSfx;
			string modelPath = ModelStore.ModelFilePath(ModelId, modelFile);
			string toolPath = ResolveTool(log);

			var fields = new JsonObject
			{
				["text"] = request.Prompt,
				["duration_seconds"] = request.DurationSeconds,
				["num_inference_steps"] = request.Steps,
				["guidance_scale"] = request.GuidanceScale
			};
			if (request.Seed >= 0) fields["seed"] = request.Seed;
			if (!string.IsNullOrWhiteSpace(request.NegativePrompt))
			{
				fields["options"] = new JsonObject
				{
					["negative_prompt"] = request.NegativePrompt
				};
			}

			GenerationResult result = AudioCppServer.RunTask(
				toolPath,
				modelPath,
				"stable_audio",
				"gen",
				"stable_audio",
				request.Backend,
				fields,
				request.OutputPath,
				log);
			if (result.Success && !ModelStore.IsFileReady(request.OutputPath))
			{
				return new GenerationResult(false, Error: $"Output audio was not created: {request.OutputPath}");
			}

			return result;
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}
}

public static class Qwen3TtsModel
{
	public const string ModelId = "qwen3-tts";
	public const int RecommendedVramMegabytes = 6144;

	public static string ResolveTool(Action<string>? log = null)
	{
		return StableAudio3Model.ResolveTool(log);
	}

	public static GenerationResult GenerateSpeech(VoiceGenerationRequest request, Action<string>? log = null)
	{
		if (string.IsNullOrWhiteSpace(request.Text))
		{
			return new GenerationResult(false, Error: "Text is empty.");
		}

		if (request.Kind == VoiceModelKind.Base && (string.IsNullOrWhiteSpace(request.VoiceReferencePath) || !File.Exists(request.VoiceReferencePath)))
		{
			return new GenerationResult(false, Error: "Base voice model needs an existing voice reference WAV file.");
		}

		try
		{
			string packageId = request.Kind == VoiceModelKind.VoiceDesign
				? ModelPackageCatalog.Qwen3TtsVoiceDesignId
				: ModelPackageCatalog.Qwen3TtsBaseId;
			ModelStore.EnsureModelPackage(packageId, log);
			HuggingFaceFile modelFile = request.Kind == VoiceModelKind.VoiceDesign ? ModelCatalog.Qwen3TtsVoiceDesign : ModelCatalog.Qwen3TtsBase;
			string modelPath = ModelStore.ModelFilePath(ModelId, modelFile);
			string toolPath = ResolveTool(log);

			var fields = new JsonObject
			{
				["text"] = request.Text,
				["language"] = request.Language
			};
			if (request.Kind == VoiceModelKind.VoiceDesign)
			{
				fields["instruct"] = string.IsNullOrWhiteSpace(request.Instruction) ? "A clear, natural voice." : request.Instruction;
			}
			else
			{
				fields["voice_ref"] = Path.GetFullPath(request.VoiceReferencePath!);
				if (!string.IsNullOrWhiteSpace(request.ReferenceText)) fields["reference_text"] = request.ReferenceText;
			}

			if (request.Seed >= 0) fields["seed"] = request.Seed;

			GenerationResult result = AudioCppServer.RunTask(
				toolPath,
				modelPath,
				"qwen3_tts",
				request.Kind == VoiceModelKind.VoiceDesign ? "vdes" : "tts",
				"qwen3_tts",
				request.Backend,
				fields,
				request.OutputPath,
				log);
			if (result.Success && !ModelStore.IsFileReady(request.OutputPath))
			{
				return new GenerationResult(false, Error: $"Output speech was not created: {request.OutputPath}");
			}

			return result;
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}
}
