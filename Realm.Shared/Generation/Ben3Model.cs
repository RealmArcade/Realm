namespace Realm.Shared.Generation;

public record BackgroundRemovalRequest(string InputImagePath, string OutputImagePath, string? MaskOutputPath = null);

public static class Ben3BackgroundRemovalModel
{
	public const string ModelId = "ben3";
	public const int RecommendedVramMegabytes = 4096;

	public static GenerationResult RemoveBackground(BackgroundRemovalRequest request, Action<string>? log = null)
	{
		if (string.IsNullOrWhiteSpace(request.InputImagePath) || !File.Exists(request.InputImagePath))
		{
			return new GenerationResult(false, Error: $"Input image not found: {request.InputImagePath}");
		}

		try
		{
			ModelStore.EnsureModelPackage(ModelPackageCatalog.Ben3Id, log);
			string fullInputPath = Path.GetFullPath(request.InputImagePath);
			string fullOutputPath = Path.GetFullPath(request.OutputImagePath);
			string? outputDirectory = Path.GetDirectoryName(fullOutputPath);
			if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);

			List<string> arguments =
			[
				"--input", fullInputPath,
				"--output", fullOutputPath
			];
			if (!string.IsNullOrWhiteSpace(request.MaskOutputPath))
			{
				string fullMaskPath = Path.GetFullPath(request.MaskOutputPath);
				string? maskDirectory = Path.GetDirectoryName(fullMaskPath);
				if (!string.IsNullOrEmpty(maskDirectory)) Directory.CreateDirectory(maskDirectory);
				arguments.Add("--mask");
				arguments.Add(fullMaskPath);
			}

			GenerationResult result = ComfyUiRuntime.RunTask("ben3", arguments, log);
			if (!result.Success) return result;
			if (!ModelStore.IsFileReady(fullOutputPath))
			{
				return new GenerationResult(false, Error: $"Output cutout was not created: {fullOutputPath}");
			}

			return new GenerationResult(true, fullOutputPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}
}
