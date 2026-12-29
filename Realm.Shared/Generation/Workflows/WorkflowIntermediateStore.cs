using System.Text.Json.Nodes;
using Realm.Shared.Audio;
using Realm.Shared.ModelOptimization;
using Realm.Shared.Services;
using Realm.Shared.Textures;
using SkiaSharp;

namespace Realm.Shared.Generation.Workflows;

public static class WorkflowIntermediateStore
{
	public const string ImageExtension = ".rtex";
	public const string MeshExtension = ".rmesh";
	public const string AudioExtension = ".raud";
	public const string AnimationExtension = ".ranim";
	private const string ComfyOutputSourcesSuffix = ".comfy_sources";
	public static readonly string[] ProprietaryExtensions = [ImageExtension, MeshExtension, AudioExtension, AnimationExtension];

	public static bool IsProprietaryExtension(string? extension)
	{
		if (string.IsNullOrWhiteSpace(extension)) return false;
		string normalized = extension.StartsWith('.') ? extension : "." + extension;
		foreach (string candidate in ProprietaryExtensions)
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
			foreach (string sourcesPath in Directory.EnumerateFiles(path, "*" + ComfyOutputSourcesSuffix))
			{
				CleanupComfyOutputSourcesFile(sourcesPath);
			}
		}
		catch
		{
		}
		try
		{
			Directory.Delete(path, true);
		}
		catch
		{
		}
	}

	public static void CleanupComfyOutputSources(string generatedOutputPath)
	{
		if (string.IsNullOrWhiteSpace(generatedOutputPath)) return;
		CleanupComfyOutputSourcesFile(generatedOutputPath + ComfyOutputSourcesSuffix);
	}

	private static void CleanupComfyOutputSourcesFile(string sourcesFilePath)
	{
		if (!File.Exists(sourcesFilePath)) return;
		try
		{
			foreach (string line in File.ReadAllLines(sourcesFilePath))
			{
				string sourcePath = line.Trim();
				if (sourcePath.Length == 0) continue;
				try
				{
					File.Delete(sourcePath);
				}
				catch
				{
				}
			}
		}
		catch
		{
		}
		try
		{
			File.Delete(sourcesFilePath);
		}
		catch
		{
		}
	}

	public static GenerationResult ImportImage(string sourceImagePath, string outputRtexPath)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(sourceImagePath) || !File.Exists(sourceImagePath))
			{
				return new GenerationResult(false, Error: $"Source image not found: {sourceImagePath}");
			}

			string extension = Path.GetExtension(sourceImagePath).ToLowerInvariant();
			using SKBitmap? bitmap = extension == ImageExtension
				? TextureConverter.ExtractImageFromRtex(sourceImagePath)
				: SKBitmap.Decode(sourceImagePath);
			if (bitmap == null)
			{
				return new GenerationResult(false, Error: $"Could not decode source image: {Path.GetFileName(sourceImagePath)}");
			}

			return StoreImageBitmap(bitmap, outputRtexPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	public static GenerationResult StoreImage(string rawImagePath, string outputRtexPath)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(rawImagePath) || !File.Exists(rawImagePath))
			{
				return new GenerationResult(false, Error: $"Image not found: {rawImagePath}");
			}

			using SKBitmap? bitmap = SKBitmap.Decode(rawImagePath);
			if (bitmap == null)
			{
				return new GenerationResult(false, Error: $"Could not decode image: {rawImagePath}");
			}

			GenerationResult storeResult = StoreImageBitmap(bitmap, outputRtexPath);
			if (storeResult.Success) CleanupComfyOutputSources(rawImagePath);
			return storeResult;
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	private static GenerationResult StoreImageBitmap(SKBitmap bitmap, string outputRtexPath)
	{
		try
		{
			byte[] layer = TextureConverter.EncodeWebp(bitmap, lossless: true);
			var metadata = new JsonObject
			{
				["format"] = RtexFile.Format,
				["type"] = "workflow_intermediate",
				["layers"] = 1
			};
			byte[] rtexBytes = RtexFile.Build(metadata.ToJsonString(), [layer]);
			AtomicFileWriter.WriteAllBytes(outputRtexPath, rtexBytes);
			return new GenerationResult(true, outputRtexPath);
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

			string extension = Path.GetExtension(sourceImagePath).ToLowerInvariant();
			if (extension != ImageExtension)
			{
				CopyFileIfDifferent(sourceImagePath, outputPngPath);
				return new GenerationResult(true, outputPngPath);
			}

			using SKBitmap? image = TextureConverter.ExtractImageFromRtex(sourceImagePath);
			if (image == null)
			{
				return new GenerationResult(false, Error: $"Could not decode workflow image: {sourceImagePath}");
			}

			string? directory = Path.GetDirectoryName(outputPngPath);
			if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
			using SKImage skImage = SKImage.FromBitmap(image);
			using SKData data = skImage.Encode(SKEncodedImageFormat.Png, 100);
			using FileStream stream = File.Create(outputPngPath);
			data.SaveTo(stream);
			return new GenerationResult(true, outputPngPath);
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

			string? directory = Path.GetDirectoryName(outputImagePath);
			if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
			using SKImage framedImage = SKImage.FromBitmap(output);
			using SKData data = framedImage.Encode(SKEncodedImageFormat.Png, 100);
			using FileStream stream = File.Create(outputImagePath);
			data.SaveTo(stream);
			return new GenerationResult(true, outputImagePath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	public static GenerationResult StoreMesh(string rawGlbPath, string outputRmeshPath)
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

			var metadata = new JsonObject
			{
				["format"] = RmeshFile.Format,
				["asset_type"] = "Prop",
				["is_compressed"] = true,
				["team_color"] = false
			};
			byte[] rmeshBytes = RmeshFile.Build(metadata.ToJsonString(), glbBytes, compressed: true);
			AtomicFileWriter.WriteAllBytes(outputRmeshPath, rmeshBytes);
			CleanupComfyOutputSources(rawGlbPath);
			return new GenerationResult(true, outputRmeshPath);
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

			string extension = Path.GetExtension(sourceMeshPath).ToLowerInvariant();
			if (extension != MeshExtension)
			{
				CopyFileIfDifferent(sourceMeshPath, outputGlbPath);
				return new GenerationResult(true, outputGlbPath);
			}

			byte[]? glbBytes = RmeshFile.GetGlbBytesFromFile(sourceMeshPath);
			if (glbBytes == null || glbBytes.Length == 0)
			{
				return new GenerationResult(false, Error: $"Could not decode workflow mesh: {sourceMeshPath}");
			}

			AtomicFileWriter.WriteAllBytes(outputGlbPath, glbBytes);
			return new GenerationResult(true, outputGlbPath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	public static GenerationResult StoreAudio(string rawAudioPath, string outputRaudPath, string assetType)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(rawAudioPath) || !File.Exists(rawAudioPath))
			{
				return new GenerationResult(false, Error: $"Audio not found: {rawAudioPath}");
			}

			AudioConversionResult result = AudioConverter.ConvertToRaud(rawAudioPath, outputRaudPath, assetType);
			if (!result.Success)
			{
				return new GenerationResult(false, Error: string.IsNullOrWhiteSpace(result.ErrorMessage) ? "Audio conversion failed." : result.ErrorMessage);
			}

			CleanupComfyOutputSources(rawAudioPath);
			return new GenerationResult(true, outputRaudPath);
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
