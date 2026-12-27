using System.Diagnostics;

namespace Realm.Shared.Generation;

public record ImageDelightRequest(string InputImagePath, string OutputImagePath, long Seed = -1, int Steps = 8);

public record ImagePoseFixRequest(string InputImagePath, string OutputImagePath, long Seed = -1, int Steps = 8);

public static class QwenImageDelightModel
{
	public const string ModelId = "qwen-image-2.1";
	public const int RecommendedVramMegabytes = 8192;

	private const string DelightPrompt = """
		Edit only the lighting in this image to create a neutral reference for image-to-3D reconstruction. Keep the exact camera angle, perspective, crop, silhouette, proportions, and position of every visible part.

		Show the object under uniform, neutral illumination with no dominant light direction. Remove cast shadows, hard self-shadows, bright highlights, rim lighting, reflected scenery, and color casts from nearby surfaces. Where a shadow crosses a material, match the shadowed area to the color and texture of the **same material** just outside the shadow. Preserve genuine color differences: dark paint stays dark, and markings, grain, and wear stay intact.

		Keep seams, folds, grooves, openings, and overlapping parts in their original positions. Retain only enough soft local shading to make those shapes readable. Do not smooth the surface, add outlines, invent detail in obscured areas, or introduce new lighting. Return one image in the original framing, not a texture atlas or a new view.
		""";

	private const string PoseFixPrompt = """
		Edit this character reference image to fix the pose for image-to-3D reconstruction. Redraw the same character in a neutral T-pose: stand upright, face directly forward toward the camera, and extend both arms straight out to the sides horizontally and parallel to the ground. Show open hands with empty palms, and remove any object the character holds. Make the whole body visible from head to feet, centered in the frame.

		Keep the character's identity, face, hair, body shape, outfit, colors, materials, markings and art style unchanged. Use plain pure white background, even flat lighting with no cast shadows, no ground plane, no extra objects and no text.
		""";

	public static GenerationResult Relight(ImageDelightRequest request, Action<string>? log = null)
	{
		return RunEdit(request.InputImagePath, DelightPrompt, request.OutputImagePath, request.Seed, request.Steps, log);
	}

	// Redraws a character reference image in a T-pose with empty hands so mesh generation and texturing get a valid reference.
	public static GenerationResult RedrawPose(ImagePoseFixRequest request, Action<string>? log = null)
	{
		return RunEdit(request.InputImagePath, PoseFixPrompt, request.OutputImagePath, request.Seed, request.Steps, log);
	}

	private static GenerationResult RunEdit(string inputImagePath, string prompt, string outputImagePath, long seed, int steps, Action<string>? log)
	{
		if (string.IsNullOrWhiteSpace(inputImagePath) || !File.Exists(inputImagePath))
		{
			return new GenerationResult(false, Error: $"Input image not found: {inputImagePath}");
		}

		try
		{
			ModelStore.EnsureModelPackage(ModelPackageCatalog.QwenImage21Id, log);
			string diffusionPath = ModelStore.ModelFilePath(ModelId, ModelCatalog.QwenImage21Diffusion);
			string textEncoderPath = ModelStore.ModelFilePath("qwen3-vl-8b", ModelCatalog.QwenImage21TextEncoder);
			string visionEncoderPath = ModelStore.ModelFilePath("qwen3-vl-8b", ModelCatalog.QwenImage21VisionEncoder);
			string vaePath = ModelStore.ModelFilePath("qwen-image-2.1-vae", ModelCatalog.QwenImage21Vae);
			string toolPath = Flux2KleinImageModel.ResolveTool(log);

			string fullOutputPath = Path.GetFullPath(outputImagePath);
			string? outputDirectory = Path.GetDirectoryName(fullOutputPath);
			if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);

			long resolvedSeed = seed >= 0 ? seed : Random.Shared.NextInt64(0, long.MaxValue);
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
			Add("-r", Path.GetFullPath(inputImagePath));
			Add("-p", prompt);
			Add("--sigmas", "qwen-image-2.1-turbo");
			Add("--steps", steps.ToString());
			Add("--cfg-scale", "1.0");
			Add("--sampling-method", "euler");
			psi.ArgumentList.Add("--offload-to-cpu");
			Add("--max-vram", "7");
			Add("-s", resolvedSeed.ToString());
			Add("-o", fullOutputPath);

			int exitCode = GenerationProcess.Run(psi, log);
			if (exitCode != 0)
			{
				return new GenerationResult(false, Error: $"sd-cli exited with code {exitCode}.");
			}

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
