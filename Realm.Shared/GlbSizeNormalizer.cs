using System.Numerics;
using System.Text.Json.Nodes;
using Realm.Shared.ModelOptimization;

namespace Realm.Shared;

public static class GlbSizeNormalizer
{
	public const float DefaultTargetSizeMeters = 2f;
	public const string CanonicalSizeRootName = "CanonicalSizeRoot";

	private const float MinimumMeasuredExtent = 0.0001f;

	public static bool TryNormalizeToTargetSize(byte[] glbBytes, float targetSizeMeters, out byte[] outputBytes)
	{
		outputBytes = glbBytes;
		if (glbBytes == null || glbBytes.Length == 0 || targetSizeMeters <= 0f) return false;

		var (jsonNode, binChunk, version) = GlbManifestUtils.ParseGlb(glbBytes);
		if (jsonNode is not JsonObject root || binChunk == null) return false;

		GlbManifestUtils.EnsureAllNodesParentedOrInScene(root);
		if (!TryMeasureWorldBounds(root, binChunk, out Vector3 boundsMin, out Vector3 boundsMax)) return false;

		Vector3 extent = boundsMax - boundsMin;
		float largestExtent = MathF.Max(extent.X, MathF.Max(extent.Y, extent.Z));
		if (!float.IsFinite(largestExtent) || largestExtent <= MinimumMeasuredExtent) return false;

		float scale = targetSizeMeters / largestExtent;
		if (MathF.Abs(scale - 1f) <= 0.0001f)
		{
			outputBytes = glbBytes;
			return true;
		}

		if (!TryApplyUniformScale(root, scale)) return false;

		outputBytes = GlbManifestUtils.BuildGlb(root, binChunk, version);
		return true;
	}

	public static bool TryMeasureWorldBounds(byte[] glbBytes, out Vector3 boundsMin, out Vector3 boundsMax)
	{
		boundsMin = Vector3.Zero;
		boundsMax = Vector3.Zero;
		if (glbBytes == null || glbBytes.Length == 0) return false;

		var (jsonNode, binChunk, _) = GlbManifestUtils.ParseGlb(glbBytes);
		if (jsonNode is not JsonObject root || binChunk == null) return false;
		return TryMeasureWorldBounds(root, binChunk, out boundsMin, out boundsMax);
	}

	public static bool TryNormalizeModelBytes(ReadOnlySpan<byte> inputBytes, out byte[] outputBytes, float targetSizeMeters = DefaultTargetSizeMeters)
	{
		outputBytes = inputBytes.ToArray();
		if (inputBytes.Length == 0) return false;

		if (RmeshFile.IsRmeshBytes(inputBytes))
		{
			var (metadataJson, glbBytes, _) = RmeshFile.Parse(inputBytes);
			bool hasProfileImage = RmeshFile.TryGetSourceProfileImageWebp(inputBytes, out byte[] profileImageWebp);
			if (!TryNormalizeToTargetSize(glbBytes, targetSizeMeters, out byte[] normalizedGlbBytes)) return false;
			if (normalizedGlbBytes.AsSpan().SequenceEqual(glbBytes)) return true;

			outputBytes = RmeshFile.Build(metadataJson, normalizedGlbBytes, compressed: true, sourceProfileImageWebp: hasProfileImage ? profileImageWebp : null);
			return true;
		}

		return TryNormalizeToTargetSize(outputBytes, targetSizeMeters, out outputBytes);
	}

	public static bool TryNormalizeModelFile(string modelPath, float targetSizeMeters = DefaultTargetSizeMeters)
	{
		if (string.IsNullOrWhiteSpace(modelPath) || !File.Exists(modelPath)) return false;
		string extension = Path.GetExtension(modelPath).ToLowerInvariant();
		if (extension is not (".glb" or ".rmesh")) return false;

		byte[] inputBytes = File.ReadAllBytes(modelPath);
		if (!TryNormalizeModelBytes(inputBytes, out byte[] outputBytes, targetSizeMeters)) return false;
		if (outputBytes.AsSpan().SequenceEqual(inputBytes)) return true;

		string tempPath = $"{modelPath}.normalizing_{Guid.NewGuid():N}.tmp";
		try
		{
			File.WriteAllBytes(tempPath, outputBytes);
			File.Move(tempPath, modelPath, overwrite: true);
			return true;
		}
		catch
		{
			return false;
		}
		finally
		{
			try
			{
				if (File.Exists(tempPath)) File.Delete(tempPath);
			}
			catch
			{
			}
		}
	}

	private static bool TryApplyUniformScale(JsonObject root, float scale)
	{
		if (TryGetSingleSceneRoot(root, out JsonObject? rootNode)
			&& rootNode != null
			&& string.Equals(rootNode["name"]?.ToString(), CanonicalSizeRootName, StringComparison.Ordinal)
			&& rootNode["scale"] is JsonArray existingScale
			&& existingScale.Count == 3
			&& rootNode["matrix"] == null
			&& rootNode["rotation"] == null
			&& rootNode["translation"] == null)
		{
			for (int i = 0; i < 3; i++)
			{
				if (!TryGetNumber(existingScale[i], out float component) || !float.IsFinite(component)) return false;
				existingScale[i] = JsonValue.Create(component * scale);
			}

			return true;
		}

		return TryWrapSceneRootsWithScale(root, scale);
	}

	private static bool TryGetSingleSceneRoot(JsonObject root, out JsonObject? rootNode)
	{
		rootNode = null;
		if (root["nodes"] is not JsonArray nodes) return false;
		if (root["scenes"] is not JsonArray scenes || scenes.Count == 0) return false;

		int sceneIndex = GetInt(root, "scene", 0);
		if (sceneIndex < 0 || sceneIndex >= scenes.Count) sceneIndex = 0;
		if (scenes[sceneIndex] is not JsonObject scene || scene["nodes"] is not JsonArray sceneNodes || sceneNodes.Count != 1) return false;
		if (sceneNodes[0] is not JsonValue value || !value.TryGetValue(out int nodeIndex)) return false;
		if (nodeIndex < 0 || nodeIndex >= nodes.Count || nodes[nodeIndex] is not JsonObject node) return false;

		rootNode = node;
		return true;
	}

	private static bool TryWrapSceneRootsWithScale(JsonObject root, float scale)
	{
		if (root["nodes"] is not JsonArray nodes) return false;

		GlbManifestUtils.EnsureAllNodesParentedOrInScene(root);

		if (root["scenes"] is not JsonArray scenes || scenes.Count == 0) return false;

		int sceneIndex = GetInt(root, "scene", 0);
		if (sceneIndex < 0 || sceneIndex >= scenes.Count) sceneIndex = 0;
		if (scenes[sceneIndex] is not JsonObject scene || scene["nodes"] is not JsonArray sceneNodes || sceneNodes.Count == 0) return false;

		var children = new JsonArray();
		foreach (var item in sceneNodes)
		{
			if (item is JsonValue value && value.TryGetValue(out int nodeIndex))
			{
				children.Add(nodeIndex);
			}
		}

		if (children.Count == 0) return false;

		var scaleValues = new JsonArray
		{
			JsonValue.Create(scale),
			JsonValue.Create(scale),
			JsonValue.Create(scale)
		};

		var wrapperNode = new JsonObject
		{
			["name"] = CanonicalSizeRootName,
			["scale"] = scaleValues,
			["children"] = children
		};

		int wrapperIndex = nodes.Count;
		nodes.Add(wrapperNode);
		scene["nodes"] = new JsonArray { wrapperIndex };
		return true;
	}

	public static bool TryMeasureWorldBounds(JsonObject root, byte[] binChunk, out Vector3 boundsMin, out Vector3 boundsMax)
	{
		boundsMin = new Vector3(float.PositiveInfinity);
		boundsMax = new Vector3(float.NegativeInfinity);

		if (root["nodes"] is not JsonArray nodes || nodes.Count == 0) return false;
		if (root["meshes"] is not JsonArray meshes || meshes.Count == 0) return false;
		if (root["accessors"] is not JsonArray accessors || root["bufferViews"] is not JsonArray bufferViews) return false;

		List<int> rootIndices = ResolveSceneRootIndices(root, nodes);
		if (rootIndices.Count == 0) return false;

		var visited = new HashSet<int>();
		bool anyGeometry = false;
		foreach (int rootIndex in rootIndices)
		{
			MeasureNodeBounds(nodes, meshes, accessors, bufferViews, binChunk, rootIndex, Matrix4x4.Identity, visited, ref boundsMin, ref boundsMax, ref anyGeometry);
		}

		return anyGeometry
			&& float.IsFinite(boundsMin.X) && float.IsFinite(boundsMin.Y) && float.IsFinite(boundsMin.Z)
			&& float.IsFinite(boundsMax.X) && float.IsFinite(boundsMax.Y) && float.IsFinite(boundsMax.Z);
	}

	private static void MeasureNodeBounds(
		JsonArray nodes,
		JsonArray meshes,
		JsonArray accessors,
		JsonArray bufferViews,
		byte[] binChunk,
		int nodeIndex,
		Matrix4x4 parentWorld,
		HashSet<int> visited,
		ref Vector3 boundsMin,
		ref Vector3 boundsMax,
		ref bool anyGeometry)
	{
		if (nodeIndex < 0 || nodeIndex >= nodes.Count || !visited.Add(nodeIndex)) return;
		if (nodes[nodeIndex] is not JsonObject node) return;

		Matrix4x4 world = BuildNodeLocalMatrix(node) * parentWorld;

		int meshIndex = GetInt(node, "mesh", -1);
		if (meshIndex >= 0 && meshIndex < meshes.Count && meshes[meshIndex] is JsonObject mesh && mesh["primitives"] is JsonArray primitives)
		{
			foreach (var primitiveItem in primitives)
			{
				if (primitiveItem is not JsonObject primitive) continue;
				int positionAccessorIndex = GlbAccessorReader.GetAttributeIndex(primitive, "POSITION");
				if (!TryGetAccessorBounds(accessors, bufferViews, binChunk, positionAccessorIndex, out Vector3 localMin, out Vector3 localMax)) continue;

				ExpandTransformedBounds(world, localMin, localMax, ref boundsMin, ref boundsMax);
				anyGeometry = true;
			}
		}

		if (node["children"] is JsonArray children)
		{
			foreach (var childItem in children)
			{
				if (childItem is JsonValue childValue && childValue.TryGetValue(out int childIndex))
				{
					MeasureNodeBounds(nodes, meshes, accessors, bufferViews, binChunk, childIndex, world, visited, ref boundsMin, ref boundsMax, ref anyGeometry);
				}
			}
		}
	}

	private static Matrix4x4 BuildNodeLocalMatrix(JsonObject node)
	{
		if (node["matrix"] is JsonArray matrix && matrix.Count == 16)
		{
			var values = new float[16];
			for (int i = 0; i < 16; i++)
			{
				if (!TryGetNumber(matrix[i], out values[i])) return Matrix4x4.Identity;
			}

			return new Matrix4x4(
				values[0], values[4], values[8], values[12],
				values[1], values[5], values[9], values[13],
				values[2], values[6], values[10], values[14],
				values[3], values[7], values[11], values[15]);
		}

		Vector3 translation = ReadVec3(node["translation"], Vector3.Zero);
		Vector3 scale = ReadVec3(node["scale"], Vector3.One);
		Quaternion rotation = ReadQuaternion(node["rotation"]);
		return Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);
	}

	private static Quaternion ReadQuaternion(JsonNode? node)
	{
		if (node is not JsonArray array || array.Count < 4) return Quaternion.Identity;
		if (!TryGetNumber(array[0], out float x) || !TryGetNumber(array[1], out float y) || !TryGetNumber(array[2], out float z) || !TryGetNumber(array[3], out float w))
		{
			return Quaternion.Identity;
		}

		return new Quaternion(x, y, z, w);
	}

	private static Vector3 ReadVec3(JsonNode? node, Vector3 fallback)
	{
		if (node is not JsonArray array || array.Count < 3) return fallback;
		if (!TryGetNumber(array[0], out float x) || !TryGetNumber(array[1], out float y) || !TryGetNumber(array[2], out float z)) return fallback;
		return new Vector3(x, y, z);
	}

	private static bool TryGetAccessorBounds(JsonArray accessors, JsonArray bufferViews, byte[] binChunk, int accessorIndex, out Vector3 min, out Vector3 max)
	{
		min = default;
		max = default;
		if (accessorIndex < 0 || accessorIndex >= accessors.Count || accessors[accessorIndex] is not JsonObject accessor) return false;

		if (TryReadVec3Array(accessor["min"], out min) && TryReadVec3Array(accessor["max"], out max)) return true;

		var vertices = GlbAccessorReader.ReadAccessorVec3(accessors, bufferViews, binChunk, accessorIndex);
		if (vertices.Count == 0) return false;

		min = new Vector3(float.PositiveInfinity);
		max = new Vector3(float.NegativeInfinity);
		foreach (var vertex in vertices)
		{
			min = Vector3.Min(min, vertex);
			max = Vector3.Max(max, vertex);
		}

		return true;
	}

	private static bool TryReadVec3Array(JsonNode? node, out Vector3 value)
	{
		value = default;
		if (node is not JsonArray array || array.Count < 3) return false;
		if (!TryGetNumber(array[0], out float x) || !TryGetNumber(array[1], out float y) || !TryGetNumber(array[2], out float z)) return false;
		value = new Vector3(x, y, z);
		return true;
	}

	private static void ExpandTransformedBounds(Matrix4x4 world, Vector3 localMin, Vector3 localMax, ref Vector3 boundsMin, ref Vector3 boundsMax)
	{
		for (int i = 0; i < 8; i++)
		{
			var corner = new Vector3(
				(i & 1) != 0 ? localMax.X : localMin.X,
				(i & 2) != 0 ? localMax.Y : localMin.Y,
				(i & 4) != 0 ? localMax.Z : localMin.Z);
			Vector3 transformed = Vector3.Transform(corner, world);
			boundsMin = Vector3.Min(boundsMin, transformed);
			boundsMax = Vector3.Max(boundsMax, transformed);
		}
	}

	private static List<int> ResolveSceneRootIndices(JsonObject root, JsonArray nodes)
	{
		var rootIndices = new List<int>();
		if (root["scenes"] is JsonArray scenes && scenes.Count > 0)
		{
			int sceneIndex = GetInt(root, "scene", 0);
			if (sceneIndex < 0 || sceneIndex >= scenes.Count) sceneIndex = 0;
			if (scenes[sceneIndex] is JsonObject scene && scene["nodes"] is JsonArray sceneNodes)
			{
				foreach (var item in sceneNodes)
				{
					if (item is JsonValue value && value.TryGetValue(out int nodeIndex)) rootIndices.Add(nodeIndex);
				}
			}
		}

		if (rootIndices.Count > 0) return rootIndices;

		var childIndices = new HashSet<int>();
		foreach (var nodeItem in nodes)
		{
			if (nodeItem is JsonObject node && node["children"] is JsonArray children)
			{
				foreach (var childItem in children)
				{
					if (childItem is JsonValue childValue && childValue.TryGetValue(out int childIndex)) childIndices.Add(childIndex);
				}
			}
		}

		for (int i = 0; i < nodes.Count; i++)
		{
			if (!childIndices.Contains(i)) rootIndices.Add(i);
		}

		return rootIndices;
	}

	private static int GetInt(JsonObject obj, string key, int fallback)
	{
		if (obj[key] is not JsonValue value) return fallback;
		if (value.TryGetValue(out int intValue)) return intValue;
		return fallback;
	}

	private static bool TryGetNumber(JsonNode? node, out float value)
	{
		value = 0f;
		if (node is not JsonValue jsonValue) return false;
		if (jsonValue.TryGetValue(out float floatValue))
		{
			value = floatValue;
			return true;
		}

		if (jsonValue.TryGetValue(out double doubleValue))
		{
			value = (float)doubleValue;
			return true;
		}

		if (jsonValue.TryGetValue(out int intValue))
		{
			value = intValue;
			return true;
		}

		return false;
	}
}
