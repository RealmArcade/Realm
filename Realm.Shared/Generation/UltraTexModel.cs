namespace Realm.Shared.Generation;

public record MeshTexturingRequest(
	string MeshPath,
	string ReferenceImagePath,
	string OutputMeshPath,
	long Seed = -1,
	int Steps = 4,
	int Resolution = 1024,
	int TextureSize = 1024,
	string? RelightImagePath = null,
	int PbrResolution = 512);

public static class UltraTexTextureModel
{
	public const string ModelId = "ultratex";
	public const int RecommendedVramMegabytes = 8192;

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

		if (string.IsNullOrWhiteSpace(request.RelightImagePath) || !File.Exists(request.RelightImagePath))
		{
			return new GenerationResult(false, Error: $"Relight reference image not found: {request.RelightImagePath}");
		}

		try
		{
			ModelStore.EnsureModelPackage(ModelPackageCatalog.UltraTexId, log);

			string fullOutputPath = Path.GetFullPath(request.OutputMeshPath);
			string? outputDirectory = Path.GetDirectoryName(fullOutputPath);
			if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);

			long seed = request.Seed >= 0 ? request.Seed : Random.Shared.NextInt64(0, long.MaxValue);
			List<string> arguments =
			[
				"--mesh", Path.GetFullPath(request.MeshPath),
				"--reference-image", Path.GetFullPath(request.ReferenceImagePath),
				"--relight-image", Path.GetFullPath(request.RelightImagePath),
				"--output", fullOutputPath,
				"--seed", seed.ToString(),
				"--steps", request.Steps.ToString(),
				"--resolution", request.Resolution.ToString(),
				"--pbr-resolution", request.PbrResolution.ToString(),
				"--texture-size", request.TextureSize.ToString()
			];

			GenerationResult result = ComfyUiRuntime.RunTask("ultratex", arguments, log);
			if (!result.Success) return result;
			if (!ModelStore.IsFileReady(fullOutputPath))
			{
				return new GenerationResult(false, Error: $"Output textured mesh was not created: {fullOutputPath}");
			}

			return new GenerationResult(true, fullOutputPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}
}
