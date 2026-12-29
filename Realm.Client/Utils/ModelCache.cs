using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Godot;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Client.Services;
using Realm.Client.Services.ModelOptimization;
using Realm.Ecs.Services;
using Realm.Shared;
using Realm.Shared.ModelOptimization;
using Realm.Shared.Textures;

namespace Realm.Client.Utils
{
	public static partial class ModelCache
	{
		private static readonly ReaderWriterLockSlim _modelCacheLock = new();
		private static readonly Dictionary<string, PackedScene> _cachedScenes = new(StringComparer.OrdinalIgnoreCase);
		private static readonly HashSet<string> _failedModelPaths = new(StringComparer.OrdinalIgnoreCase);
		private static readonly ConcurrentDictionary<string, string> _resolvedModelPaths = new(StringComparer.OrdinalIgnoreCase);

		static ModelCache()
		{
			GltfDocumentExtensionMsftLod.RegisterExtension();
		}

		public static float RestingOffsetFor(float minY, float scale)
		{
			if (!float.IsFinite(minY) || Math.Abs(minY) <= 0.0001f) return 0f;
			return (float)Math.Round(-minY * (scale <= 0.001f ? 1f : scale), 4);
		}

		public static (float MinY, float YOffset) CalculateModelBounds(string modelPath, float scale = 1.0f)
		{
			if (string.IsNullOrEmpty(modelPath)) return (0f, 0f);

			try
			{
				string? resolved = ResolveModelPath(modelPath);
				Node? node = resolved != null ? TryGenerateNodeFromRmesh(resolved) : null;

				if (node == null)
				{
					node = GetModel(modelPath);
				}

				if (node != null)
				{
					try
					{
						float minY = Unit3D.GetMinY(node, Transform3D.Identity);
						if (float.IsFinite(minY) && Math.Abs(minY) > 0.0001f)
						{
							float yOffset = (float)Math.Round(-minY * scale, 4);
							return (minY, yOffset);
						}
					}
					finally
					{
						node.Free();
					}
				}
			}
			catch (Exception ex)
			{
				GameLog.LogError($"[ModelCache] CalculateModelBounds error for '{modelPath}': {ex.Message}");
			}

			return (0f, 0f);
		}

		public static bool TryMeasureModelAabb(string modelPath, out Vector3 boundsMin, out Vector3 boundsMax)
		{
			boundsMin = Vector3.Zero;
			boundsMax = Vector3.Zero;
			if (string.IsNullOrEmpty(modelPath)) return false;

			Node? node = null;
			try
			{
				string? resolvedPath = ResolveModelPath(modelPath);
				node = resolvedPath != null ? TryGenerateNodeFromRmesh(resolvedPath) : null;
				if (node == null) node = GetModel(modelPath);
				if (node == null) return false;

				boundsMin = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
				boundsMax = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
				bool anyGeometry = false;
				AccumulateModelAabb(node, Transform3D.Identity, ref boundsMin, ref boundsMax, ref anyGeometry);
				return anyGeometry
					&& float.IsFinite(boundsMin.X) && float.IsFinite(boundsMin.Y) && float.IsFinite(boundsMin.Z)
					&& float.IsFinite(boundsMax.X) && float.IsFinite(boundsMax.Y) && float.IsFinite(boundsMax.Z);
			}
			catch (Exception ex)
			{
				GameLog.LogError($"[ModelCache] TryMeasureModelAabb error for '{modelPath}': {ex.Message}");
				return false;
			}
			finally
			{
				node?.Free();
			}
		}

		public static float CalculateHorizontalRadius(Vector3 boundsMin, Vector3 boundsMax)
		{
			float maxX = Math.Max(Math.Abs(boundsMin.X), Math.Abs(boundsMax.X));
			float maxZ = Math.Max(Math.Abs(boundsMin.Z), Math.Abs(boundsMax.Z));
			return MathF.Sqrt(maxX * maxX + maxZ * maxZ);
		}

		private static void AccumulateModelAabb(Node node, Transform3D parentTransform, ref Vector3 boundsMin, ref Vector3 boundsMax, ref bool anyGeometry)
		{
			Transform3D transform = parentTransform;
			if (node is Node3D node3D) transform = parentTransform * node3D.Transform;

			if (node is MeshInstance3D meshInstance && meshInstance.Mesh != null)
			{
				Aabb aabb = meshInstance.Mesh.GetAabb();
				if (aabb.Size != Vector3.Zero)
				{
					for (int i = 0; i < 8; i++)
					{
						Vector3 corner = transform * aabb.GetEndpoint(i);
						boundsMin = new Vector3(Math.Min(boundsMin.X, corner.X), Math.Min(boundsMin.Y, corner.Y), Math.Min(boundsMin.Z, corner.Z));
						boundsMax = new Vector3(Math.Max(boundsMax.X, corner.X), Math.Max(boundsMax.Y, corner.Y), Math.Max(boundsMax.Z, corner.Z));
					}

					anyGeometry = true;
				}
			}

			foreach (Node child in node.GetChildren())
			{
				AccumulateModelAabb(child, transform, ref boundsMin, ref boundsMax, ref anyGeometry);
			}
		}

		public static Node? TryGenerateNodeFromRmeshOrGlbBytes(byte[] rmeshBytes)
		{
			var doc = new GltfDocument();
			var state = new GltfState();
			byte[] glbBytes = RmeshFile.GetGlbBytes(rmeshBytes) ?? rmeshBytes;

			Error err = doc.AppendFromBuffer(glbBytes, "", state);
			if (err == Error.Ok)
			{
				try
				{
					return doc.GenerateScene(state);
				}
				catch (Exception ex)
				{
					GameLog.LogError($"[ModelCache] GenerateScene failed: {ex.Message}");
					return null;
				}
			}

			return null;
		}

		private static Node? TryGenerateNodeFromRmesh(string resolvedPath)
		{
			if (string.IsNullOrEmpty(resolvedPath) || !resolvedPath.EndsWith(".rmesh", StringComparison.OrdinalIgnoreCase) || !File.Exists(resolvedPath))
			{
				return null;
			}

			byte[] rmeshBytes = File.ReadAllBytes(resolvedPath);
			return TryGenerateNodeFromRmeshOrGlbBytes(rmeshBytes);
		}

	}
}
