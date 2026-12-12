using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using Assimp;
using Realm.Shared;
using Realm.Shared.ModelOptimization;
using SkiaSharp;

namespace Realm.MapGeneration;

/// <summary>
/// Reads the colour a prop asset shows from above, which is the part of a doodad a top-down minimap
/// would draw. Up-facing triangles are weighted by their area so a hut's roof decides its colour
/// rather than the dark walls under it, and each triangle takes its material's base colour and
/// texture average.
/// </summary>
public static class PropRoofColours
{
	private const double MinimumUpwardFacing = 0.5d;
	private const int TextureSamplesPerAxis = 32;

	private static readonly Dictionary<string, LabColour?> Cache = new(StringComparer.OrdinalIgnoreCase);

	public static bool TryGet(PropCatalogEntry entry, out LabColour colour)
	{
		colour = default;
		string path = entry.ModelPath;
		if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
		{
			return false;
		}

		string key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks;
		if (Cache.TryGetValue(key, out LabColour? cached))
		{
			if (cached.HasValue)
			{
				colour = cached.Value;
			}

			return cached.HasValue;
		}

		LabColour? sampled = Sample(path);
		Cache[key] = sampled;
		if (!sampled.HasValue)
		{
			return false;
		}

		colour = sampled.Value;
		return true;
	}

	private static LabColour? Sample(string path)
	{
		try
		{
			byte[] bytes = File.ReadAllBytes(path);
			byte[] glb = RmeshFile.IsRmeshBytes(bytes) ? RmeshFile.GetGlbBytes(bytes) ?? Array.Empty<byte>() : bytes;
			if (glb.Length == 0)
			{
				return null;
			}

			List<(float Red, float Green, float Blue)> materials = ReadMaterialColours(glb);
			using var importer = new AssimpContext();
			using var stream = new MemoryStream(glb, writable: false);
			Scene scene = importer.ImportFileFromStream(
				stream,
				PostProcessSteps.Triangulate | PostProcessSteps.GenerateNormals | PostProcessSteps.JoinIdenticalVertices,
				"glb");
			if (scene == null || scene.MeshCount == 0)
			{
				return null;
			}

			double roofWeight = 0d;
			double roofRed = 0d;
			double roofGreen = 0d;
			double roofBlue = 0d;
			double allWeight = 0d;
			double allRed = 0d;
			double allGreen = 0d;
			double allBlue = 0d;
			for (int meshIndex = 0; meshIndex < scene.MeshCount; meshIndex++)
			{
				Mesh mesh = scene.Meshes[meshIndex];
				(float materialRed, float materialGreen, float materialBlue) = MaterialColour(materials, scene, mesh.MaterialIndex);
				for (int faceIndex = 0; faceIndex < mesh.FaceCount; faceIndex++)
				{
					Face face = mesh.Faces[faceIndex];
					if (face.IndexCount < 3)
					{
						continue;
					}

					Vector3D first = mesh.Vertices[face.Indices[0]];
					Vector3D second = mesh.Vertices[face.Indices[1]];
					Vector3D third = mesh.Vertices[face.Indices[2]];
					double edgeX = second.X - first.X;
					double edgeY = second.Y - first.Y;
					double edgeZ = second.Z - first.Z;
					double sideX = third.X - first.X;
					double sideY = third.Y - first.Y;
					double sideZ = third.Z - first.Z;
					double normalX = edgeY * sideZ - edgeZ * sideY;
					double normalY = edgeZ * sideX - edgeX * sideZ;
					double normalZ = edgeX * sideY - edgeY * sideX;
					double length = Math.Sqrt(normalX * normalX + normalY * normalY + normalZ * normalZ);
					if (length <= 0.000001d)
					{
						continue;
					}

					double area = length * 0.5d;
					double upward = Math.Abs(normalY) / length;
					allWeight += area;
					allRed += area * materialRed;
					allGreen += area * materialGreen;
					allBlue += area * materialBlue;
					if (upward < MinimumUpwardFacing)
					{
						continue;
					}

					double weight = area * upward;
					roofWeight += weight;
					roofRed += weight * materialRed;
					roofGreen += weight * materialGreen;
					roofBlue += weight * materialBlue;
				}
			}

			if (roofWeight > 0d)
			{
				return LabColour.FromSrgb((float)(roofRed / roofWeight), (float)(roofGreen / roofWeight), (float)(roofBlue / roofWeight));
			}

			if (allWeight <= 0d)
			{
				return null;
			}

			return LabColour.FromSrgb((float)(allRed / allWeight), (float)(allGreen / allWeight), (float)(allBlue / allWeight));
		}
		catch (Exception)
		{
			return null;
		}
	}

	private static List<(float Red, float Green, float Blue)> ReadMaterialColours(byte[] glb)
	{
		var colours = new List<(float Red, float Green, float Blue)>();
		(JsonNode? json, byte[]? binChunk, _) = GlbManifestUtils.ParseGlb(glb);
		if (json is not JsonObject root || root["materials"] is not JsonArray materials)
		{
			return colours;
		}

		var textures = root["textures"] as JsonArray;
		var images = root["images"] as JsonArray;
		var bufferViews = root["bufferViews"] as JsonArray;
		for (int materialIndex = 0; materialIndex < materials.Count; materialIndex++)
		{
			float red = 1f;
			float green = 1f;
			float blue = 1f;
			if (materials[materialIndex] is JsonObject material && material["pbrMetallicRoughness"] is JsonObject pbr)
			{
				if (pbr["baseColorFactor"] is JsonArray factor && factor.Count >= 3)
				{
					red = LinearToSrgb(factor[0]!.GetValue<float>());
					green = LinearToSrgb(factor[1]!.GetValue<float>());
					blue = LinearToSrgb(factor[2]!.GetValue<float>());
				}

				if (textures != null && images != null && bufferViews != null && binChunk != null)
				{
					int textureIndex = GlbTextureResolver.GetTextureRefIndex(pbr, "baseColorTexture");
					int imageIndex = GlbTextureResolver.ResolveTextureToImage(textureIndex, textures);
					byte[] imageBytes = GlbTextureResolver.ExtractImageBytes(imageIndex, images, bufferViews, binChunk);
					if (imageBytes.Length > 0)
					{
						using SKBitmap? bitmap = SKBitmap.Decode(imageBytes);
						if (bitmap != null)
						{
							(float textureRed, float textureGreen, float textureBlue) = AverageBitmap(bitmap);
							red *= textureRed;
							green *= textureGreen;
							blue *= textureBlue;
						}
					}
				}
			}

			colours.Add((red, green, blue));
		}

		return colours;
	}

	private static (float Red, float Green, float Blue) MaterialColour(List<(float Red, float Green, float Blue)> materials, Scene scene, int materialIndex)
	{
		if (materialIndex >= 0 && materialIndex < materials.Count)
		{
			return materials[materialIndex];
		}

		if (materialIndex >= 0 && materialIndex < scene.MaterialCount)
		{
			Color4D diffuse = scene.Materials[materialIndex].ColorDiffuse;
			if (diffuse.R + diffuse.G + diffuse.B > 0.001f)
			{
				return (diffuse.R, diffuse.G, diffuse.B);
			}
		}

		return (0.8f, 0.8f, 0.8f);
	}

	private static float LinearToSrgb(float channel)
	{
		float clamped = Math.Clamp(channel, 0f, 1f);
		return clamped <= 0.0031308f ? clamped * 12.92f : 1.055f * MathF.Pow(clamped, 1f / 2.4f) - 0.055f;
	}

	private static (float Red, float Green, float Blue) AverageBitmap(SKBitmap bitmap)
	{
		int stepX = Math.Max(1, bitmap.Width / TextureSamplesPerAxis);
		int stepY = Math.Max(1, bitmap.Height / TextureSamplesPerAxis);
		double red = 0d;
		double green = 0d;
		double blue = 0d;
		int count = 0;
		for (int y = 0; y < bitmap.Height; y += stepY)
		{
			for (int x = 0; x < bitmap.Width; x += stepX)
			{
				SKColor pixel = bitmap.GetPixel(x, y);
				if (pixel.Alpha < 128)
				{
					continue;
				}

				red += pixel.Red / 255d;
				green += pixel.Green / 255d;
				blue += pixel.Blue / 255d;
				count++;
			}
		}

		return count == 0 ? (1f, 1f, 1f) : ((float)(red / count), (float)(green / count), (float)(blue / count));
	}
}
