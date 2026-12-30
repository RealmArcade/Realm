using Realm.Shared.Generation.Workflows;

namespace Realm.Shared.Generation;

public record TextModelRequest(string Prompt, string? ImagePath = null, bool Think = false, long Seed = -1);

public record TextModelResult(bool Success, string Text, string? Error = null);

public static class GemmaModel
{
	public const int RecommendedVramMegabytes = 4640;

	public static TextModelResult Generate(TextModelRequest request, Action<string>? log = null)
	{
		if (string.IsNullOrWhiteSpace(request.Prompt))
		{
			return new TextModelResult(false, string.Empty, "Prompt is empty.");
		}

		string? currentItemId = AssetWorkflowQueue.CurrentItemId;
		CancellationToken cancellationToken = currentItemId != null
			? AssetWorkflowQueue.GetItemCancellationToken(currentItemId)
			: CancellationToken.None;
		if (cancellationToken.IsCancellationRequested)
		{
			return new TextModelResult(false, string.Empty, "The queued item was cancelled.");
		}

		if (!string.IsNullOrWhiteSpace(request.ImagePath) && !File.Exists(request.ImagePath))
		{
			return new TextModelResult(false, string.Empty, $"Image not found: {request.ImagePath}");
		}

		string resultPath = Path.Combine(Path.GetTempPath(), $"realm_gemma_{Guid.NewGuid():N}.txt");
		try
		{
			ModelStore.EnsureModelPackage(ModelPackageCatalog.Gemma4Id, log);
			long seed = request.Seed >= 0 ? request.Seed : Random.Shared.NextInt64(0, long.MaxValue);
			List<string> arguments =
			[
				"--prompt", request.Prompt,
				"--output", resultPath,
				"--seed", seed.ToString()
			];
			if (!string.IsNullOrWhiteSpace(request.ImagePath))
			{
				arguments.Add("--image");
				arguments.Add(Path.GetFullPath(request.ImagePath));
			}
			if (request.Think)
			{
				arguments.Add("--think");
			}

			GenerationResult result = ComfyUiRuntime.RunTask("gemma", arguments, log);
			if (!result.Success)
			{
				return new TextModelResult(false, string.Empty, result.Error);
			}

			string text = File.Exists(resultPath) ? File.ReadAllText(resultPath) : string.Empty;
			return new TextModelResult(true, text);
		}
		catch (OperationCanceledException)
		{
			return new TextModelResult(false, string.Empty, "The generation session was deleted.");
		}
		catch (Exception ex)
		{
			return new TextModelResult(false, string.Empty, ex.Message);
		}
		finally
		{
			try
			{
				if (File.Exists(resultPath)) File.Delete(resultPath);
			}
			catch
			{
			}
		}
	}
}
