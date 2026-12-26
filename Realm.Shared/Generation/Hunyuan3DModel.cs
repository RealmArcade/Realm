using System.Globalization;

namespace Realm.Shared.Generation;

public record MeshGenerationRequest(
	string InputImagePath,
	string OutputMeshPath,
	long Seed = -1,
	int Steps = 5,
	double GuidanceScale = 5.5,
	int OctreeResolution = 256,
	int TargetFaceCount = 30000);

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
			ModelStore.EnsureModelFile(ModelCatalog.Hunyuan3DMiniTurboConfig, ModelId, log);
			ModelStore.EnsureModelFile(ModelCatalog.Hunyuan3DMiniTurboWeights, ModelId, log);

			string fullOutputPath = Path.GetFullPath(request.OutputMeshPath);
			string? outputDirectory = Path.GetDirectoryName(fullOutputPath);
			if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);

			long seed = request.Seed >= 0 ? request.Seed : Random.Shared.NextInt64(0, long.MaxValue);
			List<string> arguments =
			[
				"--input", Path.GetFullPath(request.InputImagePath),
				"--output", fullOutputPath,
				"--model-dir", ModelStore.ModelDirectory(ModelId),
				"--seed", seed.ToString(),
				"--steps", request.Steps.ToString(),
				"--guidance-scale", request.GuidanceScale.ToString(CultureInfo.InvariantCulture),
				"--octree-resolution", request.OctreeResolution.ToString(),
				"--target-face-count", request.TargetFaceCount.ToString()
			];

			GenerationResult result = PythonModelEnvironment.RunPythonScript(PythonModelEnvironment.Hunyuan3DEnvironmentId, "hunyuan3d_generate_mesh.py", arguments, log);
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
