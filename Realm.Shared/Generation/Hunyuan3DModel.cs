using System.Globalization;

namespace Realm.Shared.Generation;

public record MeshGenerationRequest(
	string InputImagePath,
	string OutputMeshPath,
	long Seed = -1,
	int Steps = 5,
	double GuidanceScale = 5.5,
	int OctreeResolution = 512);

public record MeshPostprocessRequest(
	string InputMeshPath,
	string OutputMeshPath,
	int TargetFaceCount = 10000,
	long Seed = -1);

public static class Hunyuan3DMeshModel
{
	public const string ModelId = "hunyuan3d-mini-turbo";
	public const int RecommendedVramMegabytes = 6144;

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
				"--octree-resolution", request.OctreeResolution.ToString()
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

	public static GenerationResult PostprocessMesh(MeshPostprocessRequest request, Action<string>? log = null)
	{
		if (string.IsNullOrWhiteSpace(request.InputMeshPath) || !File.Exists(request.InputMeshPath))
		{
			return new GenerationResult(false, Error: $"Input mesh not found: {request.InputMeshPath}");
		}

		try
		{
			string fullInputPath = Path.GetFullPath(request.InputMeshPath);
			string fullOutputPath = Path.GetFullPath(request.OutputMeshPath);
			string? outputDirectory = Path.GetDirectoryName(fullOutputPath);
			if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);

			long seed = request.Seed >= 0 ? request.Seed : Random.Shared.NextInt64(0, long.MaxValue);
			List<string> arguments =
			[
				"--input", fullInputPath,
				"--output", fullOutputPath,
				"--target-face-count", request.TargetFaceCount.ToString(),
				"--seed", seed.ToString()
			];

			GenerationResult result = ComfyUiRuntime.RunTask("mesh_postprocess", arguments, log);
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
