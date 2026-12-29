using System.Globalization;
using Realm.Shared.Generation.Workflows;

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
			string fullOutputPath = Path.GetFullPath(request.OutputPath);
			string? outputDirectory = Path.GetDirectoryName(fullOutputPath);
			if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);

			long seed = request.Seed >= 0 ? request.Seed : Random.Shared.NextInt64(0, long.MaxValue);
			List<string> arguments =
			[
				"--kind", request.Kind == AudioModelKind.Music ? "music" : "sfx",
				"--prompt", request.Prompt,
				"--output", fullOutputPath,
				"--duration", request.DurationSeconds.ToString(CultureInfo.InvariantCulture),
				"--steps", request.Steps.ToString(),
				"--cfg", request.GuidanceScale.ToString(CultureInfo.InvariantCulture),
				"--seed", seed.ToString()
			];
			if (!string.IsNullOrWhiteSpace(request.NegativePrompt))
			{
				arguments.Add("--negative");
				arguments.Add(request.NegativePrompt);
			}

			GenerationResult result = ComfyUiRuntime.RunTask("stable_audio", arguments, log);
			if (!result.Success) return result;
			if (!ModelStore.IsFileReady(fullOutputPath))
			{
				return new GenerationResult(false, Error: $"Output audio was not created: {fullOutputPath}");
			}

			WorkflowIntermediateStore.CleanupComfyOutputSources(fullOutputPath);
			return new GenerationResult(true, fullOutputPath);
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
			string fullOutputPath = Path.GetFullPath(request.OutputPath);
			string? outputDirectory = Path.GetDirectoryName(fullOutputPath);
			if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);

			long seed = request.Seed >= 0 ? request.Seed : Random.Shared.NextInt64(0, long.MaxValue);
			List<string> arguments =
			[
				"--kind", request.Kind == VoiceModelKind.VoiceDesign ? "voicedesign" : "base",
				"--text", request.Text,
				"--output", fullOutputPath,
				"--language", request.Language,
				"--seed", seed.ToString()
			];
			if (request.Kind == VoiceModelKind.VoiceDesign)
			{
				string instruction = string.IsNullOrWhiteSpace(request.Instruction) ? "A clear, natural voice." : request.Instruction;
				arguments.Add("--instruction");
				arguments.Add(instruction);
			}
			else
			{
				arguments.Add("--voice-ref");
				arguments.Add(Path.GetFullPath(request.VoiceReferencePath!));
				if (!string.IsNullOrWhiteSpace(request.ReferenceText))
				{
					arguments.Add("--reference-text");
					arguments.Add(request.ReferenceText);
				}
			}

			GenerationResult result = ComfyUiRuntime.RunTask("qwen3_tts", arguments, log);
			if (!result.Success) return result;
			if (!ModelStore.IsFileReady(fullOutputPath))
			{
				return new GenerationResult(false, Error: $"Output speech was not created: {fullOutputPath}");
			}

			WorkflowIntermediateStore.CleanupComfyOutputSources(fullOutputPath);
			return new GenerationResult(true, fullOutputPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}
}
