using System;
using System.Collections.Generic;

namespace Realm.Shared.Terrain;

public static class TerrainToolMath
{
	public const float QuadSize = 2f;
	public const float TierHeight = 3f;
	public const float MinimumHeight = -10f;
	public const float MaximumHeight = 50f;
	public const float MinimumWaterDelta = 0.9f;
	public const float WaterCliffStepThreshold = TierHeight * 0.70f;
	public const float PaintBoundaryTolerance = 0.001f;
	public const float HeightStepTolerance = 0.001f;

	public static int BlockCellSpan(float brushRadius)
	{
		return Math.Max(1, (int)MathF.Round(brushRadius));
	}

	public static void GetBlockCellRange(
		float worldX,
		float worldZ,
		int width,
		int depth,
		float quadSize,
		int cellSpan,
		out int minimumX,
		out int minimumZ,
		out int maximumX,
		out int maximumZ)
	{
		float brushCellX = worldX / quadSize + width * 0.5f;
		float brushCellZ = worldZ / quadSize + depth * 0.5f;
		minimumX = (int)MathF.Floor(brushCellX - cellSpan * 0.5f + 0.5f);
		maximumX = minimumX + cellSpan - 1;
		minimumZ = (int)MathF.Floor(brushCellZ - cellSpan * 0.5f + 0.5f);
		maximumZ = minimumZ + cellSpan - 1;
	}

	public static float BlockWorldX(int cellX, int cellSpan, int width)
	{
		return (cellX + cellSpan * 0.5f - width * 0.5f) * QuadSize;
	}

	public static float BlockWorldZ(int cellZ, int cellSpan, int depth)
	{
		return (cellZ + cellSpan * 0.5f - depth * 0.5f) * QuadSize;
	}

	public static bool IsCellInBlockBrush(
		int cellX,
		int cellZ,
		float worldX,
		float worldZ,
		float quadSize,
		int cellSpan,
		bool square)
	{
		if (square)
		{
			return true;
		}

		float brushCellX = worldX / quadSize + 0f;
		float brushCellZ = worldZ / quadSize + 0f;
		return IsCircleCellInBrush(cellX, cellZ, brushCellX, brushCellZ, cellSpan * 0.5f);
	}

	public static bool IsCellInBlockBrush(
		int cellX,
		int cellZ,
		float worldX,
		float worldZ,
		int width,
		int depth,
		float quadSize,
		int cellSpan,
		bool square)
	{
		if (square)
		{
			return true;
		}

		float brushCellX = worldX / quadSize + width * 0.5f;
		float brushCellZ = worldZ / quadSize + depth * 0.5f;
		return IsCircleCellInBrush(cellX, cellZ, brushCellX, brushCellZ, cellSpan * 0.5f);
	}

	private static bool IsCircleCellInBrush(int cellX, int cellZ, float brushCellX, float brushCellZ, float radius)
	{
		float deltaX = (cellX + 0.5f) - brushCellX;
		float deltaZ = (cellZ + 0.5f) - brushCellZ;
		return deltaX * deltaX + deltaZ * deltaZ <= radius * radius;
	}

	public static float BrushDistance(
		int nodeX,
		int nodeZ,
		float worldX,
		float worldZ,
		int width,
		int depth,
		float quadSize,
		bool square)
	{
		float nodeWorldX = (nodeX - width * 0.5f) * quadSize;
		float nodeWorldZ = (nodeZ - depth * 0.5f) * quadSize;
		float deltaX = nodeWorldX - worldX;
		float deltaZ = nodeWorldZ - worldZ;
		if (square)
		{
			return MathF.Max(MathF.Abs(deltaX), MathF.Abs(deltaZ));
		}

		return MathF.Sqrt(deltaX * deltaX + deltaZ * deltaZ);
	}

	public static float ContinuousFalloff(float distance, float radius)
	{
		if (radius <= 0f || distance > radius)
		{
			return 0f;
		}

		return MathF.Sin((1f - distance / radius) * MathF.PI * 0.5f);
	}

	public static float ContinuousRaiseDelta(float oldHeight, float strength, float falloff, float tickSeconds)
	{
		return Math.Clamp(oldHeight + strength * falloff * tickSeconds, MinimumHeight, MaximumHeight);
	}

	public static float ContinuousLowerDelta(float oldHeight, float strength, float falloff, float tickSeconds)
	{
		return Math.Clamp(oldHeight - strength * falloff * tickSeconds, MinimumHeight, MaximumHeight);
	}

	public static float SmoothHeight(float oldHeight, float neighborAverage, float strength, float falloff, float tickSeconds)
	{
		float effectiveStrength = strength * 15f + 5f;
		float blend = Math.Clamp(effectiveStrength * falloff * tickSeconds, 0f, 1f);
		return Math.Clamp(oldHeight + (neighborAverage - oldHeight) * blend, MinimumHeight, MaximumHeight);
	}

	public static void GetPaintBlockRange(
		float worldX,
		float worldZ,
		float brushRadius,
		int width,
		int depth,
		float quadSize,
		out int minimumX,
		out int minimumZ,
		out int maximumX,
		out int maximumZ)
	{
		minimumX = Math.Clamp((int)MathF.Floor((worldX - brushRadius) / quadSize + width * 0.5f), 0, width);
		maximumX = Math.Clamp((int)MathF.Ceiling((worldX + brushRadius) / quadSize + width * 0.5f), 0, width);
		minimumZ = Math.Clamp((int)MathF.Floor((worldZ - brushRadius) / quadSize + depth * 0.5f), 0, depth);
		maximumZ = Math.Clamp((int)MathF.Ceiling((worldZ + brushRadius) / quadSize + depth * 0.5f), 0, depth);
	}

	public static bool IsPaintPointInBrush(
		int nodeX,
		int nodeZ,
		float worldX,
		float worldZ,
		int width,
		int depth,
		float quadSize,
		float brushRadius,
		bool square)
	{
		float nodeWorldX = (nodeX - width * 0.5f) * quadSize;
		float nodeWorldZ = (nodeZ - depth * 0.5f) * quadSize;
		float deltaX = nodeWorldX - worldX;
		float deltaZ = nodeWorldZ - worldZ;
		float reach = brushRadius + PaintBoundaryTolerance;
		if (square)
		{
			return MathF.Abs(deltaX) <= reach && MathF.Abs(deltaZ) <= reach;
		}

		return deltaX * deltaX + deltaZ * deltaZ <= reach * reach;
	}

	public static float PaintWorldX(int nodeX, float brushRadius, int width, int depth)
	{
		return (nodeX - width * 0.5f) * QuadSize;
	}

	public static float PaintWorldZ(int nodeZ, float brushRadius, int width, int depth)
	{
		return (nodeZ - depth * 0.5f) * QuadSize;
	}

	public static float CellCenterHeight(float[] heights, int stride, int cellX, int cellZ)
	{
		int vertex = cellZ * stride + cellX;
		return (heights[vertex] + heights[vertex + 1] + heights[vertex + stride + 1] + heights[vertex + stride]) * 0.25f;
	}

	public static float CellMinimumCorner(float[] heights, int stride, int cellX, int cellZ)
	{
		int vertex = cellZ * stride + cellX;
		return MathF.Min(MathF.Min(heights[vertex], heights[vertex + 1]), MathF.Min(heights[vertex + stride], heights[vertex + stride + 1]));
	}

	public static float CellMaximumCorner(float[] heights, int stride, int cellX, int cellZ)
	{
		int vertex = cellZ * stride + cellX;
		return MathF.Max(MathF.Max(heights[vertex], heights[vertex + 1]), MathF.Max(heights[vertex + stride], heights[vertex + stride + 1]));
	}
}

public class TerrainEditState
{
	public int Width { get; set; }

	public int Depth { get; set; }

	public float QuadSize { get; set; } = TerrainToolMath.QuadSize;

	public float[] Heights { get; set; } = Array.Empty<float>();

	public int[] GroundMaterials { get; set; } = Array.Empty<int>();

	public int[] CliffMaterials { get; set; } = Array.Empty<int>();

	public byte[] WaterModes { get; set; } = Array.Empty<byte>();

	public byte[] WaterProfiles { get; set; } = Array.Empty<byte>();

	public float[] WaterFields { get; set; } = Array.Empty<float>();

	public byte[] PathingCodes { get; set; } = Array.Empty<byte>();

	public int Stride => Width + 1;

	public int VertexCount => (Width + 1) * (Depth + 1);

	public int CellCount => Width * Depth;

	public TerrainEditState Clone()
	{
		return new TerrainEditState
		{
			Width = Width,
			Depth = Depth,
			QuadSize = QuadSize,
			Heights = (float[])Heights.Clone(),
			GroundMaterials = (int[])GroundMaterials.Clone(),
			CliffMaterials = (int[])CliffMaterials.Clone(),
			WaterModes = (byte[])WaterModes.Clone(),
			WaterProfiles = (byte[])WaterProfiles.Clone(),
			WaterFields = (float[])WaterFields.Clone(),
			PathingCodes = (byte[])PathingCodes.Clone()
		};
	}

	public float HeightAtVertex(int x, int z)
	{
		return Heights[z * Stride + x];
	}

	public float HeightAtCell(int x, int z)
	{
		return TerrainToolMath.CellCenterHeight(Heights, Stride, x, z);
	}
}

public class TerrainToolCall
{
	public string Tool { get; set; } = string.Empty;

	public float BrushRadius { get; set; } = 2f;

	public float BrushStrength { get; set; } = 0.5f;

	public bool Square { get; set; } = true;

	public bool BlockMode { get; set; }

	public float BlockLevelHeight { get; set; } = 2f;

	public float ExactHeight { get; set; }

	public int GroundSwatchIndex { get; set; }

	public int CliffSwatchIndex { get; set; }

	public string PaintChannel { get; set; } = "Both";

	public int WaterProfileIndex { get; set; }

	public float WaterHeight { get; set; } = 0.9f;

	public int PathingMask { get; set; }

	public bool PathingAdd { get; set; }

	public float WorldX { get; set; }

	public float WorldY { get; set; }

	public float WorldZ { get; set; }

	public int Ticks { get; set; } = 1;
}

public class TerrainEditDelta
{
	public bool Changed { get; set; }

	public bool HeightsChanged { get; set; }

	public bool GroundChanged { get; set; }

	public bool CliffChanged { get; set; }

	public bool WaterChanged { get; set; }

	public bool PathingChanged { get; set; }

	public int CellX { get; set; }

	public int CellZ { get; set; }

	public int CellWidth { get; set; }

	public int CellDepth { get; set; }

	public float[]? VertexHeights { get; set; }

	public int[]? GroundMaterials { get; set; }

	public int[]? CliffMaterials { get; set; }

	public byte[]? WaterModes { get; set; }

	public byte[]? WaterProfiles { get; set; }

	public float[]? WaterSurfaceHeights { get; set; }

	public int[]? PathingCodes { get; set; }

	public int ChangedVertexCount { get; set; }

	public int ChangedCellCount { get; set; }

	public int ChangedWaterCount { get; set; }

	public int ChangedPathingCount { get; set; }
}

public class TerrainWaterSample
{
	public float CenterHeight;

	public float MinimumCorner;

	public float MaximumCorner;

	public int MacroTier;
}

public class TerrainWaterPreview
{
	public List<int> FilledCells { get; set; } = new();

	public float SurfaceLevel { get; set; }

	public float ClickY { get; set; }

	public float WaterHeight { get; set; }

	public float WorldX { get; set; }

	public float WorldZ { get; set; }

	public int SeedX { get; set; }

	public int SeedZ { get; set; }
}

public static class TerrainToolSimulator
{
	private const float TickSeconds = 1f / 60f;

	public static TerrainEditDelta Apply(TerrainEditState state, TerrainToolCall call)
	{
		switch (call.Tool)
		{
			case "Height":
				return ApplyHeightBlock(state, call);
			case "Raise":
				return ApplyContinuousHeight(state, call, -1);
			case "Lower":
				return ApplyContinuousHeight(state, call, 1);
			case "Smooth":
				return ApplyContinuousSmooth(state, call);
			case "PaintTexture":
				return ApplyPaintBlock(state, call);
			case "FloodFill":
				return ApplyPaintFloodFill(state, call);
			case "Water":
				return ApplyWaterClick(state, call);
			case "FloodFillPathing":
				return ApplyPathingFloodFill(state, call);
			case "PaintPathing":
				return ApplyPathingPaint(state, call);
			default:
				throw new InvalidOperationException($"The terrain tool simulator does not support '{call.Tool}'.");
		}
	}

	public static float SampleHeightAtWorld(TerrainEditState state, float worldX, float worldZ)
	{
		float gridX = Math.Clamp(worldX / state.QuadSize + state.Width * 0.5f, 0f, state.Width);
		float gridZ = Math.Clamp(worldZ / state.QuadSize + state.Depth * 0.5f, 0f, state.Depth);
		int x0 = Math.Min((int)MathF.Floor(gridX), state.Width - 1);
		int z0 = Math.Min((int)MathF.Floor(gridZ), state.Depth - 1);
		int x1 = x0 + 1;
		int z1 = z0 + 1;
		float fractionX = gridX - x0;
		float fractionZ = gridZ - z0;
		float northWest = state.Heights[z0 * state.Stride + x0];
		float northEast = state.Heights[z0 * state.Stride + x1];
		float southWest = state.Heights[z1 * state.Stride + x0];
		float southEast = state.Heights[z1 * state.Stride + x1];
		float north = northWest + (northEast - northWest) * fractionX;
		float south = southWest + (southEast - southWest) * fractionX;
		return north + (south - north) * fractionZ;
	}

	private static TerrainEditDelta ApplyHeightBlock(TerrainEditState state, TerrainToolCall call)
	{
		int width = state.Width;
		int depth = state.Depth;
		int stride = state.Stride;
		float targetHeight = Math.Clamp(call.ExactHeight, TerrainToolMath.MinimumHeight, TerrainToolMath.MaximumHeight);
		int cellSpan = TerrainToolMath.BlockCellSpan(call.BrushRadius);
		TerrainToolMath.GetBlockCellRange(call.WorldX, call.WorldZ, width, depth, state.QuadSize, cellSpan, out int quadMinX, out int quadMinZ, out int quadMaxX, out int quadMaxZ);
		int minimumNodeX = int.MaxValue;
		int minimumNodeZ = int.MaxValue;
		int maximumNodeX = int.MinValue;
		int maximumNodeZ = int.MinValue;
		bool groundWrites = call.PaintChannel == "Ground" || call.PaintChannel == "Both";
		bool cliffWrites = call.PaintChannel == "Cliff" || call.PaintChannel == "Both";
		int changedVertices = 0;
		for (int cellZ = quadMinZ; cellZ <= quadMaxZ; cellZ++)
		{
			for (int cellX = quadMinX; cellX <= quadMaxX; cellX++)
			{
				if (cellX < 0 || cellX >= width || cellZ < 0 || cellZ >= depth)
				{
					continue;
				}

				if (!TerrainToolMath.IsCellInBlockBrush(cellX, cellZ, call.WorldX, call.WorldZ, width, depth, state.QuadSize, cellSpan, call.Square))
				{
					continue;
				}

				int corner = cellZ * stride + cellX;
				float oldCenter = (state.Heights[corner] + state.Heights[corner + 1] + state.Heights[corner + stride + 1] + state.Heights[corner + stride]) * 0.25f;
				bool waterCleared = ClearWaterAtCell(state, cellX, cellZ);
				if (MathF.Abs(oldCenter - targetHeight) <= TerrainToolMath.HeightStepTolerance && !waterCleared)
				{
					continue;
				}

				state.Heights[corner] = targetHeight;
				state.Heights[corner + 1] = targetHeight;
				state.Heights[corner + stride + 1] = targetHeight;
				state.Heights[corner + stride] = targetHeight;
				changedVertices += 4;
				TrackNode(ref minimumNodeX, ref minimumNodeZ, ref maximumNodeX, ref maximumNodeZ, cellX, cellZ);
				TrackNode(ref minimumNodeX, ref minimumNodeZ, ref maximumNodeX, ref maximumNodeZ, cellX + 1, cellZ + 1);
				if (groundWrites)
				{
					WriteSolidGround(state, cellX, cellZ, cellX + 1, cellZ + 1, call.GroundSwatchIndex);
				}

				if (cliffWrites)
				{
					WriteSolidCliff(state, cellX - 1, cellZ - 1, cellX + 2, cellZ + 2, call.CliffSwatchIndex);
				}
			}
		}

		if (minimumNodeX > maximumNodeX)
		{
			return new TerrainEditDelta();
		}

		return BuildNodeDelta(state, minimumNodeX, minimumNodeZ, maximumNodeX, maximumNodeZ, heightsChanged: true, groundChanged: groundWrites, cliffChanged: cliffWrites, changedVertices);
	}

	private static TerrainEditDelta ApplyContinuousHeight(TerrainEditState state, TerrainToolCall call, int raiseDirection)
	{
		int width = state.Width;
		int depth = state.Depth;
		int minimumNodeX = int.MaxValue;
		int minimumNodeZ = int.MaxValue;
		int maximumNodeX = int.MinValue;
		int maximumNodeZ = int.MinValue;
		int changedVertices = 0;
		float radius = Math.Max(0.5f, call.BrushRadius);
		float strength = call.BrushStrength;
		int ticks = Math.Max(1, call.Ticks);
		for (int tick = 0; tick < ticks; tick++)
		{
			int minNodeX = Math.Clamp((int)MathF.Floor((call.WorldX - radius) / state.QuadSize + width * 0.5f), 0, width);
			int maxNodeX = Math.Clamp((int)MathF.Ceiling((call.WorldX + radius) / state.QuadSize + width * 0.5f), 0, width);
			int minNodeZ = Math.Clamp((int)MathF.Floor((call.WorldZ - radius) / state.QuadSize + depth * 0.5f), 0, depth);
			int maxNodeZ = Math.Clamp((int)MathF.Ceiling((call.WorldZ + radius) / state.QuadSize + depth * 0.5f), 0, depth);
			for (int nodeZ = minNodeZ; nodeZ <= maxNodeZ; nodeZ++)
			{
				for (int nodeX = minNodeX; nodeX <= maxNodeX; nodeX++)
				{
					float distance = TerrainToolMath.BrushDistance(nodeX, nodeZ, call.WorldX, call.WorldZ, width, depth, state.QuadSize, call.Square);
					if (distance > radius)
					{
						continue;
					}

					float falloff = TerrainToolMath.ContinuousFalloff(distance, radius);
					int vertex = nodeZ * state.Stride + nodeX;
					float oldHeight = state.Heights[vertex];
					float newHeight = raiseDirection < 0
						? TerrainToolMath.ContinuousRaiseDelta(oldHeight, strength, falloff, TickSeconds)
						: TerrainToolMath.ContinuousLowerDelta(oldHeight, strength, falloff, TickSeconds);
					if (MathF.Abs(newHeight - oldHeight) <= TerrainToolMath.HeightStepTolerance)
					{
						continue;
					}

					state.Heights[vertex] = newHeight;
					changedVertices++;
					TrackNode(ref minimumNodeX, ref minimumNodeZ, ref maximumNodeX, ref maximumNodeZ, nodeX, nodeZ);
					int cliffMinX = Math.Max(0, nodeX - 2);
					int cliffMaxX = Math.Min(width, nodeX + 1);
					int cliffMinZ = Math.Max(0, nodeZ - 2);
					int cliffMaxZ = Math.Min(depth, nodeZ + 1);
					if (cliffMinX <= cliffMaxX && cliffMinZ <= cliffMaxZ)
					{
						WriteSolidCliff(state, cliffMinX, cliffMinZ, cliffMaxX, cliffMaxZ, call.CliffSwatchIndex);
						TrackNode(ref minimumNodeX, ref minimumNodeZ, ref maximumNodeX, ref maximumNodeZ, cliffMinX, cliffMinZ);
						TrackNode(ref minimumNodeX, ref minimumNodeZ, ref maximumNodeX, ref maximumNodeZ, cliffMaxX, cliffMaxZ);
					}
				}
			}
		}

		if (minimumNodeX > maximumNodeX)
		{
			return new TerrainEditDelta();
		}

		return BuildNodeDelta(state, minimumNodeX, minimumNodeZ, maximumNodeX, maximumNodeZ, heightsChanged: true, groundChanged: false, cliffChanged: true, changedVertices);
	}

	private static TerrainEditDelta ApplyContinuousSmooth(TerrainEditState state, TerrainToolCall call)
	{
		int width = state.Width;
		int depth = state.Depth;
		int minimumNodeX = int.MaxValue;
		int minimumNodeZ = int.MaxValue;
		int maximumNodeX = int.MinValue;
		int maximumNodeZ = int.MinValue;
		int changedVertices = 0;
		float radius = Math.Max(0.5f, call.BrushRadius);
		int ticks = Math.Max(1, call.Ticks);
		for (int tick = 0; tick < ticks; tick++)
		{
			int minNodeX = Math.Clamp((int)MathF.Floor((call.WorldX - radius) / state.QuadSize + width * 0.5f), 0, width);
			int maxNodeX = Math.Clamp((int)MathF.Ceiling((call.WorldX + radius) / state.QuadSize + width * 0.5f), 0, width);
			int minNodeZ = Math.Clamp((int)MathF.Floor((call.WorldZ - radius) / state.QuadSize + depth * 0.5f), 0, depth);
			int maxNodeZ = Math.Clamp((int)MathF.Ceiling((call.WorldZ + radius) / state.QuadSize + depth * 0.5f), 0, depth);
			for (int nodeZ = minNodeZ; nodeZ <= maxNodeZ; nodeZ++)
			{
				for (int nodeX = minNodeX; nodeX <= maxNodeX; nodeX++)
				{
					float distance = TerrainToolMath.BrushDistance(nodeX, nodeZ, call.WorldX, call.WorldZ, width, depth, state.QuadSize, call.Square);
					if (distance > radius)
					{
						continue;
					}

					float falloff = TerrainToolMath.ContinuousFalloff(distance, radius);
					float sum = 0f;
					int count = 0;
					for (int neighborZ = -1; neighborZ <= 1; neighborZ++)
					{
						for (int neighborX = -1; neighborX <= 1; neighborX++)
						{
							int sampleX = nodeX + neighborX;
							int sampleZ = nodeZ + neighborZ;
							if (sampleX >= 0 && sampleX <= width && sampleZ >= 0 && sampleZ <= depth)
							{
								sum += state.Heights[sampleZ * state.Stride + sampleX];
								count++;
							}
						}
					}

					float average = sum / count;
					int vertex = nodeZ * state.Stride + nodeX;
					float oldHeight = state.Heights[vertex];
					float newHeight = TerrainToolMath.SmoothHeight(oldHeight, average, call.BrushStrength, falloff, TickSeconds);
					if (MathF.Abs(newHeight - oldHeight) <= TerrainToolMath.HeightStepTolerance)
					{
						continue;
					}

					state.Heights[vertex] = newHeight;
					changedVertices++;
					TrackNode(ref minimumNodeX, ref minimumNodeZ, ref maximumNodeX, ref maximumNodeZ, nodeX, nodeZ);
				}
			}
		}

		if (minimumNodeX > maximumNodeX)
		{
			return new TerrainEditDelta();
		}

		return BuildNodeDelta(state, minimumNodeX, minimumNodeZ, maximumNodeX, maximumNodeZ, heightsChanged: true, groundChanged: false, cliffChanged: false, changedVertices);
	}

	private static TerrainEditDelta ApplyPaintBlock(TerrainEditState state, TerrainToolCall call)
	{
		int width = state.Width;
		int depth = state.Depth;
		float radius = Math.Max(0.5f, call.BrushRadius);
		TerrainToolMath.GetPaintBlockRange(call.WorldX, call.WorldZ, radius, width, depth, state.QuadSize, out int minPaintX, out int minPaintZ, out int maxPaintX, out int maxPaintZ);
		bool groundWrites = call.PaintChannel == "Ground" || call.PaintChannel == "Both";
		bool cliffWrites = call.PaintChannel == "Cliff" || call.PaintChannel == "Both";
		int minimumNodeX = int.MaxValue;
		int minimumNodeZ = int.MaxValue;
		int maximumNodeX = int.MinValue;
		int maximumNodeZ = int.MinValue;
		int changedNodes = 0;
		for (int nodeZ = minPaintZ; nodeZ <= maxPaintZ; nodeZ++)
		{
			for (int nodeX = minPaintX; nodeX <= maxPaintX; nodeX++)
			{
				if (!TerrainToolMath.IsPaintPointInBrush(nodeX, nodeZ, call.WorldX, call.WorldZ, width, depth, state.QuadSize, radius, call.Square))
				{
					continue;
				}

				int vertex = nodeZ * state.Stride + nodeX;
				if (groundWrites && state.GroundMaterials[vertex] != call.GroundSwatchIndex)
				{
					state.GroundMaterials[vertex] = call.GroundSwatchIndex;
					TrackNode(ref minimumNodeX, ref minimumNodeZ, ref maximumNodeX, ref maximumNodeZ, nodeX, nodeZ);
					changedNodes++;
				}

				if (cliffWrites && state.CliffMaterials[vertex] != call.CliffSwatchIndex)
				{
					state.CliffMaterials[vertex] = call.CliffSwatchIndex;
					TrackNode(ref minimumNodeX, ref minimumNodeZ, ref maximumNodeX, ref maximumNodeZ, nodeX, nodeZ);
					changedNodes++;
				}
			}
		}

		if (minimumNodeX > maximumNodeX)
		{
			return new TerrainEditDelta();
		}

		return BuildNodeDelta(state, minimumNodeX, minimumNodeZ, maximumNodeX, maximumNodeZ, heightsChanged: false, groundChanged: groundWrites, cliffChanged: cliffWrites, changedNodes);
	}

	private static TerrainEditDelta ApplyPaintFloodFill(TerrainEditState state, TerrainToolCall call)
	{
		int width = state.Width;
		int depth = state.Depth;
		int stride = state.Stride;
		bool groundChannel = call.PaintChannel != "Cliff";
		int[] materials = groundChannel ? state.GroundMaterials : state.CliffMaterials;
		int targetSwatch = groundChannel ? call.GroundSwatchIndex : call.CliffSwatchIndex;
		float gridX = call.WorldX / state.QuadSize + width * 0.5f;
		float gridZ = call.WorldZ / state.QuadSize + depth * 0.5f;
		int startX = Math.Clamp((int)MathF.Round(gridX), 0, width);
		int startZ = Math.Clamp((int)MathF.Round(gridZ), 0, depth);
		int startIndex = startZ * stride + startX;
		if (materials[startIndex] == targetSwatch)
		{
			return new TerrainEditDelta();
		}

		int startMaterial = materials[startIndex];
		var visited = new bool[materials.Length];
		var queue = new Queue<int>();
		var filled = new List<int>();
		visited[startIndex] = true;
		queue.Enqueue(startIndex);
		while (queue.Count > 0)
		{
			int current = queue.Dequeue();
			filled.Add(current);
			int currentX = current % stride;
			int currentZ = current / stride;
			for (int direction = 0; direction < 4; direction++)
			{
				int nextX = currentX + (direction == 0 ? -1 : direction == 1 ? 1 : 0);
				int nextZ = currentZ + (direction == 0 || direction == 1 ? 0 : direction == 2 ? -1 : 1);
				if (nextX < 0 || nextX > width || nextZ < 0 || nextZ > depth)
				{
					continue;
				}

				int next = nextZ * stride + nextX;
				if (visited[next] || materials[next] != startMaterial)
				{
					continue;
				}

				if (groundChannel && MathF.Abs(state.Heights[next] - state.Heights[current]) >= 1f)
				{
					continue;
				}

				visited[next] = true;
				queue.Enqueue(next);
			}
		}

		int minimumNodeX = int.MaxValue;
		int minimumNodeZ = int.MaxValue;
		int maximumNodeX = int.MinValue;
		int maximumNodeZ = int.MinValue;
		for (int index = 0; index < filled.Count; index++)
		{
			int vertex = filled[index];
			materials[vertex] = targetSwatch;
			int nodeX = vertex % stride;
			int nodeZ = vertex / stride;
			TrackNode(ref minimumNodeX, ref minimumNodeZ, ref maximumNodeX, ref maximumNodeZ, nodeX, nodeZ);
		}

		return BuildNodeDelta(state, minimumNodeX, minimumNodeZ, maximumNodeX, maximumNodeZ, heightsChanged: false, groundChanged: groundChannel, cliffChanged: !groundChannel, filled.Count);
	}

	private static TerrainEditDelta ApplyPathingPaint(TerrainEditState state, TerrainToolCall call)
	{
		int width = state.Width;
		int depth = state.Depth;
		int cellSpan = TerrainToolMath.BlockCellSpan(call.BrushRadius);
		TerrainToolMath.GetBlockCellRange(call.WorldX, call.WorldZ, width, depth, state.QuadSize, cellSpan, out int minX, out int minZ, out int maxX, out int maxZ);
		int minimumX = int.MaxValue;
		int minimumZ = int.MaxValue;
		int maximumX = int.MinValue;
		int maximumZ = int.MinValue;
		int changed = 0;
		for (int cellZ = minZ; cellZ <= maxZ; cellZ++)
		{
			for (int cellX = minX; cellX <= maxX; cellX++)
			{
				if (cellX < 0 || cellX >= width || cellZ < 0 || cellZ >= depth)
				{
					continue;
				}

				if (!TerrainToolMath.IsCellInBlockBrush(cellX, cellZ, call.WorldX, call.WorldZ, width, depth, state.QuadSize, cellSpan, call.Square))
				{
					continue;
				}

				int cell = cellZ * width + cellX;
				int before = state.PathingCodes[cell];
				int after = call.PathingAdd ? before | call.PathingMask : before & ~call.PathingMask;
				if (after == before)
				{
					continue;
				}

				state.PathingCodes[cell] = (byte)after;
				TrackNode(ref minimumX, ref minimumZ, ref maximumX, ref maximumZ, cellX, cellZ);
				changed++;
			}
		}

		if (minimumX > maximumX)
		{
			return new TerrainEditDelta();
		}

		return BuildCellDelta(state, minimumX, minimumZ, maximumX, maximumZ, waterChanged: false, pathingChanged: true, changed);
	}

	private static TerrainEditDelta ApplyPathingFloodFill(TerrainEditState state, TerrainToolCall call)
	{
		int width = state.Width;
		int depth = state.Depth;
		int startX = Math.Clamp((int)MathF.Floor(call.WorldX / state.QuadSize + width * 0.5f), 0, width - 1);
		int startZ = Math.Clamp((int)MathF.Floor(call.WorldZ / state.QuadSize + depth * 0.5f), 0, depth - 1);
		int startCell = startZ * width + startX;
		bool startQualifies = call.PathingAdd
			? (state.PathingCodes[startCell] & call.PathingMask) != call.PathingMask
			: (state.PathingCodes[startCell] & call.PathingMask) != 0;
		if (!startQualifies)
		{
			return new TerrainEditDelta();
		}

		int startGround = state.GroundMaterials[startZ * state.Stride + startX];
		byte startWater = state.WaterModes[startCell];
		float startHeight = state.HeightAtCell(startX, startZ);
		var visited = new bool[width * depth];
		var queue = new Queue<int>();
		var filled = new List<int>();
		visited[startCell] = true;
		queue.Enqueue(startCell);
		while (queue.Count > 0)
		{
			int cell = queue.Dequeue();
			filled.Add(cell);
			int cellX = cell % width;
			int cellZ = cell / width;
			for (int direction = 0; direction < 4; direction++)
			{
				int nextX = cellX + (direction == 0 ? -1 : direction == 1 ? 1 : 0);
				int nextZ = cellZ + (direction == 0 || direction == 1 ? 0 : direction == 2 ? -1 : 1);
				if (nextX < 0 || nextZ < 0 || nextX >= width || nextZ >= depth)
				{
					continue;
				}

				int nextCell = nextZ * width + nextX;
				if (visited[nextCell])
				{
					continue;
				}

				if (state.GroundMaterials[nextZ * state.Stride + nextX] != startGround || state.WaterModes[nextCell] != startWater)
				{
					continue;
				}

				if (MathF.Abs(state.HeightAtCell(nextX, nextZ) - startHeight) >= TerrainToolMath.TierHeight)
				{
					continue;
				}

				visited[nextCell] = true;
				queue.Enqueue(nextCell);
			}
		}

		int minimumX = int.MaxValue;
		int minimumZ = int.MaxValue;
		int maximumX = int.MinValue;
		int maximumZ = int.MinValue;
		for (int index = 0; index < filled.Count; index++)
		{
			int cell = filled[index];
			int before = state.PathingCodes[cell];
			state.PathingCodes[cell] = (byte)(call.PathingAdd ? before | call.PathingMask : before & ~call.PathingMask);
			int cellX = cell % width;
			int cellZ = cell / width;
			TrackNode(ref minimumX, ref minimumZ, ref maximumX, ref maximumZ, cellX, cellZ);
		}

		return BuildCellDelta(state, minimumX, minimumZ, maximumX, maximumZ, waterChanged: false, pathingChanged: true, filled.Count);
	}

	public static TerrainWaterSample[] BuildWaterSamples(TerrainEditState state)
	{
		var samples = new TerrainWaterSample[state.CellCount];
		for (int z = 0; z < state.Depth; z++)
		{
			for (int x = 0; x < state.Width; x++)
			{
				samples[z * state.Width + x] = new TerrainWaterSample
				{
					CenterHeight = Math.Clamp(state.HeightAtCell(x, z), TerrainToolMath.MinimumHeight, TerrainToolMath.MaximumHeight),
					MinimumCorner = TerrainToolMath.CellMinimumCorner(state.Heights, state.Stride, x, z),
					MaximumCorner = TerrainToolMath.CellMaximumCorner(state.Heights, state.Stride, x, z),
					MacroTier = Math.Clamp((int)MathF.Round(state.HeightAtCell(x, z) / TerrainToolMath.TierHeight), -16, 16)
				};
			}
		}

		return samples;
	}

	public static TerrainWaterPreview? PreviewWaterClick(TerrainEditState state, TerrainWaterSample[] samples, int seedCellX, int seedCellZ, int profileIndex, float desiredSurfaceLevel, float clickY)
	{
		int width = state.Width;
		int depth = state.Depth;
		if (seedCellX < 0 || seedCellX >= width || seedCellZ < 0 || seedCellZ >= depth)
		{
			return null;
		}

		int seedIndex = seedCellZ * width + seedCellX;
		float worldX = (seedCellX + 0.5f - width * 0.5f) * state.QuadSize;
		float worldZ = (seedCellZ + 0.5f - depth * 0.5f) * state.QuadSize;
		float desiredWaterHeight = desiredSurfaceLevel - clickY;
		float waterHeight = Math.Clamp(MathF.Round(desiredWaterHeight * 10f) / 10f, 0.1f, 15f);
		float surfaceLevel = clickY + waterHeight;
		List<int> filledCells = CollectWaterFloodCells(samples, width, depth, seedIndex, surfaceLevel);
		if (filledCells.Count == 0)
		{
			return null;
		}

		float fittedSurfaceLevel = FitWaterLevelToBasin(surfaceLevel, filledCells, samples);
		if (fittedSurfaceLevel > surfaceLevel)
		{
			surfaceLevel = fittedSurfaceLevel;
			filledCells = CollectWaterFloodCells(samples, width, depth, seedIndex, surfaceLevel);
		}

		TrimWaterToSubmergedCells(filledCells, samples, surfaceLevel);
		if (filledCells.Count == 0)
		{
			return null;
		}

		return new TerrainWaterPreview
		{
			FilledCells = filledCells,
			SurfaceLevel = surfaceLevel,
			ClickY = clickY,
			WaterHeight = waterHeight,
			WorldX = worldX,
			WorldZ = worldZ,
			SeedX = seedCellX,
			SeedZ = seedCellZ
		};
	}

	private static TerrainEditDelta ApplyWaterClick(TerrainEditState state, TerrainToolCall call)
	{
		TerrainWaterSample[] samples = BuildWaterSamples(state);
		int seedX = Math.Clamp((int)MathF.Floor(call.WorldX / state.QuadSize + state.Width * 0.5f), 0, state.Width - 1);
		int seedZ = Math.Clamp((int)MathF.Floor(call.WorldZ / state.QuadSize + state.Depth * 0.5f), 0, state.Depth - 1);
		float clickY = float.IsNaN(call.WorldY) || float.IsInfinity(call.WorldY)
			? state.HeightAtCell(seedX, seedZ)
			: call.WorldY;
		float waterHeight = call.WaterHeight > 0.001f ? call.WaterHeight : TerrainToolMath.MinimumWaterDelta;
		float desiredSurfaceLevel = clickY + waterHeight;
		TerrainWaterPreview? preview = PreviewWaterClick(state, samples, seedX, seedZ, call.WaterProfileIndex, desiredSurfaceLevel, clickY);
		if (preview == null)
		{
			return new TerrainEditDelta();
		}

		int minimumX = int.MaxValue;
		int minimumZ = int.MaxValue;
		int maximumX = int.MinValue;
		int maximumZ = int.MinValue;
		int changed = 0;
		for (int index = 0; index < preview.FilledCells.Count; index++)
		{
			int cell = preview.FilledCells[index];
			int cellX = cell % state.Width;
			int cellZ = cell / state.Width;
			byte mode = (byte)1;
			byte profile = (byte)Math.Clamp(call.WaterProfileIndex, 0, 255);
			float field = MathF.Max(TerrainToolMath.MinimumWaterDelta, preview.SurfaceLevel - samples[cell].MacroTier * TerrainToolMath.TierHeight);
			if (state.WaterModes[cell] != mode || state.WaterProfiles[cell] != profile || MathF.Abs(state.WaterFields[cell] - field) > 0.001f)
			{
				changed++;
			}

			state.WaterModes[cell] = mode;
			state.WaterProfiles[cell] = profile;
			state.WaterFields[cell] = field;
			TrackNode(ref minimumX, ref minimumZ, ref maximumX, ref maximumZ, cellX, cellZ);
		}

		return BuildCellDelta(state, minimumX, minimumZ, maximumX, maximumZ, waterChanged: true, pathingChanged: false, changed);
	}

	private static List<int> CollectWaterFloodCells(TerrainWaterSample[] samples, int width, int depth, int seedIndex, float baseWaterLevel)
	{
		var visited = new bool[samples.Length];
		var queue = new Queue<int>();
		var filledCells = new List<int>();
		visited[seedIndex] = true;
		queue.Enqueue(seedIndex);
		int[] offsetsX = { 0, 0, -1, 1 };
		int[] offsetsZ = { -1, 1, 0, 0 };
		while (queue.Count > 0)
		{
			int cellIndex = queue.Dequeue();
			filledCells.Add(cellIndex);
			int cellX = cellIndex % width;
			int cellZ = cellIndex / width;
			TerrainWaterSample currentCell = samples[cellIndex];
			for (int direction = 0; direction < 4; direction++)
			{
				int nextX = cellX + offsetsX[direction];
				int nextZ = cellZ + offsetsZ[direction];
				if (nextX < 0 || nextZ < 0 || nextX >= width || nextZ >= depth)
				{
					continue;
				}

				int nextIndex = nextZ * width + nextX;
				if (visited[nextIndex])
				{
					continue;
				}

				TerrainWaterSample nextCell = samples[nextIndex];
				float deltaHeight = nextCell.CenterHeight - currentCell.CenterHeight;
				bool allowSpread;
				if (deltaHeight <= 0.05f)
				{
					allowSpread = true;
				}
				else
				{
					float internalSpan = nextCell.MaximumCorner - nextCell.MinimumCorner;
					bool isCliffStep = nextCell.MacroTier - currentCell.MacroTier >= 1
					                   || deltaHeight >= TerrainToolMath.WaterCliffStepThreshold
					                   || internalSpan >= TerrainToolMath.WaterCliffStepThreshold;
					if (!isCliffStep)
					{
						allowSpread = true;
					}
					else
					{
						float obstacleHeight = MathF.Max(nextCell.MaximumCorner, nextCell.MacroTier * TerrainToolMath.TierHeight);
						allowSpread = baseWaterLevel >= obstacleHeight;
					}
				}

				if (allowSpread)
				{
					visited[nextIndex] = true;
					queue.Enqueue(nextIndex);
				}
			}
		}

		return filledCells;
	}

	private static float FitWaterLevelToBasin(float waterSurfaceLevel, List<int> filledCells, TerrainWaterSample[] samples)
	{
		float highestTierFloor = float.MinValue;
		for (int index = 0; index < filledCells.Count; index++)
		{
			TerrainWaterSample cell = samples[filledCells[index]];
			if (cell.CenterHeight >= waterSurfaceLevel - 0.001f)
			{
				continue;
			}

			float tierFloor = cell.MacroTier * TerrainToolMath.TierHeight;
			if (tierFloor > highestTierFloor)
			{
				highestTierFloor = tierFloor;
			}
		}

		if (highestTierFloor == float.MinValue)
		{
			return waterSurfaceLevel;
		}

		return MathF.Max(waterSurfaceLevel, highestTierFloor + TerrainToolMath.MinimumWaterDelta);
	}

	private static void TrimWaterToSubmergedCells(List<int> filledCells, TerrainWaterSample[] samples, float waterSurfaceLevel)
	{
		filledCells.RemoveAll(cellIndex =>
		{
			TerrainWaterSample cell = samples[cellIndex];
			if (cell.CenterHeight >= waterSurfaceLevel - 0.001f)
			{
				return true;
			}

			return cell.MacroTier * TerrainToolMath.TierHeight >= waterSurfaceLevel - 0.001f;
		});
	}

	private static bool ClearWaterAtCell(TerrainEditState state, int cellX, int cellZ)
	{
		int cell = cellZ * state.Width + cellX;
		if (cell < 0 || cell >= state.WaterModes.Length || state.WaterModes[cell] == 0)
		{
			return false;
		}

		state.WaterModes[cell] = 0;
		state.WaterProfiles[cell] = 0;
		state.WaterFields[cell] = 0f;
		return true;
	}

	private static void WriteSolidGround(TerrainEditState state, int minimumX, int minimumZ, int maximumX, int maximumZ, int swatchIndex)
	{
		int stride = state.Stride;
		int startX = Math.Max(0, minimumX);
		int endX = Math.Min(state.Width, maximumX);
		int startZ = Math.Max(0, minimumZ);
		int endZ = Math.Min(state.Depth, maximumZ);
		for (int nodeZ = startZ; nodeZ <= endZ; nodeZ++)
		{
			for (int nodeX = startX; nodeX <= endX; nodeX++)
			{
				state.GroundMaterials[nodeZ * stride + nodeX] = swatchIndex;
			}
		}
	}

	private static void WriteSolidCliff(TerrainEditState state, int minimumX, int minimumZ, int maximumX, int maximumZ, int swatchIndex)
	{
		int stride = state.Stride;
		int startX = Math.Max(0, minimumX);
		int endX = Math.Min(state.Width, maximumX);
		int startZ = Math.Max(0, minimumZ);
		int endZ = Math.Min(state.Depth, maximumZ);
		for (int nodeZ = startZ; nodeZ <= endZ; nodeZ++)
		{
			for (int nodeX = startX; nodeX <= endX; nodeX++)
			{
				state.CliffMaterials[nodeZ * stride + nodeX] = swatchIndex;
			}
		}
	}

	private static void TrackNode(ref int minimumX, ref int minimumZ, ref int maximumX, ref int maximumZ, int nodeX, int nodeZ)
	{
		if (nodeX < minimumX)
		{
			minimumX = nodeX;
		}

		if (nodeX > maximumX)
		{
			maximumX = nodeX;
		}

		if (nodeZ < minimumZ)
		{
			minimumZ = nodeZ;
		}

		if (nodeZ > maximumZ)
		{
			maximumZ = nodeZ;
		}
	}

	private static TerrainEditDelta BuildNodeDelta(
		TerrainEditState state,
		int minimumNodeX,
		int minimumNodeZ,
		int maximumNodeX,
		int maximumNodeZ,
		bool heightsChanged,
		bool groundChanged,
		bool cliffChanged,
		int changedCount)
	{
		int startX = Math.Clamp(minimumNodeX, 0, state.Width);
		int startZ = Math.Clamp(minimumNodeZ, 0, state.Depth);
		int endX = Math.Clamp(maximumNodeX, startX, state.Width);
		int endZ = Math.Clamp(maximumNodeZ, startZ, state.Depth);
		int vertexWidth = endX - startX + 1;
		int vertexDepth = endZ - startZ + 1;
		int vertexCount = vertexWidth * vertexDepth;
		var delta = new TerrainEditDelta
		{
			Changed = true,
			HeightsChanged = heightsChanged,
			GroundChanged = groundChanged,
			CliffChanged = cliffChanged,
			CellX = startX,
			CellZ = startZ,
			CellWidth = endX - startX,
			CellDepth = endZ - startZ,
			ChangedVertexCount = changedCount
		};
		if (heightsChanged)
		{
			delta.VertexHeights = new float[vertexCount];
		}

		if (groundChanged)
		{
			delta.GroundMaterials = new int[vertexCount];
		}

		if (cliffChanged)
		{
			delta.CliffMaterials = new int[vertexCount];
		}

		for (int localZ = 0; localZ < vertexDepth; localZ++)
		{
			int globalZ = startZ + localZ;
			int strideRow = globalZ * state.Stride;
			for (int localX = 0; localX < vertexWidth; localX++)
			{
				int vertex = strideRow + startX + localX;
				int localIndex = localZ * vertexWidth + localX;
				if (delta.VertexHeights != null)
				{
					delta.VertexHeights[localIndex] = state.Heights[vertex];
				}

				if (delta.GroundMaterials != null)
				{
					delta.GroundMaterials[localIndex] = state.GroundMaterials[vertex];
				}

				if (delta.CliffMaterials != null)
				{
					delta.CliffMaterials[localIndex] = state.CliffMaterials[vertex];
				}
			}
		}

		return delta;
	}

	private static TerrainEditDelta BuildCellDelta(
		TerrainEditState state,
		int minimumCellX,
		int minimumCellZ,
		int maximumCellX,
		int maximumCellZ,
		bool waterChanged,
		bool pathingChanged,
		int changedCount)
	{
		int startX = Math.Clamp(minimumCellX, 0, state.Width - 1);
		int startZ = Math.Clamp(minimumCellZ, 0, state.Depth - 1);
		int endX = Math.Clamp(maximumCellX, startX, state.Width - 1);
		int endZ = Math.Clamp(maximumCellZ, startZ, state.Depth - 1);
		int patchWidth = endX - startX + 1;
		int patchDepth = endZ - startZ + 1;
		int cellCount = patchWidth * patchDepth;
		var delta = new TerrainEditDelta
		{
			Changed = true,
			WaterChanged = waterChanged,
			PathingChanged = pathingChanged,
			CellX = startX,
			CellZ = startZ,
			CellWidth = patchWidth,
			CellDepth = patchDepth,
			ChangedCellCount = changedCount,
			ChangedWaterCount = waterChanged ? changedCount : 0,
			ChangedPathingCount = pathingChanged ? changedCount : 0
		};
		if (waterChanged)
		{
			delta.WaterModes = new byte[cellCount];
			delta.WaterProfiles = new byte[cellCount];
			delta.WaterSurfaceHeights = new float[cellCount];
		}

		if (pathingChanged)
		{
			delta.PathingCodes = new int[cellCount];
		}

		for (int localZ = 0; localZ < patchDepth; localZ++)
		{
			int globalZ = startZ + localZ;
			for (int localX = 0; localX < patchWidth; localX++)
			{
				int globalCell = globalZ * state.Width + startX + localX;
				int localIndex = localZ * patchWidth + localX;
				if (waterChanged)
				{
					delta.WaterModes![localIndex] = state.WaterModes[globalCell];
					delta.WaterProfiles![localIndex] = state.WaterProfiles[globalCell];
					delta.WaterSurfaceHeights![localIndex] = state.WaterFields[globalCell];
				}

				if (pathingChanged)
				{
					delta.PathingCodes![localIndex] = state.PathingCodes[globalCell];
				}
			}
		}

		return delta;
	}
}
