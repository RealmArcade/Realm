using System.Runtime.InteropServices;
using Realm.Shared.Generation.Workflows;
using Realm.Shared.Services;
using Realm.Shared.Textures;
using SkiaSharp;

namespace Realm.Shared.Generation;

public record BackgroundRemovalRequest(string InputImagePath, string OutputImagePath, string? MaskOutputPath = null, long Seed = -1);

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

			long seed = request.Seed >= 0 ? request.Seed : Random.Shared.NextInt64(0, long.MaxValue);
			List<string> arguments =
			[
				"--input", fullInputPath,
				"--output", fullOutputPath,
				"--seed", seed.ToString()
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

			WorkflowIntermediateStore.CleanupComfyOutputSources(fullOutputPath);

			try
			{
				CleanHiddenTransparentRgb(fullOutputPath);
			}
			catch (Exception exception)
			{
				log?.Invoke($"[Workflow] Could not clean hidden RGB behind transparency: {exception.Message}");
			}

			return new GenerationResult(true, fullOutputPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	private static void CleanHiddenTransparentRgb(string path)
	{
		byte[] rgba = PngImageCodec.DecodeRgba8(path, out int width, out int height);
		for (int index = 0; index < rgba.Length; index += PngImageCodec.BytesPerPixel)
		{
			byte alpha = rgba[index + 3];
			if (alpha == 0)
			{
				rgba[index] = 0;
				rgba[index + 1] = 0;
				rgba[index + 2] = 0;
				continue;
			}
			rgba[index] = Unpremultiply(Premultiply(rgba[index], alpha), alpha);
			rgba[index + 1] = Unpremultiply(Premultiply(rgba[index + 1], alpha), alpha);
			rgba[index + 2] = Unpremultiply(Premultiply(rgba[index + 2], alpha), alpha);
		}

		using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
		Marshal.Copy(rgba, 0, bitmap.GetPixels(), rgba.Length);
		using SKImage image = SKImage.FromBitmap(bitmap);
		using SKData encoded = image.Encode(SKEncodedImageFormat.Png, 100);
		AtomicFileWriter.WriteAllBytes(path, encoded.ToArray());
	}

	private static byte Premultiply(byte color, byte alpha)
	{
		return (byte)((color * alpha + 127) / 255);
	}

	private static byte Unpremultiply(byte premultipliedColor, byte alpha)
	{
		return (byte)((premultipliedColor * 255 + alpha / 2) / alpha);
	}
}
