using System.Runtime.InteropServices;
using Realm.Shared.Services;
using Realm.Shared.Textures;
using SkiaSharp;

namespace Realm.Shared.Generation;

public static class PbrReferenceImageProcessor
{
	public const int ReferenceResolution = 512;

	public static GenerationResult ResizeSquare(string sourceImagePath, string destinationImagePath, int size)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(sourceImagePath) || !File.Exists(sourceImagePath))
			{
				return new GenerationResult(false, Error: $"Reference image not found: {sourceImagePath}");
			}

			using SKBitmap? sourceBitmap = SKBitmap.Decode(sourceImagePath);
			if (sourceBitmap == null)
			{
				return new GenerationResult(false, Error: $"Could not decode reference image: {sourceImagePath}");
			}

			var targetInfo = new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Unpremul);
			using SKBitmap? resizedBitmap = sourceBitmap.Resize(targetInfo, new SKSamplingOptions(SKCubicResampler.Mitchell));
			if (resizedBitmap == null)
			{
				return new GenerationResult(false, Error: $"Could not resize reference image to {size}x{size}.");
			}

			byte[] pixels = new byte[size * size * PngImageCodec.BytesPerPixel];
			int rowBytes = size * PngImageCodec.BytesPerPixel;
			IntPtr pixelPointer = resizedBitmap.GetPixels();
			if (resizedBitmap.RowBytes == rowBytes)
			{
				Marshal.Copy(pixelPointer, pixels, 0, pixels.Length);
			}
			else
			{
				for (int row = 0; row < size; row++)
				{
					Marshal.Copy(IntPtr.Add(pixelPointer, row * resizedBitmap.RowBytes), pixels, row * rowBytes, rowBytes);
				}
			}

			byte[] encodedPng = PngImageCodec.EncodeRgba8(pixels, size, size);
			AtomicFileWriter.WriteAllBytes(destinationImagePath, encodedPng);
			return new GenerationResult(true, destinationImagePath);
		}
		catch (Exception exception)
		{
			return new GenerationResult(false, Error: exception.Message);
		}
	}

	public static GenerationResult AttachAlphaChannel(string colorImagePath, string alphaImagePath, string destinationImagePath)
	{
		try
		{
			byte[] colorPixels = PngImageCodec.DecodeRgba8(colorImagePath, out int width, out int height);
			byte[] alphaPixels = PngImageCodec.DecodeRgba8(alphaImagePath, out int alphaWidth, out int alphaHeight);
			if (width != alphaWidth || height != alphaHeight)
			{
				throw new InvalidDataException($"Alpha image dimensions {alphaWidth}x{alphaHeight} do not match color image dimensions {width}x{height}.");
			}

			for (int pixelIndex = 0; pixelIndex < width * height; pixelIndex++)
			{
				colorPixels[pixelIndex * PngImageCodec.BytesPerPixel + 3] = alphaPixels[pixelIndex * PngImageCodec.BytesPerPixel + 3];
			}

			byte[] encodedPng = PngImageCodec.EncodeRgba8(colorPixels, width, height);
			AtomicFileWriter.WriteAllBytes(destinationImagePath, encodedPng);
			return new GenerationResult(true, destinationImagePath);
		}
		catch (Exception exception)
		{
			return new GenerationResult(false, Error: exception.Message);
		}
	}
}
