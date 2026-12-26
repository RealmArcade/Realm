namespace Realm.Shared.Generation;

public record MeshTexturingRequest(
	string MeshPath,
	string ReferenceImagePath,
	string OutputMeshPath,
	long Seed = -1,
	int Steps = 4,
	int Resolution = 1024,
	int TextureSize = 1024);

public static class UltraTexTextureModel
{
	public const string ModelId = "ultratex";
	public const int RecommendedVramMegabytes = 8192;

	private static readonly HuggingFaceFile[] ModelFiles =
	[
		ModelCatalog.UltraTexDiffusion,
		ModelCatalog.UltraTexDistillLora,
		ModelCatalog.UltraTexAlbedoLora,
		ModelCatalog.UltraTexVae,
		ModelCatalog.UltraTexEmptyPrompt
	];

	public static string ResolveModelsRoot()
	{
		string? overrideDirectory = ModelStore.ResolveExecutableOverride("REALM_MODELS_DIR");
		return Path.Combine(string.IsNullOrWhiteSpace(overrideDirectory) ? ModelStore.Root : overrideDirectory, ModelId);
	}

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

		try
		{
			foreach (HuggingFaceFile file in ModelFiles)
			{
				ModelStore.EnsureModelFile(file, ModelId, log);
			}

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
				"--texture-size", request.TextureSize.ToString(),
				"--models-root", ResolveModelsRoot()
			];
			Dictionary<string, string> environmentVariables = new()
			{
				["REALM_MODELS_DIR"] = ModelStore.Root,
				["REALM_ULTRATEX_ENV_DIR"] = PythonModelEnvironment.EnvironmentDirectory(PythonModelEnvironment.UltraTexEnvironmentId)
			};

			GenerationResult result = PythonModelEnvironment.RunPythonScript(PythonModelEnvironment.UltraTexEnvironmentId, "ultratex_texture.py", arguments, log, environmentVariables);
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
