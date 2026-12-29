using System.Globalization;
using Realm.Shared.Generation.Workflows;

namespace Realm.Shared.Generation;

public record MeshGenerationRequest(
	string InputImagePath,
	string OutputMeshPath,
	long Seed = -1,
	int StructureSteps = 12,
	double StructureGuidanceScale = 7.5,
	int ShapeSteps = 4,
	int TargetResolution = 1024);

public record MeshPostprocessRequest(
	string InputMeshPath,
	string OutputMeshPath,
	int TargetFaceCount = 10000,
	long Seed = -1);

public static class Trellis2MeshModel
{
	public const string ModelId = "trellis2-turbo";
	public const int RecommendedVramMegabytes = 18432;

	public static GenerationResult GenerateMesh(MeshGenerationRequest request, Action<string>? log = null)
	{
		if (string.IsNullOrWhiteSpace(request.InputImagePath) || !File.Exists(request.InputImagePath))
		{
			return new GenerationResult(false, Error: $"Input image not found: {request.InputImagePath}");
		}

		try
		{
			ModelStore.EnsureModelPackage(ModelPackageCatalog.Trellis2TurboId, log);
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
				"--structure-steps", request.StructureSteps.ToString(),
				"--structure-guidance-scale", request.StructureGuidanceScale.ToString(CultureInfo.InvariantCulture),
				"--shape-steps", request.ShapeSteps.ToString(),
				"--target-resolution", request.TargetResolution.ToString()
			];

			GenerationResult result = ComfyUiRuntime.RunTask("trellis2", arguments, log);
			if (!result.Success) return result;
			if (!ModelStore.IsFileReady(fullOutputPath))
			{
				return new GenerationResult(false, Error: $"Output mesh was not created: {fullOutputPath}");
			}

			WorkflowIntermediateStore.CleanupComfyOutputSources(fullOutputPath);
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

			WorkflowIntermediateStore.CleanupComfyOutputSources(fullOutputPath);
			return new GenerationResult(true, fullOutputPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}
}
