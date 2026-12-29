using Realm.Shared.Generation.Workflows;

namespace Realm.Shared.Generation;

public record MeshTexturingRequest(
	string MeshPath,
	string ReferenceImagePath,
	string OutputMeshPath,
	long Seed = -1,
	int Steps = 4,
	int Resolution = 1024,
	int TextureSize = 1024,
	string? PbrReferenceImagePath = null,
	int PbrResolution = 512);

public static class GameAssetTexModel
{
	public const string ModelId = "gameasset-tex-4b";
	public const int RecommendedVramMegabytes = 12288;

	public static GenerationResult PaintTexture(MeshTexturingRequest request, Action<string>? log = null)
	{
		if (string.IsNullOrWhiteSpace(request.MeshPath) || !File.Exists(request.MeshPath))
		{
			return new GenerationResult(false, Error: $"Input mesh not found: {request.MeshPath}");
		}

		if (string.IsNullOrWhiteSpace(request.ReferenceImagePath) || !File.Exists(request.ReferenceImagePath))
		{
			return new GenerationResult(false, Error: $"Reference image not found: {request.ReferenceImagePath}");
		}

		bool usePbrReference = !string.IsNullOrWhiteSpace(request.PbrReferenceImagePath);
		if (usePbrReference && !File.Exists(request.PbrReferenceImagePath))
		{
			return new GenerationResult(false, Error: $"PBR reference image not found: {request.PbrReferenceImagePath}");
		}

		try
		{
			ModelStore.EnsureModelPackage(ModelPackageCatalog.GameAssetTexId, log);

			string fullOutputPath = Path.GetFullPath(request.OutputMeshPath);
			string? outputDirectory = Path.GetDirectoryName(fullOutputPath);
			if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);

			long seed = request.Seed >= 0 ? request.Seed : Random.Shared.NextInt64(0, long.MaxValue);
			List<string> arguments =
			[
				"--mesh", Path.GetFullPath(request.MeshPath),
				"--reference-image", Path.GetFullPath(request.ReferenceImagePath),
				"--output", fullOutputPath,
				"--seed", seed.ToString(),
				"--steps", request.Steps.ToString(),
				"--resolution", request.Resolution.ToString(),
				"--texture-size", request.TextureSize.ToString()
			];
			if (usePbrReference)
			{
				arguments.Add("--pbr-reference-image");
				arguments.Add(Path.GetFullPath(request.PbrReferenceImagePath!));
				arguments.Add("--pbr-resolution");
				arguments.Add(request.PbrResolution.ToString());
			}

			GenerationResult result = ComfyUiRuntime.RunTask("gameasset_tex", arguments, log);
			if (!result.Success) return result;
			if (!ModelStore.IsFileReady(fullOutputPath))
			{
				return new GenerationResult(false, Error: $"Output textured mesh was not created: {fullOutputPath}");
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
