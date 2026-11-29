using System;

namespace Realm.MapGeneration;

public static class MinimapImageFilters
{
	public static MinimapImage Apply(MinimapImage source, MinimapImageFilterSettings settings)
	{
		var image = new MinimapImage(source.Width, source.Height);
		Array.Copy(source.Red, image.Red, source.Red.Length);
		Array.Copy(source.Green, image.Green, source.Green.Length);
		Array.Copy(source.Blue, image.Blue, source.Blue.Length);
		if (settings == null || settings.IsNeutral)
		{
			return image;
		}

		if (settings.DenoiseRadius > 0)
		{
			MedianDenoise(image, settings.DenoiseRadius);
		}

		if (settings.BlurRadius > 0.001f)
		{
			ApplyBlur(image, settings.BlurRadius);
		}

		if (settings.AutoLevels)
		{
			AutoLevels(image);
		}

		if (settings.BlackPoint > 0.0001f || settings.WhitePoint < 0.9999f)
		{
			Levels(image, settings.BlackPoint, settings.WhitePoint);
		}

		if (settings.ExposureStops != 0f)
		{
			float gain = MathF.Pow(2f, settings.ExposureStops);
			ScaleChannels(image, gain, gain, gain);
		}

		if (settings.Temperature != 0f || settings.Tint != 0f)
		{
			float temperature = Math.Clamp(settings.Temperature, -1f, 1f);
			float tint = Math.Clamp(settings.Tint, -1f, 1f);
			ScaleChannels(image, 1f + temperature * 0.3f + tint * 0.15f, 1f - tint * 0.3f, 1f - temperature * 0.3f + tint * 0.15f);
		}

		if (settings.Contrast != 1f)
		{
			float contrast = settings.Contrast;
			for (int index = 0; index < image.Red.Length; index++)
			{
				image.Red[index] = (image.Red[index] - 0.5f) * contrast + 0.5f;
				image.Green[index] = (image.Green[index] - 0.5f) * contrast + 0.5f;
				image.Blue[index] = (image.Blue[index] - 0.5f) * contrast + 0.5f;
			}
		}

		if (settings.Gamma != 1f)
		{
			float gamma = Math.Max(0.05f, settings.Gamma);
			for (int index = 0; index < image.Red.Length; index++)
			{
				image.Red[index] = MathF.Pow(Math.Clamp(image.Red[index], 0f, 1f), gamma);
				image.Green[index] = MathF.Pow(Math.Clamp(image.Green[index], 0f, 1f), gamma);
				image.Blue[index] = MathF.Pow(Math.Clamp(image.Blue[index], 0f, 1f), gamma);
			}
		}

		if (settings.HueShiftDegrees != 0f)
		{
			HueRotate(image, settings.HueShiftDegrees);
		}

		if (settings.Saturation != 1f || settings.Vibrance != 0f)
		{
			Saturate(image, settings.Saturation, settings.Vibrance);
		}

		if (settings.LocalContrast > 0f)
		{
			LocalContrast(image, settings.LocalContrast);
		}

		if (settings.Sharpness > 0f)
		{
			UnsharpMask(image, 1.2f, settings.Sharpness);
		}

		if (settings.ChromaDetail > 0f)
		{
			ChromaDetailBoost(image, settings.ChromaDetail);
		}

		if (settings.PosterizeLevels > 1)
		{
			Posterize(image, settings.PosterizeLevels);
		}

		Clamp(image);
		return image;
	}

	private static void MedianDenoise(MinimapImage image, int radius)
	{
		Array.Copy(SlidingMedian(image.Red, image.Width, image.Height, radius), image.Red, image.Red.Length);
		Array.Copy(SlidingMedian(image.Green, image.Width, image.Height, radius), image.Green, image.Green.Length);
		Array.Copy(SlidingMedian(image.Blue, image.Width, image.Height, radius), image.Blue, image.Blue.Length);
	}

	private static float[] SlidingMedian(float[] channel, int width, int height, int radius)
	{
		var result = new float[channel.Length];
		int windowSize = (radius * 2 + 1) * (radius * 2 + 1);
		int half = windowSize / 2;
		var histogram = new int[256];
		for (int y = 0; y < height; y++)
		{
			Array.Clear(histogram);
			for (int offsetY = -radius; offsetY <= radius; offsetY++)
			{
				int row = Math.Clamp(y + offsetY, 0, height - 1) * width;
				for (int offsetX = -radius; offsetX <= radius; offsetX++)
				{
					histogram[ToHistogramBin(channel[row + Math.Clamp(offsetX, 0, width - 1)])]++;
				}
			}

			int medianBin = FindMedianBin(histogram, half, out int belowCount);
			result[y * width] = medianBin * (1f / 255f);
			for (int x = 1; x < width; x++)
			{
				int removeColumn = Math.Clamp(x - 1 - radius, 0, width - 1);
				int addColumn = Math.Clamp(x + radius, 0, width - 1);
				for (int offsetY = -radius; offsetY <= radius; offsetY++)
				{
					int row = Math.Clamp(y + offsetY, 0, height - 1) * width;
					int removed = ToHistogramBin(channel[row + removeColumn]);
					histogram[removed]--;
					if (removed < medianBin)
					{
						belowCount--;
					}

					int added = ToHistogramBin(channel[row + addColumn]);
					histogram[added]++;
					if (added < medianBin)
					{
						belowCount++;
					}
				}

				medianBin = AdjustMedianBin(histogram, medianBin, half, ref belowCount);
				result[y * width + x] = medianBin * (1f / 255f);
			}
		}

		return result;
	}

	private static int ToHistogramBin(float value)
	{
		return (int)(Math.Clamp(value, 0f, 1f) * 255f + 0.5f);
	}

	private static int FindMedianBin(int[] histogram, int half, out int belowCount)
	{
		int cumulative = 0;
		for (int bin = 0; bin < histogram.Length; bin++)
		{
			int next = cumulative + histogram[bin];
			if (next > half)
			{
				belowCount = cumulative;
				return bin;
			}

			cumulative = next;
		}

		belowCount = cumulative;
		return histogram.Length - 1;
	}

	private static int AdjustMedianBin(int[] histogram, int medianBin, int half, ref int belowCount)
	{
		int bin = medianBin;
		while (bin < histogram.Length - 1 && belowCount + histogram[bin] <= half)
		{
			belowCount += histogram[bin];
			bin++;
		}

		while (bin > 0 && belowCount > half)
		{
			bin--;
			belowCount -= histogram[bin];
		}

		return bin;
	}

	private static float[] BoxBlurChannel(float[] channel, int width, int height, int radius)
	{
		if (radius <= 0)
		{
			return (float[])channel.Clone();
		}

		var integral = new double[(width + 1) * (height + 1)];
		for (int y = 0; y < height; y++)
		{
			double rowSum = 0;
			int sourceRow = y * width;
			int integralRow = (y + 1) * (width + 1);
			int previousRow = y * (width + 1);
			for (int x = 0; x < width; x++)
			{
				rowSum += channel[sourceRow + x];
				integral[integralRow + x + 1] = integral[previousRow + x + 1] + rowSum;
			}
		}

		var result = new float[channel.Length];
		for (int y = 0; y < height; y++)
		{
			int top = Math.Max(0, y - radius);
			int bottom = Math.Min(height, y + radius + 1);
			int topRow = top * (width + 1);
			int bottomRow = bottom * (width + 1);
			for (int x = 0; x < width; x++)
			{
				int left = Math.Max(0, x - radius);
				int right = Math.Min(width, x + radius + 1);
				double sum = integral[bottomRow + right] - integral[topRow + right] - integral[bottomRow + left] + integral[topRow + left];
				result[y * width + x] = (float)(sum / ((bottom - top) * (right - left)));
			}
		}

		return result;
	}

	private static float[] BlurChannel(float[] channel, int width, int height, float radius)
	{
		float sigma = MathF.Max(0.1f, radius * 0.5f);
		int kernelRadius = Math.Max(1, (int)MathF.Ceiling(sigma * 3f));
		int kernelLength = kernelRadius * 2 + 1;
		var kernel = new float[kernelLength];
		float total = 0f;
		for (int index = 0; index < kernelLength; index++)
		{
			float offset = index - kernelRadius;
			float value = MathF.Exp(-(offset * offset) / (2f * sigma * sigma));
			kernel[index] = value;
			total += value;
		}

		for (int index = 0; index < kernelLength; index++)
		{
			kernel[index] /= total;
		}

		var horizontal = new float[channel.Length];
		for (int y = 0; y < height; y++)
		{
			int row = y * width;
			for (int x = 0; x < width; x++)
			{
				float sum = 0f;
				for (int index = 0; index < kernelLength; index++)
				{
					int sampleX = Math.Clamp(x + index - kernelRadius, 0, width - 1);
					sum += channel[row + sampleX] * kernel[index];
				}

				horizontal[row + x] = sum;
			}
		}

		var result = new float[channel.Length];
		for (int y = 0; y < height; y++)
		{
			for (int x = 0; x < width; x++)
			{
				float sum = 0f;
				for (int index = 0; index < kernelLength; index++)
				{
					int sampleY = Math.Clamp(y + index - kernelRadius, 0, height - 1);
					sum += horizontal[sampleY * width + x] * kernel[index];
				}

				result[y * width + x] = sum;
			}
		}

		return result;
	}

	private static void ApplyBlur(MinimapImage image, float radius)
	{
		int boxRadius = Math.Max(1, (int)MathF.Round(radius));
		float[] red = image.Red;
		float[] green = image.Green;
		float[] blue = image.Blue;
		for (int pass = 0; pass < 3; pass++)
		{
			red = BoxBlurChannel(red, image.Width, image.Height, boxRadius);
			green = BoxBlurChannel(green, image.Width, image.Height, boxRadius);
			blue = BoxBlurChannel(blue, image.Width, image.Height, boxRadius);
		}

		Array.Copy(red, image.Red, image.Red.Length);
		Array.Copy(green, image.Green, image.Green.Length);
		Array.Copy(blue, image.Blue, image.Blue.Length);
	}

	private static void AutoLevels(MinimapImage image)
	{
		float[] luminance = image.BuildLuminance();
		var histogram = new int[256];
		for (int index = 0; index < luminance.Length; index++)
		{
			histogram[Math.Clamp((int)(luminance[index] * 255f), 0, 255)]++;
		}

		int low = PercentileIndex(histogram, luminance.Length, 0.005f);
		int high = PercentileIndex(histogram, luminance.Length, 0.995f);
		if (high <= low)
		{
			return;
		}

		Levels(image, low / 255f, (high + 1) / 255f);
	}

	private static int PercentileIndex(int[] histogram, int count, float percentile)
	{
		int target = Math.Max(1, (int)(count * percentile));
		int seen = 0;
		for (int index = 0; index < histogram.Length; index++)
		{
			seen += histogram[index];
			if (seen >= target)
			{
				return index;
			}
		}

		return histogram.Length - 1;
	}

	private static void Levels(MinimapImage image, float blackPoint, float whitePoint)
	{
		float black = Math.Clamp(blackPoint, 0f, 0.99f);
		float white = Math.Clamp(whitePoint, black + 0.01f, 1f);
		float scale = 1f / (white - black);
		for (int index = 0; index < image.Red.Length; index++)
		{
			image.Red[index] = (image.Red[index] - black) * scale;
			image.Green[index] = (image.Green[index] - black) * scale;
			image.Blue[index] = (image.Blue[index] - black) * scale;
		}
	}

	private static void ScaleChannels(MinimapImage image, float redGain, float greenGain, float blueGain)
	{
		for (int index = 0; index < image.Red.Length; index++)
		{
			image.Red[index] *= redGain;
			image.Green[index] *= greenGain;
			image.Blue[index] *= blueGain;
		}
	}

	private static void HueRotate(MinimapImage image, float degrees)
	{
		float radians = degrees * MathF.PI / 180f;
		float cosine = MathF.Cos(radians);
		float sine = MathF.Sin(radians);
		float m00 = 0.213f + cosine * 0.787f - sine * 0.213f;
		float m01 = 0.715f - cosine * 0.715f - sine * 0.715f;
		float m02 = 0.072f - cosine * 0.072f + sine * 0.928f;
		float m10 = 0.213f - cosine * 0.213f + sine * 0.143f;
		float m11 = 0.715f + cosine * 0.285f + sine * 0.140f;
		float m12 = 0.072f - cosine * 0.072f - sine * 0.283f;
		float m20 = 0.213f - cosine * 0.213f - sine * 0.787f;
		float m21 = 0.715f - cosine * 0.715f + sine * 0.715f;
		float m22 = 0.072f + cosine * 0.928f + sine * 0.072f;
		for (int index = 0; index < image.Red.Length; index++)
		{
			float red = image.Red[index];
			float green = image.Green[index];
			float blue = image.Blue[index];
			image.Red[index] = red * m00 + green * m01 + blue * m02;
			image.Green[index] = red * m10 + green * m11 + blue * m12;
			image.Blue[index] = red * m20 + green * m21 + blue * m22;
		}
	}

	private static void Saturate(MinimapImage image, float saturation, float vibrance)
	{
		for (int index = 0; index < image.Red.Length; index++)
		{
			float red = image.Red[index];
			float green = image.Green[index];
			float blue = image.Blue[index];
			float luminance = red * 0.2126f + green * 0.7152f + blue * 0.0722f;
			float factor = saturation;
			if (vibrance != 0f)
			{
				float maximum = MathF.Max(red, MathF.Max(green, blue));
				float minimum = MathF.Min(red, MathF.Min(green, blue));
				float existing = maximum <= 0.0001f ? 0f : (maximum - minimum) / maximum;
				factor += vibrance * (1f - Math.Clamp(existing, 0f, 1f));
			}

			image.Red[index] = luminance + (red - luminance) * factor;
			image.Green[index] = luminance + (green - luminance) * factor;
			image.Blue[index] = luminance + (blue - luminance) * factor;
		}
	}

	private static void LocalContrast(MinimapImage image, float amount)
	{
		int radius = Math.Max(6, Math.Min(image.Width, image.Height) / 24);
		float[] luminance = image.BuildLuminance();
		float[] blurred = BoxBlurChannel(luminance, image.Width, image.Height, radius);
		for (int index = 0; index < image.Red.Length; index++)
		{
			float detail = (luminance[index] - blurred[index]) * amount;
			image.Red[index] += detail;
			image.Green[index] += detail;
			image.Blue[index] += detail;
		}
	}

	private static void UnsharpMask(MinimapImage image, float radius, float amount)
	{
		float[] blurredRed = BlurChannel(image.Red, image.Width, image.Height, radius);
		float[] blurredGreen = BlurChannel(image.Green, image.Width, image.Height, radius);
		float[] blurredBlue = BlurChannel(image.Blue, image.Width, image.Height, radius);
		for (int index = 0; index < image.Red.Length; index++)
		{
			image.Red[index] += (image.Red[index] - blurredRed[index]) * amount;
			image.Green[index] += (image.Green[index] - blurredGreen[index]) * amount;
			image.Blue[index] += (image.Blue[index] - blurredBlue[index]) * amount;
		}
	}

	private static void ChromaDetailBoost(MinimapImage image, float amount)
	{
		var chromaRed = new float[image.Red.Length];
		var chromaGreen = new float[image.Green.Length];
		var chromaBlue = new float[image.Blue.Length];
		var luminance = new float[image.Red.Length];
		for (int index = 0; index < image.Red.Length; index++)
		{
			float luma = image.Red[index] * 0.2126f + image.Green[index] * 0.7152f + image.Blue[index] * 0.0722f;
			luminance[index] = luma;
			chromaRed[index] = image.Red[index] - luma;
			chromaGreen[index] = image.Green[index] - luma;
			chromaBlue[index] = image.Blue[index] - luma;
		}

		float[] blurredRed = BlurChannel(chromaRed, image.Width, image.Height, 2f);
		float[] blurredGreen = BlurChannel(chromaGreen, image.Width, image.Height, 2f);
		float[] blurredBlue = BlurChannel(chromaBlue, image.Width, image.Height, 2f);
		for (int index = 0; index < image.Red.Length; index++)
		{
			image.Red[index] = luminance[index] + chromaRed[index] + (chromaRed[index] - blurredRed[index]) * amount;
			image.Green[index] = luminance[index] + chromaGreen[index] + (chromaGreen[index] - blurredGreen[index]) * amount;
			image.Blue[index] = luminance[index] + chromaBlue[index] + (chromaBlue[index] - blurredBlue[index]) * amount;
		}
	}

	private static void Posterize(MinimapImage image, int levels)
	{
		int clampedLevels = Math.Clamp(levels, 2, 64);
		float scale = clampedLevels - 1;
		for (int index = 0; index < image.Red.Length; index++)
		{
			image.Red[index] = MathF.Round(Math.Clamp(image.Red[index], 0f, 1f) * scale) / scale;
			image.Green[index] = MathF.Round(Math.Clamp(image.Green[index], 0f, 1f) * scale) / scale;
			image.Blue[index] = MathF.Round(Math.Clamp(image.Blue[index], 0f, 1f) * scale) / scale;
		}
	}

	private static void Clamp(MinimapImage image)
	{
		for (int index = 0; index < image.Red.Length; index++)
		{
			image.Red[index] = Math.Clamp(image.Red[index], 0f, 1f);
			image.Green[index] = Math.Clamp(image.Green[index], 0f, 1f);
			image.Blue[index] = Math.Clamp(image.Blue[index], 0f, 1f);
		}
	}
}
