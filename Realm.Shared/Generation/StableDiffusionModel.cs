namespace Realm.Shared.Generation;

public record ImageGenerationRequest(
	string Prompt,
	string OutputPath,
	string? NegativePrompt = null,
	string? InitImagePath = null,
	string? ReferenceImagePath = null,
	int Width = 1024,
	int Height = 1024,
	int Steps = 4,
	double CfgScale = 1.0,
	long Seed = -1,
	double Strength = 0.75,
	string? Backend = null);

public record GenerationResult(bool Success, string? OutputPath = null, string? Error = null);

public static class Flux2KleinImageModel
{
	public const string ModelId = "flux2-klein-4b";
	public const int RecommendedVramMegabytes = 7168;

	public static string ResolveTool(Action<string>? log = null)
	{
		string? overridePath = ModelStore.ResolveExecutableOverride("SD_CLI_PATH");
		if (!string.IsNullOrWhiteSpace(overridePath)) return overridePath;
		return ModelStore.ResolveToolPath("sd-cli", ModelCatalog.StableDiffusionExecutableName);
	}

	public static GenerationResult Generate(ImageGenerationRequest request, Action<string>? log = null)
	{
		if (string.IsNullOrWhiteSpace(request.Prompt))
		{
			return new GenerationResult(false, Error: "Prompt is empty.");
		}

		try
		{
			ModelStore.EnsureModelPackage(ModelPackageCatalog.Flux2KleinId, log);
			string diffusionPath = ModelStore.ModelFilePath(ModelId, ModelCatalog.Flux2KleinDiffusion);
			string textEncoderPath = ModelStore.ModelFilePath("qwen3-4b", ModelCatalog.Flux2KleinTextEncoder);
			string vaePath = ModelStore.ModelFilePath("flux2-vae", ModelCatalog.Flux2Vae);
			string toolPath = ResolveTool(log);

			string? outputDirectory = Path.GetDirectoryName(Path.GetFullPath(request.OutputPath));
			if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);

			var psi = GenerationProcess.CreateInfo(toolPath);
			void Add(string flag, string value)
			{
				psi.ArgumentList.Add(flag);
				psi.ArgumentList.Add(value);
			}

			Add("--diffusion-model", diffusionPath);
			Add("--llm", textEncoderPath);
			Add("--vae", vaePath);
			Add("-p", request.Prompt);
			if (!string.IsNullOrWhiteSpace(request.NegativePrompt)) Add("-n", request.NegativePrompt);
			Add("-W", request.Width.ToString());
			Add("-H", request.Height.ToString());
			Add("--steps", request.Steps.ToString());
			Add("--cfg-scale", request.CfgScale.ToString(System.Globalization.CultureInfo.InvariantCulture));
			Add("--sampling-method", "euler");
			Add("-s", request.Seed.ToString());
			Add("-o", Path.GetFullPath(request.OutputPath));
			if (!string.IsNullOrWhiteSpace(request.InitImagePath))
			{
				Add("-i", Path.GetFullPath(request.InitImagePath));
				Add("--strength", request.Strength.ToString(System.Globalization.CultureInfo.InvariantCulture));
			}
			if (!string.IsNullOrWhiteSpace(request.ReferenceImagePath))
			{
				Add("-r", Path.GetFullPath(request.ReferenceImagePath));
			}
			if (!string.IsNullOrWhiteSpace(request.Backend)) Add("--backend", request.Backend);

			int exitCode = GenerationProcess.Run(psi, log);
			if (exitCode != 0)
			{
				return new GenerationResult(false, Error: $"sd-cli exited with code {exitCode}.");
			}

			if (!ModelStore.IsFileReady(request.OutputPath))
			{
				return new GenerationResult(false, Error: $"Output image was not created: {request.OutputPath}");
			}

			return new GenerationResult(true, Path.GetFullPath(request.OutputPath));
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}
}
