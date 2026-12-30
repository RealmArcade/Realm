using System.Text.Json.Nodes;
using Realm.Shared.ModelOptimization;
using Realm.Shared.Services;
using Realm.Shared.Textures;
using SkiaSharp;

namespace Realm.Shared.Generation.Workflows;

public static class WorkflowIntermediateStore
{
	public const string ImageExtension = ".png";
	public const string MeshExtension = ".glb";
	public const string AudioExtension = ".wav";
	public const string AnimationExtension = ".ranim";
	private const string RtexExtension = ".rtex";
	private const string RmeshExtension = ".rmesh";
	private const string RaudExtension = ".raud";
	public static readonly string[] ProprietaryExtensions = [RtexExtension, RmeshExtension, RaudExtension, AnimationExtension];
	public static readonly string[] StandardExtensions = [ImageExtension, MeshExtension, AudioExtension];

	public static bool IsProprietaryExtension(string? extension)
	{
		return MatchesExtension(ProprietaryExtensions, extension);
	}

	public static bool IsSupportedOutputExtension(string? extension)
	{
		return MatchesExtension(ProprietaryExtensions, extension) || MatchesExtension(StandardExtensions, extension);
	}

	private static bool MatchesExtension(string[] candidates, string? extension)
	{
		if (string.IsNullOrWhiteSpace(extension)) return false;
		string normalized = extension.StartsWith('.') ? extension : "." + extension;
		foreach (string candidate in candidates)
		{
			if (string.Equals(candidate, normalized, StringComparison.OrdinalIgnoreCase)) return true;
		}

		return false;
	}

	public static string CreateTempDirectory()
	{
		string path = Path.Combine(Path.GetTempPath(), $"realm_workflow_{Guid.NewGuid():N}");
		Directory.CreateDirectory(path);
		return path;
	}

	public static void DeleteTempDirectory(string? path)
	{
		if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;
		try
		{
			Directory.Delete(path, true);
		}
		catch
		{
		}
	}

	public static GenerationResult ImportImage(string sourceImagePath, string outputPngPath)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(sourceImagePath) || !File.Exists(sourceImagePath))
			{
				return new GenerationResult(false, Error: $"Source image not found: {sourceImagePath}");
			}

			using SKBitmap? bitmap = DecodeImage(sourceImagePath);
			if (bitmap == null)
			{
				return new GenerationResult(false, Error: $"Could not decode source image: {Path.GetFileName(sourceImagePath)}");
			}

			return WritePng(bitmap, outputPngPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	public static GenerationResult StoreImage(string rawImagePath, string outputPngPath)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(rawImagePath) || !File.Exists(rawImagePath))
			{
				return new GenerationResult(false, Error: $"Image not found: {rawImagePath}");
			}

			string extension = Path.GetExtension(rawImagePath);
			if (string.Equals(extension, ImageExtension, StringComparison.OrdinalIgnoreCase))
			{
				CopyFileIfDifferent(rawImagePath, outputPngPath);
				return new GenerationResult(true, outputPngPath);
			}

			using SKBitmap? bitmap = DecodeImage(rawImagePath);
			if (bitmap == null)
			{
				return new GenerationResult(false, Error: $"Could not decode image: {rawImagePath}");
			}

			return WritePng(bitmap, outputPngPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	private static SKBitmap? DecodeImage(string imagePath)
	{
		string extension = Path.GetExtension(imagePath);
		if (string.Equals(extension, RtexExtension, StringComparison.OrdinalIgnoreCase))
		{
			return TextureConverter.ExtractImageFromRtex(imagePath);
		}

		return SKBitmap.Decode(imagePath);
	}

	private static GenerationResult WritePng(SKBitmap bitmap, string outputPngPath)
	{
		try
		{
			string? directory = Path.GetDirectoryName(outputPngPath);
			if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
			using SKImage image = SKImage.FromBitmap(bitmap);
			using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
			AtomicFileWriter.WriteAllBytes(outputPngPath, data.ToArray());
			return new GenerationResult(true, outputPngPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	public static GenerationResult ExtractImageAsPng(string sourceImagePath, string outputPngPath)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(sourceImagePath) || !File.Exists(sourceImagePath))
			{
				return new GenerationResult(false, Error: $"Image not found: {sourceImagePath}");
			}

			string extension = Path.GetExtension(sourceImagePath);
			if (string.Equals(extension, ImageExtension, StringComparison.OrdinalIgnoreCase))
			{
				CopyFileIfDifferent(sourceImagePath, outputPngPath);
				return new GenerationResult(true, outputPngPath);
			}

			using SKBitmap? image = DecodeImage(sourceImagePath);
			if (image == null)
			{
				return new GenerationResult(false, Error: $"Could not decode workflow image: {sourceImagePath}");
			}

			return WritePng(image, outputPngPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	public static GenerationResult CropAndFitSquare(string sourceImagePath, string outputImagePath, int size)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(sourceImagePath) || !File.Exists(sourceImagePath))
			{
				return new GenerationResult(false, Error: $"Image not found: {sourceImagePath}");
			}

			using SKBitmap? source = SKBitmap.Decode(sourceImagePath);
			if (source == null)
			{
				return new GenerationResult(false, Error: $"Could not decode image: {sourceImagePath}");
			}

			int minX = source.Width;
			int minY = source.Height;
			int maxX = -1;
			int maxY = -1;
			for (int y = 0; y < source.Height; y++)
			{
				for (int x = 0; x < source.Width; x++)
				{
					if (source.GetPixel(x, y).Alpha <= 8) continue;
					if (x < minX) minX = x;
					if (y < minY) minY = y;
					if (x > maxX) maxX = x;
					if (y > maxY) maxY = y;
				}
			}

			if (maxX < minX || maxY < minY)
			{
				minX = 0;
				minY = 0;
				maxX = source.Width - 1;
				maxY = source.Height - 1;
			}

			int cropWidth = maxX - minX + 1;
			int cropHeight = maxY - minY + 1;
			double scale = Math.Min((double)size / cropWidth, (double)size / cropHeight);
			int scaledWidth = Math.Max(1, Math.Min(size, (int)Math.Round(cropWidth * scale)));
			int scaledHeight = Math.Max(1, Math.Min(size, (int)Math.Round(cropHeight * scale)));
			float offsetX = (size - scaledWidth) / 2f;
			float offsetY = (size - scaledHeight) / 2f;

			var targetInfo = new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
			using var output = new SKBitmap(targetInfo);
			using (var canvas = new SKCanvas(output))
			{
				canvas.Clear(SKColors.Transparent);
				using SKImage sourceImage = SKImage.FromBitmap(source);
				var sourceRect = new SKRect(minX, minY, maxX + 1, maxY + 1);
				var destinationRect = new SKRect(offsetX, offsetY, offsetX + scaledWidth, offsetY + scaledHeight);
				canvas.DrawImage(sourceImage, sourceRect, destinationRect, new SKSamplingOptions(SKCubicResampler.Mitchell));
			}

			return WritePng(output, outputImagePath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	public static GenerationResult StoreMesh(string rawGlbPath, string outputGlbPath)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(rawGlbPath) || !File.Exists(rawGlbPath))
			{
				return new GenerationResult(false, Error: $"Mesh not found: {rawGlbPath}");
			}

			byte[] glbBytes = File.ReadAllBytes(rawGlbPath);
			if (glbBytes.Length < 4 || glbBytes[0] != (byte)'g' || glbBytes[1] != (byte)'l' || glbBytes[2] != (byte)'T' || glbBytes[3] != (byte)'F')
			{
				return new GenerationResult(false, Error: $"Mesh output is not a GLB file: {rawGlbPath}");
			}

			if (GlbSizeNormalizer.TryNormalizeToTargetSize(glbBytes, GlbSizeNormalizer.DefaultTargetSizeMeters, out byte[] normalizedGlbBytes))
			{
				glbBytes = normalizedGlbBytes;
			}

			AtomicFileWriter.WriteAllBytes(outputGlbPath, glbBytes);
			return new GenerationResult(true, outputGlbPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	public static GenerationResult StoreRawGlb(string rawGlbPath, string outputGlbPath)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(rawGlbPath) || !File.Exists(rawGlbPath))
			{
				return new GenerationResult(false, Error: $"Mesh not found: {rawGlbPath}");
			}

			byte[] glbBytes = File.ReadAllBytes(rawGlbPath);
			if (glbBytes.Length < 4 || glbBytes[0] != (byte)'g' || glbBytes[1] != (byte)'l' || glbBytes[2] != (byte)'T' || glbBytes[3] != (byte)'F')
			{
				return new GenerationResult(false, Error: $"Mesh output is not a GLB file: {rawGlbPath}");
			}

			AtomicFileWriter.WriteAllBytes(outputGlbPath, glbBytes);
			return new GenerationResult(true, outputGlbPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	public static GenerationResult ExtractMeshAsGlb(string sourceMeshPath, string outputGlbPath)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(sourceMeshPath) || !File.Exists(sourceMeshPath))
			{
				return new GenerationResult(false, Error: $"Mesh not found: {sourceMeshPath}");
			}

			if (!string.Equals(Path.GetExtension(sourceMeshPath), MeshExtension, StringComparison.OrdinalIgnoreCase))
			{
				return new GenerationResult(false, Error: $"Expected a GLB mesh: {sourceMeshPath}");
			}

			CopyFileIfDifferent(sourceMeshPath, outputGlbPath);
			return new GenerationResult(true, outputGlbPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	public static GenerationResult StoreAudio(string rawAudioPath, string outputAudioPath)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(rawAudioPath) || !File.Exists(rawAudioPath))
			{
				return new GenerationResult(false, Error: $"Audio not found: {rawAudioPath}");
			}

			if (!string.Equals(Path.GetExtension(rawAudioPath), Path.GetExtension(outputAudioPath), StringComparison.OrdinalIgnoreCase))
			{
				return new GenerationResult(false, Error: $"Audio format mismatch: {Path.GetFileName(rawAudioPath)} -> {Path.GetFileName(outputAudioPath)}");
			}

			CopyFileIfDifferent(rawAudioPath, outputAudioPath);
			return new GenerationResult(true, outputAudioPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	private static void CopyFileIfDifferent(string sourcePath, string destinationPath)
	{
		if (string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(destinationPath), StringComparison.OrdinalIgnoreCase)) return;
		string? directory = Path.GetDirectoryName(destinationPath);
		if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
		File.Copy(sourcePath, destinationPath, true);
	}
}
