namespace Realm.Shared.Generation;

public record ImageDelightRequest(string InputImagePath, string OutputImagePath, long Seed = -1, int Steps = 8);

public static class QwenImageDelightModel
{
	public const string ModelId = "qwen-image-2.1";
	public const string RemoveTextPrompt = "Remove text";
	public const int RecommendedVramMegabytes = 12288;

	private const string DelightPrompt = """
		Edit only the lighting in this image to create a neutral reference for image-to-3D reconstruction. Keep the exact camera angle, perspective, crop, silhouette, proportions, and position of every visible part.

		Show the object under uniform, neutral illumination with no dominant light direction. Remove cast shadows, hard self-shadows, bright highlights, rim lighting, reflected scenery, and color casts from nearby surfaces. Where a shadow crosses a material, match the shadowed area to the color and texture of the **same material** just outside the shadow. Preserve genuine color differences: dark paint stays dark, and markings, grain, and wear stay intact.

		Keep seams, folds, grooves, openings, and overlapping parts in their original positions. Retain only enough soft local shading to make those shapes readable. Do not smooth the surface, add outlines, invent detail in obscured areas, or introduce new lighting. Return one image in the original framing, not a texture atlas or a new view.
		""";

	public static GenerationResult Relight(ImageDelightRequest request, Action<string>? log = null)
	{
		return RunEdit(request.InputImagePath, DelightPrompt, request.OutputImagePath, request.Seed, 512, log);
	}

	public static GenerationResult RemoveText(string inputImagePath, string outputImagePath, long seed = -1, int resolution = 512, Action<string>? log = null)
	{
		return RunEdit(inputImagePath, RemoveTextPrompt, outputImagePath, seed, resolution, log);
	}

	private static GenerationResult RunEdit(string inputImagePath, string prompt, string outputImagePath, long seed, int resolution, Action<string>? log)
	{
		if (string.IsNullOrWhiteSpace(inputImagePath) || !File.Exists(inputImagePath))
		{
			return new GenerationResult(false, Error: $"Input image not found: {inputImagePath}");
		}

		try
		{
			ModelStore.EnsureModelPackage(ModelPackageCatalog.QwenImage21Id, log);
			string fullInputPath = Path.GetFullPath(inputImagePath);
			string fullOutputPath = Path.GetFullPath(outputImagePath);
			string? outputDirectory = Path.GetDirectoryName(fullOutputPath);
			if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);

			long resolvedSeed = seed >= 0 ? seed : Random.Shared.NextInt64(0, long.MaxValue);
			List<string> arguments =
			[
				"--input", fullInputPath,
				"--output", fullOutputPath,
				"--prompt", prompt,
				"--resolution", resolution.ToString(),
				"--seed", resolvedSeed.ToString()
			];

			GenerationResult result = ComfyUiRuntime.RunTask("qwen_edit", arguments, log);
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
