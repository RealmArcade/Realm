namespace Realm.Shared.Generation;

public record PbrMaterialRequest(
	string ReferenceImagePath,
	string OutputPbrReferencePath,
	int Size = 512,
	long Seed = -1);

public static class SuperMatModel
{
	public const string ModelId = "supermat";
	public const int RecommendedVramMegabytes = 8192;

	public static GenerationResult EstimatePbrMaterials(PbrMaterialRequest request, Action<string>? log = null)
	{
		if (string.IsNullOrWhiteSpace(request.ReferenceImagePath) || !File.Exists(request.ReferenceImagePath))
		{
			return new GenerationResult(false, Error: $"Reference image not found: {request.ReferenceImagePath}");
		}

		try
		{
			ModelStore.EnsureModelPackage(ModelPackageCatalog.SuperMatId, log);
			string fullInputPath = Path.GetFullPath(request.ReferenceImagePath);
			string fullOutputPath = Path.GetFullPath(request.OutputPbrReferencePath);
			string? outputDirectory = Path.GetDirectoryName(fullOutputPath);
			if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);

			string outputStem = Path.Combine(outputDirectory ?? string.Empty, Path.GetFileNameWithoutExtension(fullOutputPath));
			string superMatRoot = Path.Combine(PythonModelEnvironment.EnvironmentDirectory(PythonModelEnvironment.ComfyUiEnvironmentId), "supermat");
			string baseModelDirectory = ModelStore.ModelDirectory(ModelCatalog.SuperMatBaseDirectoryId);
			string checkpointPath = ModelStore.ModelFilePath(ModelPackageCatalog.SuperMatId, ModelCatalog.SuperMatCheckpoint);
			List<string> arguments =
			[
				"--supermat-root", superMatRoot,
				"--base-model", baseModelDirectory,
				"--checkpoint", checkpointPath,
				"--input", fullInputPath,
				"--alpha-image", fullInputPath,
				"--output", fullOutputPath,
				"--output-albedo", $"{outputStem}_albedo.png",
				"--output-roughness", $"{outputStem}_roughness.png",
				"--output-metalness", $"{outputStem}_metalness.png",
				"--output-orm", $"{outputStem}_orm.png",
				"--size", request.Size.ToString()
			];

			GenerationResult result = PythonModelEnvironment.RunPythonScript(
				PythonModelEnvironment.ComfyUiEnvironmentId,
				"supermat_infer.py",
				arguments,
				log);
			if (!result.Success) return result;
			if (!ModelStore.IsFileReady(fullOutputPath))
			{
				return new GenerationResult(false, Error: $"Output PBR reference image was not created: {fullOutputPath}");
			}

			return new GenerationResult(true, fullOutputPath);
		}
		catch (Exception exception)
		{
			return new GenerationResult(false, Error: exception.Message);
		}
	}
}
