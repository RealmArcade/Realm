using System.Globalization;

namespace Realm.Shared.Generation;

public record MeshGenerationRequest(
	string InputImagePath,
	string OutputMeshPath,
	long Seed = -1,
	int Steps = 30,
	double GuidanceScale = 5.0,
	int OctreeResolution = 256,
	int TargetFaceCount = 30000);

public static class Hunyuan3DMeshModel
{
	public const string ModelId = "hunyuan3d-v2.1";
	public const int RecommendedVramMegabytes = 10240;

	public static GenerationResult GenerateMesh(MeshGenerationRequest request, Action<string>? log = null)
	{
		if (string.IsNullOrWhiteSpace(request.InputImagePath) || !File.Exists(request.InputImagePath))
		{
			return new GenerationResult(false, Error: $"Input image not found: {request.InputImagePath}");
		}

		try
		{
			ModelStore.EnsureModelPackage(ModelPackageCatalog.Hunyuan3DId, log);
			string fullInputPath = Path.GetFullPath(request.InputImagePath);
			string fullOutputPath = Path.GetFullPath(request.OutputMeshPath);
			string? outputDirectory = Path.GetDirectoryName(fullOutputPath);
			if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);

			long seed = request.Seed >= 0 ? request.Seed : Random.Shared.NextInt64(0, long.MaxValue);
			List<string> arguments =
			[
				"--input", fullInputPath,
				"--output", fullOutputPath,
				"--seed", seed.ToString(),
				"--steps", request.Steps.ToString(),
				"--guidance-scale", request.GuidanceScale.ToString(CultureInfo.InvariantCulture),
				"--octree-resolution", request.OctreeResolution.ToString(),
				"--target-face-count", request.TargetFaceCount.ToString()
			];

			GenerationResult result = ComfyUiRuntime.RunTask("hunyuan3d", arguments, log);
			if (!result.Success) return result;
			if (!ModelStore.IsFileReady(fullOutputPath))
			{
				return new GenerationResult(false, Error: $"Output mesh was not created: {fullOutputPath}");
			}

			return new GenerationResult(true, fullOutputPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}
}
