using Realm.Shared.Services;
using SkiaSharp;

namespace Realm.Shared.Generation;

public static class SeamlessTextureProcessor
{
	public const int DefaultSeamThickness = 56;
	public const float DefaultMaskBlurRadius = 8.0f;

	private static readonly (float X, float Y)[] PerlinGradients2D =
	[
		(1f, 0f), (-1f, 0f), (0f, 1f), (0f, -1f),
		(0.70710678f, 0.70710678f), (-0.70710678f, 0.70710678f),
		(0.70710678f, -0.70710678f), (-0.70710678f, -0.70710678f)
	];

	public static GenerationResult CreateMaskedSeamlessInput(
		string sourceImagePath,
		string maskedImagePath,
		long seed,
		int seamThickness = DefaultSeamThickness,
		float maskBlurRadius = DefaultMaskBlurRadius)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(sourceImagePath) || !File.Exists(sourceImagePath))
			{
				return new GenerationResult(false, Error: $"Image not found: {sourceImagePath}");
			}

			using SKBitmap? sourceBitmap = SKBitmap.Decode(sourceImagePath);
			if (sourceBitmap == null)
			{
				return new GenerationResult(false, Error: $"Could not decode image: {Path.GetFileName(sourceImagePath)}");
			}

			int width = sourceBitmap.Width;
			int height = sourceBitmap.Height;
			using SKBitmap shiftedOriginal = ShiftImageToroidal(sourceBitmap, width / 2, height / 2);
			float[,] mask = GenerateGaussianBlurredSeamMask(width, height, seamThickness, maskBlurRadius, seed);
			using SKBitmap rgbaBitmap = CreateRgbaWithMask(shiftedOriginal, mask);
			SaveBitmapToPng(rgbaBitmap, maskedImagePath);
			return new GenerationResult(true, maskedImagePath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	public static GenerationResult CompositeSeamlessResult(
		string sourceImagePath,
		string inpaintImagePath,
		string outputImagePath,
		long seed,
		int seamThickness = DefaultSeamThickness,
		float maskBlurRadius = DefaultMaskBlurRadius)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(sourceImagePath) || !File.Exists(sourceImagePath))
			{
				return new GenerationResult(false, Error: $"Image not found: {sourceImagePath}");
			}

			if (string.IsNullOrWhiteSpace(inpaintImagePath) || !File.Exists(inpaintImagePath))
			{
				return new GenerationResult(false, Error: $"Inpaint image not found: {inpaintImagePath}");
			}

			using SKBitmap? sourceBitmap = SKBitmap.Decode(sourceImagePath);
			if (sourceBitmap == null)
			{
				return new GenerationResult(false, Error: $"Could not decode image: {Path.GetFileName(sourceImagePath)}");
			}

			using SKBitmap? inpaintBitmap = SKBitmap.Decode(inpaintImagePath);
			if (inpaintBitmap == null)
			{
				return new GenerationResult(false, Error: $"Could not decode inpaint image: {Path.GetFileName(inpaintImagePath)}");
			}

			if (inpaintBitmap.Width != sourceBitmap.Width || inpaintBitmap.Height != sourceBitmap.Height)
			{
				return new GenerationResult(false, Error: $"Inpaint image dimensions {inpaintBitmap.Width}x{inpaintBitmap.Height} do not match source dimensions {sourceBitmap.Width}x{sourceBitmap.Height}.");
			}

			int width = sourceBitmap.Width;
			int height = sourceBitmap.Height;
			int shiftX = width / 2;
			int shiftY = height / 2;
			using SKBitmap shiftedOriginal = ShiftImageToroidal(sourceBitmap, shiftX, shiftY);
			float[,] mask = GenerateGaussianBlurredSeamMask(width, height, seamThickness, maskBlurRadius, seed);
			using SKBitmap compositedShifted = CompositeImages(shiftedOriginal, inpaintBitmap, mask);
			using SKBitmap finalSeamless = ShiftImageToroidal(compositedShifted, shiftX, shiftY);
			SaveBitmapToPng(finalSeamless, outputImagePath);
			return new GenerationResult(true, outputImagePath);
		}
		catch (Exception ex)
		{
			return new GenerationResult(false, Error: ex.Message);
		}
	}

	public static SKBitmap ShiftImageToroidal(SKBitmap src, int shiftX, int shiftY)
	{
		int width = src.Width;
		int height = src.Height;
		var result = new SKBitmap(width, height, src.ColorType, src.AlphaType);

		for (int y = 0; y < height; y++)
		{
			int srcY = ((y - shiftY) % height + height) % height;
			for (int x = 0; x < width; x++)
			{
				int srcX = ((x - shiftX) % width + width) % width;
				result.SetPixel(x, y, src.GetPixel(srcX, srcY));
			}
		}

		return result;
	}

	public static float PeriodicPerlin2D(float x, float y, int width, int height, int periodX, int periodY, int seed)
	{
		float u = (x / width) * periodX;
		float v = (y / height) * periodY;

		int x0 = (int)MathF.Floor(u);
		int y0 = (int)MathF.Floor(v);
		int x1 = x0 + 1;
		int y1 = y0 + 1;

		float tx = u - x0;
		float ty = v - y0;

		int x0Wrap = ((x0 % periodX) + periodX) % periodX;
		int x1Wrap = ((x1 % periodX) + periodX) % periodX;
		int y0Wrap = ((y0 % periodY) + periodY) % periodY;
		int y1Wrap = ((y1 % periodY) + periodY) % periodY;

		float g00 = Grad2D(x0Wrap, y0Wrap, seed, tx, ty);
		float g10 = Grad2D(x1Wrap, y0Wrap, seed, tx - 1.0f, ty);
		float g01 = Grad2D(x0Wrap, y1Wrap, seed, tx, ty - 1.0f);
		float g11 = Grad2D(x1Wrap, y1Wrap, seed, tx - 1.0f, ty - 1.0f);

		float fx = Fade(tx);
		float fy = Fade(ty);

		float xInterp0 = g00 + fx * (g10 - g00);
		float xInterp1 = g01 + fx * (g11 - g01);

		return xInterp0 + fy * (xInterp1 - xInterp0);
	}

	public static float PeriodicPerlinFbm(
		float x, float y,
		int width, int height,
		int basePeriodX = 4, int basePeriodY = 4,
		int octaves = 3, float persistence = 0.5f,
		int seed = 1337)
	{
		float total = 0f;
		float maxAmp = 0f;
		float amp = 1f;
		int periodX = basePeriodX;
		int periodY = basePeriodY;
		int curSeed = seed;

		for (int i = 0; i < octaves; i++)
		{
			float n = PeriodicPerlin2D(x, y, width, height, periodX, periodY, curSeed);
			total += n * amp;
			maxAmp += amp;
			amp *= persistence;
			periodX *= 2;
			periodY *= 2;
			curSeed = unchecked(curSeed * 31 + 1013);
		}

		return total / maxAmp;
	}

	public static float[,] GenerateGaussianBlurredSeamMask(
		int width,
		int height,
		int seamThickness,
		float blurRadius,
		long? seed = null,
		float noiseStretch = 0.5f,
		float noiseWarp = 0.35f)
	{
		int cx = width / 2;
		int cy = height / 2;
		float th = seamThickness / 2.0f;
		int seedInt = seed.HasValue ? unchecked((int)seed.Value) : Random.Shared.Next();

		float maxStretch = th * noiseStretch;
		float maxWarp = th * noiseWarp;

		float[,] mask = new float[width, height];
		for (int y = 0; y < height; y++)
		{
			for (int x = 0; x < width; x++)
			{
				bool inSeam = false;

				float warpX = PeriodicPerlinFbm(x, y, width, height, 4, 4, 3, 0.5f, seedInt);
				float stretchV = PeriodicPerlinFbm(x, y, width, height, 4, 4, 2, 0.5f, unchecked(seedInt + 22222));
				float px = x + warpX * maxWarp;
				float thV = MathF.Max(th * 0.65f, th + stretchV * maxStretch);
				if (MathF.Abs(px - cx) < thV)
				{
					inSeam = true;
				}

				if (!inSeam)
				{
					float warpY = PeriodicPerlinFbm(x, y, width, height, 4, 4, 3, 0.5f, unchecked(seedInt + 54321));
					float stretchH = PeriodicPerlinFbm(x, y, width, height, 4, 4, 2, 0.5f, unchecked(seedInt + 11111));
					float py = y + warpY * maxWarp;
					float thH = MathF.Max(th * 0.65f, th + stretchH * maxStretch);
					if (MathF.Abs(py - cy) < thH)
					{
						inSeam = true;
					}
				}

				mask[x, y] = inSeam ? 0f : 255f;
			}
		}

		if (blurRadius <= 0.01f)
		{
			return mask;
		}

		return ApplyGaussianBlur2D(mask, width, height, blurRadius, wrapX: true, wrapY: true);
	}

	public static float[,] ApplyGaussianBlur2D(
		float[,] matrix,
		int width,
		int height,
		float blurRadius,
		bool wrapX = true,
		bool wrapY = true)
	{
		if (blurRadius <= 0.01f)
		{
			return (float[,])matrix.Clone();
		}

		int radius = Math.Max(1, (int)Math.Ceiling(3.0f * blurRadius));
		int kernelSize = radius * 2 + 1;
		float[] kernel = new float[kernelSize];
		float sum = 0f;
		float twoSigmaSq = 2.0f * blurRadius * blurRadius;

		for (int i = -radius; i <= radius; i++)
		{
			float weight = MathF.Exp(-(i * i) / twoSigmaSq);
			kernel[i + radius] = weight;
			sum += weight;
		}
		for (int i = 0; i < kernelSize; i++)
		{
			kernel[i] /= sum;
		}

		float[,] temp = new float[width, height];
		for (int y = 0; y < height; y++)
		{
			for (int x = 0; x < width; x++)
			{
				float acc = 0f;
				for (int k = -radius; k <= radius; k++)
				{
					int sampleX = wrapX ? ((x + k) % width + width) % width : Math.Clamp(x + k, 0, width - 1);
					acc += matrix[sampleX, y] * kernel[k + radius];
				}
				temp[x, y] = acc;
			}
		}

		float[,] blurred = new float[width, height];
		for (int y = 0; y < height; y++)
		{
			for (int x = 0; x < width; x++)
			{
				float acc = 0f;
				for (int k = -radius; k <= radius; k++)
				{
					int sampleY = wrapY ? ((y + k) % height + height) % height : Math.Clamp(y + k, 0, height - 1);
					acc += temp[x, sampleY] * kernel[k + radius];
				}
				blurred[x, y] = Math.Clamp(acc, 0f, 255f);
			}
		}

		return blurred;
	}

	public static SKBitmap CreateRgbaWithMask(SKBitmap shiftedImage, float[,] mask)
	{
		int width = shiftedImage.Width;
		int height = shiftedImage.Height;
		var rgbaBitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);

		for (int y = 0; y < height; y++)
		{
			for (int x = 0; x < width; x++)
			{
				var srcColor = shiftedImage.GetPixel(x, y);
				byte alpha = (byte)Math.Clamp((int)Math.Round(mask[x, y]), 0, 255);
				rgbaBitmap.SetPixel(x, y, new SKColor(srcColor.Red, srcColor.Green, srcColor.Blue, alpha));
			}
		}

		return rgbaBitmap;
	}

	public static SKBitmap CompositeImages(SKBitmap shiftedOriginal, SKBitmap inpaintResult, float[,] mask)
	{
		int width = shiftedOriginal.Width;
		int height = shiftedOriginal.Height;
		var composited = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);

		for (int y = 0; y < height; y++)
		{
			for (int x = 0; x < width; x++)
			{
				var origColor = shiftedOriginal.GetPixel(x, y);
				var inpaintColor = inpaintResult.GetPixel(x, y);

				float origWeight = mask[x, y] / 255f;
				float inpaintWeight = 1f - origWeight;

				float blendedR = origColor.Red * origWeight + inpaintColor.Red * inpaintWeight;
				float blendedG = origColor.Green * origWeight + inpaintColor.Green * inpaintWeight;
				float blendedB = origColor.Blue * origWeight + inpaintColor.Blue * inpaintWeight;
				float blendedA = origColor.Alpha * origWeight + inpaintColor.Alpha * inpaintWeight;

				byte r = (byte)Math.Clamp((int)Math.Round(blendedR), 0, 255);
				byte g = (byte)Math.Clamp((int)Math.Round(blendedG), 0, 255);
				byte b = (byte)Math.Clamp((int)Math.Round(blendedB), 0, 255);
				byte a = (byte)Math.Clamp((int)Math.Round(blendedA), 0, 255);

				composited.SetPixel(x, y, new SKColor(r, g, b, a));
			}
		}

		return composited;
	}

	private static int Hash2D(int x, int y, int seed)
	{
		unchecked
		{
			uint h = (uint)(seed ^ (x * 374761393) ^ (y * 668265263));
			h = (h ^ (h >> 13)) * 1274126177;
			return (int)(h ^ (h >> 16));
		}
	}

	private static float Grad2D(int x, int y, int seed, float dx, float dy)
	{
		int h = Hash2D(x, y, seed) & 7;
		var g = PerlinGradients2D[h];
		return g.X * dx + g.Y * dy;
	}

	private static float Fade(float t)
	{
		return t * t * t * (t * (t * 6.0f - 15.0f) + 10.0f);
	}

	private static void SaveBitmapToPng(SKBitmap bitmap, string outputPath)
	{
		string? directory = Path.GetDirectoryName(outputPath);
		if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
		using SKImage image = SKImage.FromBitmap(bitmap);
		using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
		AtomicFileWriter.WriteAllBytes(outputPath, data.ToArray());
	}
}
