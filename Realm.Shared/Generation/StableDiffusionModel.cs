using System.Globalization;

namespace Realm.Shared.Generation;

public record ImageGenerationRequest(
	string Prompt,
	string OutputPath,
	string? NegativePrompt = null,
	string? InitImagePath = null,
	string? ReferenceImagePath = null,
	int Width = 1024,
	int Height = 1024,
	int Steps = 4,
	double CfgScale = 1.0,
	long Seed = -1,
	double Strength = 0.75,
	string? Backend = null);

public record GenerationResult(bool Success, string? OutputPath = null, string? Error = null);

public static class Flux2KleinImageModel
{
	public const string ModelId = "flux2-klein-9b";
	public const int RecommendedVramMegabytes = 12288;

	public static GenerationResult Generate(ImageGenerationRequest request, Action<string>? log = null)
	{
		if (string.IsNullOrWhiteSpace(request.Prompt))
		{
			return new GenerationResult(false, Error: "Prompt is empty.");
		}

		if (!string.IsNullOrWhiteSpace(request.InitImagePath))
		{
			return new GenerationResult(false, Error: "Init image is not supported by the ComfyUI FLUX.2 workflow. Use ReferenceImagePath for latent edit.");
		}

		bool useReferenceImage = !string.IsNullOrWhiteSpace(request.ReferenceImagePath);
		if (useReferenceImage && !File.Exists(request.ReferenceImagePath))
		{
			return new GenerationResult(false, Error: $"Reference image not found: {request.ReferenceImagePath}");
		}

		try
		{
			ModelStore.EnsureModelPackage(ModelPackageCatalog.Flux2KleinId, log);
			string fullOutputPath = Path.GetFullPath(request.OutputPath);
			string? outputDirectory = Path.GetDirectoryName(fullOutputPath);
			if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);

			long resolvedSeed = request.Seed >= 0 ? request.Seed : Random.Shared.NextInt64(0, long.MaxValue);
			string task;
			List<string> arguments;
			if (useReferenceImage)
			{
				task = "flux2_edit";
				arguments =
				[
					"--input", Path.GetFullPath(request.ReferenceImagePath!),
					"--prompt", request.Prompt,
					"--output", fullOutputPath,
					"--steps", request.Steps.ToString(),
					"--cfg", request.CfgScale.ToString(CultureInfo.InvariantCulture),
					"--seed", resolvedSeed.ToString()
				];
			}
			else
			{
				task = "flux2";
				arguments =
				[
					"--prompt", request.Prompt,
					"--output", fullOutputPath,
					"--width", request.Width.ToString(),
					"--height", request.Height.ToString(),
					"--steps", request.Steps.ToString(),
					"--cfg", request.CfgScale.ToString(CultureInfo.InvariantCulture),
					"--seed", resolvedSeed.ToString()
				];
			}
			if (!string.IsNullOrWhiteSpace(request.NegativePrompt))
			{
				arguments.Add("--negative");
				arguments.Add(request.NegativePrompt);
			}

			GenerationResult result = ComfyUiRuntime.RunTask(task, arguments, log);
			if (!result.Success) return result;
			if (!ModelStore.IsFileReady(fullOutputPath))
			{
				return new GenerationResult(false, Error: $"Output image was not created: {fullOutputPath}");
			}

			return new GenerationResult(true, fullOutputPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}
}
