using System.Globalization;
using System.Text.Json.Nodes;

namespace Realm.Shared.Generation;

public record AnimationGenerationRequest(
	string ReferenceMeshPath,
	string Prompt,
	string OutputAnimationGlbPath,
	string ClipName = "motion",
	long Seed = -1);

public static class ChimeraAnimationModel
{
	public const string ModelId = "chimera-animation";
	public const int RecommendedVramMegabytes = 16384;

	public static GenerationResult GenerateAnimation(AnimationGenerationRequest request, Action<string>? log = null)
	{
		if (string.IsNullOrWhiteSpace(request.ReferenceMeshPath) || !File.Exists(request.ReferenceMeshPath))
		{
			return new GenerationResult(false, Error: $"Reference mesh not found: {request.ReferenceMeshPath}");
		}

		if (string.IsNullOrWhiteSpace(request.Prompt))
		{
			return new GenerationResult(false, Error: "Animation prompt is empty.");
		}

		try
		{
			ModelStore.EnsureModelPackage(ModelPackageCatalog.ChimeraAnimationId, log);
			string fullMeshPath = Path.GetFullPath(request.ReferenceMeshPath);
			string fullOutputPath = Path.GetFullPath(request.OutputAnimationGlbPath);
			string? outputDirectory = Path.GetDirectoryName(fullOutputPath);
			if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);

			long seed = request.Seed >= 0 ? request.Seed : Random.Shared.NextInt64(0, long.MaxValue);
			string clipName = string.IsNullOrWhiteSpace(request.ClipName) ? "motion" : request.ClipName.Trim();
			List<string> arguments =
			[
				"--mesh", fullMeshPath,
				"--prompt", request.Prompt,
				"--output", fullOutputPath,
				"--clip-name", clipName,
				"--seed", seed.ToString(CultureInfo.InvariantCulture)
			];
			if (!HasSkeleton(fullMeshPath)) arguments.Add("--auto-rig");

			GenerationResult result = ComfyUiRuntime.RunTask("chimera_animate", arguments, log);
			if (!result.Success) return result;
			if (!ModelStore.IsFileReady(fullOutputPath))
			{
				return new GenerationResult(false, Error: $"Output animation was not created: {fullOutputPath}");
			}

			return new GenerationResult(true, fullOutputPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	private static bool HasSkeleton(string meshPath)
	{
		try
		{
			if (!File.Exists(meshPath)) return false;
			byte[] glbBytes = File.ReadAllBytes(meshPath);
			(JsonNode? json, _, _) = GlbManifestUtils.ParseGlb(glbBytes);
			if (json?["skins"] is not JsonArray skins) return false;
			foreach (JsonNode? skinNode in skins)
			{
				if (skinNode?["joints"] is JsonArray joints && joints.Count > 0) return true;
			}
			return false;
		}
		catch
		{
			return false;
		}
	}
}
