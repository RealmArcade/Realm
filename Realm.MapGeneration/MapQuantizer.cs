using System;
using System.Collections.Generic;

namespace Realm.MapGeneration;

public enum QuantizeCursorShape
{
	Square,
	Circle
}

public readonly record struct QuantizeCursorMapping(QuantizeCursorShape Shape, int CursorSize, float QuantizationLevel);

public delegate bool QuantizeRegionEvaluator<T>(ReadOnlySpan<T> vertexValues, float quantizationLevel, out T replacement);

public static class MapQuantizer
{
	public const int MinimumCursorSize = 1;
	public const int MaximumCursorSize = 20;
	public const float HeightRoundingStep = 0.5f;
	public const float MinimumQuantizationLevel = 0.5f;
	public const float MaximumQuantizationLevel = 4.0f;
	private const float QuantizationLevelStep = 0.2f;
	private const float QuantizationLevelScale = 0.185f;
	private const int UniformRegionRatioNumerator = 9;
	private const int UniformRegionRatioDenominator = 10;

	private sealed class CursorFootprint
	{
		public int[] VertexDx = Array.Empty<int>();
		public int[] VertexDz = Array.Empty<int>();
		public int MinimumDx;
		public int MaximumDx;
		public int MinimumDz;
		public int MaximumDz;

		public bool IsEmpty => VertexDx.Length == 0;
	}

	private static readonly QuantizeCursorShape[] CursorShapes = { QuantizeCursorShape.Square, QuantizeCursorShape.Circle };

	private static readonly CursorFootprint[] Footprints = CreateFootprints();

	public static IReadOnlyList<QuantizeCursorMapping> CursorMappings { get; } = CreateCursorMappings();

	private static QuantizeCursorMapping[] CreateCursorMappings()
	{
		var mappings = new List<QuantizeCursorMapping>(CursorShapes.Length * MaximumCursorSize);
		foreach (QuantizeCursorShape shape in CursorShapes)
		{
			for (int cursorSize = MaximumCursorSize; cursorSize >= MinimumCursorSize; cursorSize--)
			{
				mappings.Add(new QuantizeCursorMapping(shape, cursorSize, ComputeQuantizationLevel(cursorSize)));
			}
		}

		return mappings.ToArray();
	}

	public static float ComputeQuantizationLevel(int cursorSize)
	{
		float rawLevel = MinimumQuantizationLevel + QuantizationLevelScale * (cursorSize - 1);
		float roundedLevel = MathF.Round(rawLevel / QuantizationLevelStep) * QuantizationLevelStep;
		return Math.Clamp(roundedLevel, MinimumQuantizationLevel, MaximumQuantizationLevel);
	}

	private static CursorFootprint[] CreateFootprints()
	{
		int shapeCount = CursorShapes.Length;
		var footprints = new CursorFootprint[shapeCount * (MaximumCursorSize + 1)];
		for (int shapeIndex = 0; shapeIndex < shapeCount; shapeIndex++)
		{
			QuantizeCursorShape shape = CursorShapes[shapeIndex];
			for (int cursorSize = MinimumCursorSize; cursorSize <= MaximumCursorSize; cursorSize++)
			{
				footprints[shapeIndex * (MaximumCursorSize + 1) + cursorSize] = CreateFootprint(shape, cursorSize);
			}
		}

		return footprints;
	}

	private static CursorFootprint CreateFootprint(QuantizeCursorShape shape, int cursorSize)
	{
		int minimumCellOffset = (cursorSize % 2) == 0 ? -(cursorSize / 2) : -((cursorSize - 1) / 2);
		var vertexOffsets = new List<(int X, int Z)>();
		var seenVertices = new HashSet<(int X, int Z)>();
		float radius = cursorSize * 0.5f;
		for (int offsetZ = 0; offsetZ < cursorSize; offsetZ++)
		{
			for (int offsetX = 0; offsetX < cursorSize; offsetX++)
			{
				int cellOffsetX = minimumCellOffset + offsetX;
				int cellOffsetZ = minimumCellOffset + offsetZ;
				if (shape == QuantizeCursorShape.Circle)
				{
					float centerX = cellOffsetX + 0.5f;
					float centerZ = cellOffsetZ + 0.5f;
					if (centerX * centerX + centerZ * centerZ > radius * radius)
					{
						continue;
					}
				}

				AddVertexOffset(cellOffsetX, cellOffsetZ, vertexOffsets, seenVertices);
				AddVertexOffset(cellOffsetX + 1, cellOffsetZ, vertexOffsets, seenVertices);
				AddVertexOffset(cellOffsetX, cellOffsetZ + 1, vertexOffsets, seenVertices);
				AddVertexOffset(cellOffsetX + 1, cellOffsetZ + 1, vertexOffsets, seenVertices);
			}
		}

		var footprint = new CursorFootprint
		{
			VertexDx = new int[vertexOffsets.Count],
			VertexDz = new int[vertexOffsets.Count]
		};
		if (vertexOffsets.Count == 0)
		{
			return footprint;
		}

		footprint.MinimumDx = int.MaxValue;
		footprint.MinimumDz = int.MaxValue;
		footprint.MaximumDx = int.MinValue;
		footprint.MaximumDz = int.MinValue;
		for (int index = 0; index < vertexOffsets.Count; index++)
		{
			int offsetX = vertexOffsets[index].X;
			int offsetZ = vertexOffsets[index].Z;
			footprint.VertexDx[index] = offsetX;
			footprint.VertexDz[index] = offsetZ;
			footprint.MinimumDx = Math.Min(footprint.MinimumDx, offsetX);
			footprint.MaximumDx = Math.Max(footprint.MaximumDx, offsetX);
			footprint.MinimumDz = Math.Min(footprint.MinimumDz, offsetZ);
			footprint.MaximumDz = Math.Max(footprint.MaximumDz, offsetZ);
		}

		return footprint;
	}

	private static void AddVertexOffset(
		int offsetX,
		int offsetZ,
		List<(int X, int Z)> vertexOffsets,
		HashSet<(int X, int Z)> seenVertices)
	{
		if (!seenVertices.Add((offsetX, offsetZ)))
		{
			return;
		}

		vertexOffsets.Add((offsetX, offsetZ));
	}

	private static CursorFootprint GetFootprint(QuantizeCursorShape shape, int cursorSize)
	{
		return Footprints[(int)shape * (MaximumCursorSize + 1) + cursorSize];
	}

	public static T[] Quantize<T>(T[] input, int width, int depth, QuantizeRegionEvaluator<T> evaluateRegion)
	{
		if (input == null)
		{
			throw new ArgumentNullException(nameof(input));
		}

		if (evaluateRegion == null)
		{
			throw new ArgumentNullException(nameof(evaluateRegion));
		}

		if (width <= 0 || depth <= 0)
		{
			throw new ArgumentException($"Terrain dimensions must be positive but were {width}x{depth}.");
		}

		int stride = width + 1;
		int vertexCount = stride * (depth + 1);
		if (input.Length != vertexCount)
		{
			throw new ArgumentException($"A {width}x{depth} terrain has {vertexCount} vertices but the data has {input.Length}.");
		}

		var output = (T[])input.Clone();
		var scratch = new T[ComputeMaximumFootprintVertexCount()];
		foreach (QuantizeCursorMapping mapping in CursorMappings)
		{
			CursorFootprint footprint = GetFootprint(mapping.Shape, mapping.CursorSize);
			if (footprint.IsEmpty)
			{
				continue;
			}

			int minimumAnchorX = -footprint.MinimumDx;
			int maximumAnchorX = width - footprint.MaximumDx;
			int minimumAnchorZ = -footprint.MinimumDz;
			int maximumAnchorZ = depth - footprint.MaximumDz;
			for (int anchorZ = minimumAnchorZ; anchorZ <= maximumAnchorZ; anchorZ++)
			{
				for (int anchorX = minimumAnchorX; anchorX <= maximumAnchorX; anchorX++)
				{
					for (int index = 0; index < footprint.VertexDx.Length; index++)
					{
						int vertexX = anchorX + footprint.VertexDx[index];
						int vertexZ = anchorZ + footprint.VertexDz[index];
						scratch[index] = input[vertexZ * stride + vertexX];
					}

					if (!evaluateRegion(scratch.AsSpan(0, footprint.VertexDx.Length), mapping.QuantizationLevel, out T replacement))
					{
						continue;
					}

					for (int index = 0; index < footprint.VertexDx.Length; index++)
					{
						int vertexX = anchorX + footprint.VertexDx[index];
						int vertexZ = anchorZ + footprint.VertexDz[index];
						output[vertexZ * stride + vertexX] = replacement;
					}
				}
			}
		}

		return output;
	}

	private static int ComputeMaximumFootprintVertexCount()
	{
		int maximumCount = 0;
		for (int shapeIndex = 0; shapeIndex < CursorShapes.Length; shapeIndex++)
		{
			for (int cursorSize = MinimumCursorSize; cursorSize <= MaximumCursorSize; cursorSize++)
			{
				maximumCount = Math.Max(maximumCount, Footprints[shapeIndex * (MaximumCursorSize + 1) + cursorSize].VertexDx.Length);
			}
		}

		return maximumCount;
	}

	public static float[] QuantizeHeight(float[] inputHeights, int width, int depth)
	{
		if (inputHeights == null)
		{
			throw new ArgumentNullException(nameof(inputHeights));
		}

		var roundedHeights = new float[inputHeights.Length];
		for (int index = 0; index < inputHeights.Length; index++)
		{
			roundedHeights[index] = MathF.Round(inputHeights[index] / HeightRoundingStep, MidpointRounding.AwayFromZero) * HeightRoundingStep;
		}

		return Quantize(roundedHeights, width, depth, TryEvaluateHeight);
	}

	public static int[] QuantizeGroundTextures(int[] inputSplatIndices, int width, int depth)
	{
		return QuantizeVisibleTextures(inputSplatIndices, width, depth, null);
	}

	public static int[] QuantizeGroundTextures(int[] inputSplatIndices, int width, int depth, bool[]? visibleVertices)
	{
		return QuantizeVisibleTextures(inputSplatIndices, width, depth, visibleVertices);
	}

	public static int[] QuantizeCliffTextures(int[] inputCliffSplatIndices, int width, int depth)
	{
		return QuantizeVisibleTextures(inputCliffSplatIndices, width, depth, null);
	}

	public static int[] QuantizeCliffTextures(int[] inputCliffSplatIndices, int width, int depth, bool[]? visibleVertices)
	{
		return QuantizeVisibleTextures(inputCliffSplatIndices, width, depth, visibleVertices);
	}

	private static int[] QuantizeVisibleTextures(int[] input, int width, int depth, bool[]? visibleVertices)
	{
		if (input == null)
		{
			throw new ArgumentNullException(nameof(input));
		}

		if (width <= 0 || depth <= 0)
		{
			throw new ArgumentException($"Terrain dimensions must be positive but were {width}x{depth}.");
		}

		int stride = width + 1;
		int vertexCount = stride * (depth + 1);
		if (input.Length != vertexCount)
		{
			throw new ArgumentException($"A {width}x{depth} terrain has {vertexCount} vertices but the data has {input.Length}.");
		}

		if (visibleVertices != null && visibleVertices.Length != vertexCount)
		{
			throw new ArgumentException($"A {width}x{depth} terrain has {vertexCount} vertices but the visibility mask has {visibleVertices.Length} entries.");
		}

		var output = (int[])input.Clone();
		var scratch = new int[ComputeMaximumFootprintVertexCount()];
		foreach (QuantizeCursorMapping mapping in CursorMappings)
		{
			CursorFootprint footprint = GetFootprint(mapping.Shape, mapping.CursorSize);
			if (footprint.IsEmpty)
			{
				continue;
			}

			int minimumAnchorX = -footprint.MinimumDx;
			int maximumAnchorX = width - footprint.MaximumDx;
			int minimumAnchorZ = -footprint.MinimumDz;
			int maximumAnchorZ = depth - footprint.MaximumDz;
			for (int anchorZ = minimumAnchorZ; anchorZ <= maximumAnchorZ; anchorZ++)
			{
				for (int anchorX = minimumAnchorX; anchorX <= maximumAnchorX; anchorX++)
				{
					int sampledCount = 0;
					for (int index = 0; index < footprint.VertexDx.Length; index++)
					{
						int vertexX = anchorX + footprint.VertexDx[index];
						int vertexZ = anchorZ + footprint.VertexDz[index];
						int vertex = vertexZ * stride + vertexX;
						if (visibleVertices != null && !visibleVertices[vertex])
						{
							continue;
						}

						scratch[sampledCount++] = input[vertex];
					}

					if (sampledCount == 0 || !TryEvaluateTexture(scratch.AsSpan(0, sampledCount), mapping.QuantizationLevel, out int replacement))
					{
						continue;
					}

					for (int index = 0; index < footprint.VertexDx.Length; index++)
					{
						int vertexX = anchorX + footprint.VertexDx[index];
						int vertexZ = anchorZ + footprint.VertexDz[index];
						int vertex = vertexZ * stride + vertexX;
						if (visibleVertices != null && !visibleVertices[vertex])
						{
							continue;
						}

						output[vertex] = replacement;
					}
				}
			}
		}

		return output;
	}

	public static MapFolderTerrain QuantizeMap(MapFolderTerrain source)
	{
		if (source == null)
		{
			throw new ArgumentNullException(nameof(source));
		}

		MapFolderTerrain result = source.Clone();
		result.VertexHeights = QuantizeHeight(source.VertexHeights, source.Width, source.Depth);
		result.SplatIndices = QuantizeGroundTextures(source.SplatIndices, source.Width, source.Depth, source.GroundVertexVisible);
		result.CliffSplatIndices = QuantizeCliffTextures(source.CliffSplatIndices, source.Width, source.Depth, source.CliffVertexVisible);
		RecalculateCellHeights(result);
		return result;
	}

	private static void RecalculateCellHeights(MapFolderTerrain terrain)
	{
		int width = terrain.Width;
		int depth = terrain.Depth;
		int stride = width + 1;
		if (terrain.CellHeights.Length != width * depth)
		{
			terrain.CellHeights = new float[width * depth];
		}

		for (int cellZ = 0; cellZ < depth; cellZ++)
		{
			for (int cellX = 0; cellX < width; cellX++)
			{
				int vertex = cellZ * stride + cellX;
				float total = terrain.VertexHeights[vertex]
				              + terrain.VertexHeights[vertex + 1]
				              + terrain.VertexHeights[vertex + stride]
				              + terrain.VertexHeights[vertex + stride + 1];
				terrain.CellHeights[cellZ * width + cellX] = total * 0.25f;
			}
		}
	}

	private static bool TryEvaluateHeight(ReadOnlySpan<float> vertexValues, float quantizationLevel, out float replacement)
	{
		replacement = 0f;
		if (vertexValues.Length == 0)
		{
			return false;
		}

		float sum = 0f;
		float minimum = float.MaxValue;
		float maximum = float.MinValue;
		for (int index = 0; index < vertexValues.Length; index++)
		{
			float value = vertexValues[index];
			sum += value;
			minimum = MathF.Min(minimum, value);
			maximum = MathF.Max(maximum, value);
		}

		float quantizationRange = MathF.Max(HeightRoundingStep, quantizationLevel * 0.25f);
		if (maximum - minimum > quantizationRange + 0.0001f)
		{
			return false;
		}

		float average = sum / vertexValues.Length;
		int withinRangeCount = 0;
		for (int index = 0; index < vertexValues.Length; index++)
		{
			if (MathF.Abs(vertexValues[index] - average) <= quantizationLevel + 0.0001f)
			{
				withinRangeCount++;
			}
		}

		if (withinRangeCount * UniformRegionRatioDenominator < vertexValues.Length * UniformRegionRatioNumerator)
		{
			return false;
		}

		replacement = MathF.Round(average / HeightRoundingStep, MidpointRounding.AwayFromZero) * HeightRoundingStep;
		return true;
	}

	private static bool TryEvaluateTexture(ReadOnlySpan<int> vertexValues, float quantizationLevel, out int replacement)
	{
		replacement = 0;
		if (vertexValues.Length == 0)
		{
			return false;
		}

		Span<int> sortedValues = vertexValues.Length <= 512
			? stackalloc int[vertexValues.Length]
			: new int[vertexValues.Length];
		vertexValues.CopyTo(sortedValues);
		sortedValues.Sort();
		int bestValue = sortedValues[0];
		int bestCount = 1;
		int currentValue = sortedValues[0];
		int currentCount = 1;
		for (int index = 1; index < sortedValues.Length; index++)
		{
			if (sortedValues[index] == currentValue)
			{
				currentCount++;
				continue;
			}

			if (currentCount > bestCount)
			{
				bestValue = currentValue;
				bestCount = currentCount;
			}

			currentValue = sortedValues[index];
			currentCount = 1;
		}

		if (currentCount > bestCount)
		{
			bestValue = currentValue;
			bestCount = currentCount;
		}

		if (bestCount * UniformRegionRatioDenominator < sortedValues.Length * UniformRegionRatioNumerator)
		{
			return false;
		}

		replacement = bestValue;
		return true;
	}
}
