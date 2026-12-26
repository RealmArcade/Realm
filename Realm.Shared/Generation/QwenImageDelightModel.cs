
using System.Diagnostics;

namespace Realm.Shared.Generation;

public record ImageDelightRequest(string InputImagePath, string OutputImagePath, long Seed = -1, int Steps = 8);

public static class QwenImageDelightModel
{
	public const string ModelId = "qwen-image-2.1";
	public const int RecommendedVramMegabytes = 8192;

	private const string DelightPrompt = """
		Edit only the lighting in this image to create a neutral reference for image-to-3D reconstruction. Keep the exact camera angle, perspective, crop, silhouette, proportions, and position of every visible part.

		Show the object under uniform, neutral illumination with no dominant light direction. Remove cast shadows, hard self-shadows, bright highlights, rim lighting, reflected scenery, and color casts from nearby surfaces. Where a shadow crosses a material, match the shadowed area to the color and texture of the **same material** just outside the shadow. Preserve genuine color differences: dark paint stays dark, and markings, grain, and wear stay intact.

		Keep seams, folds, grooves, openings, and overlapping parts in their original positions. Retain only enough soft local shading to make those shapes readable. Do not smooth the surface, add outlines, invent detail in obscured areas, or introduce new lighting. Return one image in the original framing, not a texture atlas or a new view.
		""";

	public static GenerationResult Relight(ImageDelightRequest request, Action<string>? log = null)
	{
		if (string.IsNullOrWhiteSpace(request.InputImagePath) || !File.Exists(request.InputImagePath))
		{
			return new GenerationResult(false, Error: $"Input image not found: {request.InputImagePath}");
		}

		try
		{
			ModelStore.EnsureModelPackage(ModelPackageCatalog.QwenImage21Id, log);
			string diffusionPath = ModelStore.ModelFilePath(ModelId, ModelCatalog.QwenImage21Diffusion);
			string textEncoderPath = ModelStore.ModelFilePath("qwen3-vl-8b", ModelCatalog.QwenImage21TextEncoder);
			string visionEncoderPath = ModelStore.ModelFilePath("qwen3-vl-8b", ModelCatalog.QwenImage21VisionEncoder);
			string vaePath = ModelStore.ModelFilePath("qwen-image-2.1-vae", ModelCatalog.QwenImage21Vae);
			string toolPath = Flux2KleinImageModel.ResolveTool(log);

			string fullOutputPath = Path.GetFullPath(request.OutputImagePath);
			string? outputDirectory = Path.GetDirectoryName(fullOutputPath);
			if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);

			long seed = request.Seed >= 0 ? request.Seed : Random.Shared.NextInt64(0, long.MaxValue);
			ProcessStartInfo psi = GenerationProcess.CreateInfo(toolPath);
			void Add(string flag, string value)
			{
				psi.ArgumentList.Add(flag);
				psi.ArgumentList.Add(value);
			}

			Add("--diffusion-model", diffusionPath);
			Add("--vae", vaePath);
			Add("--llm", textEncoderPath);
			Add("--llm_vision", visionEncoderPath);
			Add("-r", Path.GetFullPath(request.InputImagePath));
			Add("-p", DelightPrompt);
			Add("--sigmas", "qwen-image-2.1-turbo");
			Add("--steps", request.Steps.ToString());
			Add("--cfg-scale", "1.0");
			Add("--sampling-method", "euler");
			psi.ArgumentList.Add("--offload-to-cpu");
			Add("--max-vram", "7");
			Add("-s", seed.ToString());
			Add("-o", fullOutputPath);

			int exitCode = GenerationProcess.Run(psi, log);
			if (exitCode != 0)
			{
				return new GenerationResult(false, Error: $"sd-cli exited with code {exitCode}.");
			}

			if (!ModelStore.IsFileReady(fullOutputPath))
			{
				return new GenerationResult(false, Error: $"Output delight image was not created: {fullOutputPath}");
			}

			return new GenerationResult(true, fullOutputPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}
}
