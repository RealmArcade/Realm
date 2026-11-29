using System;
using System.Collections.Generic;
using Realm.Ecs.Components.Terrain;

namespace Realm.MapGeneration;

public static class MinimapTerrainReconstructor
{
	public const float CloseMatchSquaredDistance = 0.02f;

	private const float WaterGreenOverRedFloor = 0.92f;

	public static ReconstructedTerrain Reconstruct(MinimapImage image, MapGenerationPalette palette, PropCatalog catalog, TerrainReconstructionOptions options)
	{
		int width = Math.Max(8, options.Width);
		int depth = Math.Max(8, options.Depth);
		int cellCount = width * depth;

		var grid = new MinimapFeatureGrid(image, width, depth);
		bool[] detectedWater = BuildWaterMask(grid, width, depth, options);
		MinimapTerrainSegments segments = MinimapTerrainSegmenter.Build(grid, detectedWater, width, depth);
		SegmentStyles styles = ChooseSegmentStyles(grid, segments, palette);
		bool[] waterMask = MergeLiquidSegments(detectedWater, segments.Labels, styles);
		(byte[] waterProfiles, float[] liquidMatchDistances) = BuildLiquidProfiles(grid, segments.Labels, styles, waterMask, palette);
		UnifyLiquidBodies(waterProfiles, waterMask, width, depth);
		TerrainSurfaceKind[] kinds = BuildCellKinds(segments, waterMask);
		float[] cellHeights = BuildCellHeights(segments.Cells, kinds, waterMask, width, depth, options);
		(float[] waterSurface, byte[] waterModes) = BuildWater(cellHeights, waterMask, width, depth, options);
		float[] vertexHeights = BuildVertexHeights(cellHeights, width, depth);
		float[] forestMask = BuildForestMask(segments.Cells, kinds, waterMask, width, depth);

		int matchedCells = 0;
		int poorlyMatchedCells = 0;
		float worstMatchDistance = 0f;
		for (int index = 0; index < cellCount; index++)
		{
			int label = segments.Labels[index];
			float distance = label > 0 ? styles.DistanceByLabel[label] : liquidMatchDistances[index];
			matchedCells++;
			if (distance > worstMatchDistance)
			{
				worstMatchDistance = distance;
			}

			if (distance > CloseMatchSquaredDistance)
			{
				poorlyMatchedCells++;
			}
		}

		var terrain = new ReconstructedTerrain
		{
			Width = width,
			Depth = depth,
			QuadSize = options.QuadSize,
			TierHeight = options.TierHeight,
			VertexHeights = vertexHeights,
			CellHeights = cellHeights,
			WaterSurfaceHeights = waterSurface,
			WaterModes = waterModes,
			SplatIndices = new int[(width + 1) * (depth + 1)],
			CliffSplatIndices = new int[(width + 1) * (depth + 1)],
			PathingCodes = new byte[cellCount],
			CellKinds = kinds,
			WaterMask = waterMask,
			ForestMask = new bool[cellCount],
			FeatureColours = BuildFeatureColours(grid),
			RegionColours = BuildRegionColours(grid, segments),
			SegmentLabels = segments.Labels,
			WaterProfileIndices = waterProfiles,
			MatchedCellCount = matchedCells,
			PoorlyMatchedCellCount = poorlyMatchedCells,
			WorstMatchDistance = worstMatchDistance
		};

		for (int index = 0; index < cellCount; index++)
		{
			terrain.ForestMask[index] = forestMask[index] > 0.5f;
		}

		AssignSplats(terrain, segments.Labels, styles.GroundSwatchByLabel, palette);
		AssignPathing(terrain);

		if (options.PlaceProps)
		{
			List<GeneratedProp> detectedProps = MinimapObjectDetector.Detect(image, segments.Cells, waterMask, width, depth, options.QuadSize, catalog, options);
			for (int propIndex = 0; propIndex < detectedProps.Count; propIndex++)
			{
				GeneratedProp prop = detectedProps[propIndex];
				float targetY = terrain.CellHeights[CellIndexForWorld(prop, width, depth, options.QuadSize)];
				terrain.Props.Add(prop with { Y = targetY });
			}
		}

		return terrain;
	}

	private class SegmentStyles
	{
		public SegmentStyles(int segmentCount)
		{
			GroundSwatchByLabel = new int[segmentCount + 1];
			LiquidProfileByLabel = new int[segmentCount + 1];
			DistanceByLabel = new float[segmentCount + 1];
			Array.Fill(GroundSwatchByLabel, -1);
			Array.Fill(LiquidProfileByLabel, -1);
		}

		public int[] GroundSwatchByLabel { get; }

		public int[] LiquidProfileByLabel { get; }

		public float[] DistanceByLabel { get; }
	}

	private static SegmentStyles ChooseSegmentStyles(MinimapFeatureGrid grid, MinimapTerrainSegments segments, MapGenerationPalette palette)
	{
		var styles = new SegmentStyles(segments.SegmentCount);
		if (segments.SegmentCount == 0 || palette.IsEmpty)
		{
			return styles;
		}

		var counts = new int[segments.SegmentCount + 1];
		var sumRed = new double[segments.SegmentCount + 1];
		var sumGreen = new double[segments.SegmentCount + 1];
		var sumBlue = new double[segments.SegmentCount + 1];
		for (int index = 0; index < segments.Labels.Length; index++)
		{
			int label = segments.Labels[index];
			if (label <= 0)
			{
				continue;
			}

			MinimapCellFeatures cell = grid.Cells[index];
			counts[label]++;
			sumRed[label] += cell.Red;
			sumGreen[label] += cell.Green;
			sumBlue[label] += cell.Blue;
		}

		for (int label = 1; label <= segments.SegmentCount; label++)
		{
			int count = counts[label];
			if (count <= 0)
			{
				continue;
			}

			float red = (float)(sumRed[label] / count);
			float green = (float)(sumGreen[label] / count);
			float blue = (float)(sumBlue[label] / count);
			if (!palette.TryFindBestMatch(red, green, blue, out TerrainSwatch match, out bool isLiquid, out float distance))
			{
				continue;
			}

			styles.DistanceByLabel[label] = distance;
			if (isLiquid)
			{
				styles.LiquidProfileByLabel[label] = Math.Clamp(match.Index, 0, 255);
				continue;
			}

			styles.GroundSwatchByLabel[label] = match.Index;
		}

		return styles;
	}

	private static bool[] MergeLiquidSegments(bool[] detectedWater, int[] segmentLabels, SegmentStyles styles)
	{
		var mask = new bool[segmentLabels.Length];
		Array.Copy(detectedWater, mask, Math.Min(detectedWater.Length, mask.Length));
		for (int index = 0; index < segmentLabels.Length; index++)
		{
			int label = segmentLabels[index];
			if (label > 0 && label < styles.LiquidProfileByLabel.Length && styles.LiquidProfileByLabel[label] >= 0)
			{
				mask[index] = true;
			}
		}

		return mask;
	}

	private static (byte[] Profiles, float[] Distances) BuildLiquidProfiles(MinimapFeatureGrid grid, int[] segmentLabels, SegmentStyles styles, bool[] waterMask, MapGenerationPalette palette)
	{
		var profiles = new byte[waterMask.Length];
		var distances = new float[waterMask.Length];
		for (int index = 0; index < waterMask.Length; index++)
		{
			if (!waterMask[index])
			{
				continue;
			}

			int label = segmentLabels[index];
			if (label > 0 && label < styles.LiquidProfileByLabel.Length && styles.LiquidProfileByLabel[label] >= 0)
			{
				profiles[index] = (byte)styles.LiquidProfileByLabel[label];
				distances[index] = styles.DistanceByLabel[label];
				continue;
			}

			MinimapCellFeatures cell = grid.Cells[index];
			if (!palette.TryFindLiquid(cell.Red, cell.Green, cell.Blue, out TerrainSwatch liquid, out float distance))
			{
				continue;
			}

			profiles[index] = (byte)Math.Clamp(liquid.Index, 0, 255);
			distances[index] = distance;
		}

		return (profiles, distances);
	}

	private static void UnifyLiquidBodies(byte[] waterProfiles, bool[] waterMask, int width, int depth)
	{
		List<List<int>> bodies = MinimapMaskOperations.LabelComponents(waterMask, width, depth, 1);
		var votes = new int[256];
		for (int bodyIndex = 0; bodyIndex < bodies.Count; bodyIndex++)
		{
			List<int> cells = bodies[bodyIndex];
			Array.Clear(votes);
			for (int cellIndex = 0; cellIndex < cells.Count; cellIndex++)
			{
				votes[waterProfiles[cells[cellIndex]]]++;
			}

			int winningProfile = waterProfiles[cells[0]];
			for (int profileIndex = 0; profileIndex < votes.Length; profileIndex++)
			{
				if (votes[profileIndex] > votes[winningProfile])
				{
					winningProfile = profileIndex;
				}
			}

			for (int cellIndex = 0; cellIndex < cells.Count; cellIndex++)
			{
				waterProfiles[cells[cellIndex]] = (byte)winningProfile;
			}
		}
	}

	private static TerrainSurfaceKind[] BuildCellKinds(MinimapTerrainSegments segments, bool[] waterMask)
	{
		var kinds = new TerrainSurfaceKind[segments.Labels.Length];
		for (int index = 0; index < kinds.Length; index++)
		{
			int label = segments.Labels[index];
			kinds[index] = waterMask[index]
				? TerrainSurfaceKind.Water
				: label > 0 ? segments.Kinds[label] : TerrainSurfaceClassifier.ClassifyCell(segments.Cells[index]);
		}

		return kinds;
	}

	private static float[] BuildRegionColours(MinimapFeatureGrid grid, MinimapTerrainSegments segments)
	{
		var colours = new float[grid.Cells.Length * 3];
		for (int index = 0; index < grid.Cells.Length; index++)
		{
			MinimapCellFeatures cell = segments.Labels[index] > 0 ? segments.Cells[index] : grid.Cells[index];
			colours[index * 3] = cell.Red;
			colours[index * 3 + 1] = cell.Green;
			colours[index * 3 + 2] = cell.Blue;
		}

		return colours;
	}

	private static float[] BuildFeatureColours(MinimapFeatureGrid grid)
	{
		var colours = new float[grid.Cells.Length * 3];
		for (int index = 0; index < grid.Cells.Length; index++)
		{
			colours[index * 3] = grid.Cells[index].Red;
			colours[index * 3 + 1] = grid.Cells[index].Green;
			colours[index * 3 + 2] = grid.Cells[index].Blue;
		}

		return colours;
	}

	private static bool[] BuildWaterMask(MinimapFeatureGrid grid, int width, int depth, TerrainReconstructionOptions options)
	{
		var raw = new bool[width * depth];
		for (int index = 0; index < raw.Length; index++)
		{
			raw[index] = IsWaterColor(grid.Cells[index]);
		}

		bool[] filtered = MinimapMaskOperations.MajorityFilter(raw, width, depth, 2);
		int minimumCells = Math.Max(6, (int)(width * depth * options.MinimumLakeFraction));
		List<List<int>> components = MinimapMaskOperations.LabelComponents(filtered, width, depth, minimumCells);
		var mask = new bool[width * depth];
		for (int componentIndex = 0; componentIndex < components.Count; componentIndex++)
		{
			List<int> cells = components[componentIndex];
			float detailSum = 0f;
			float contrastSum = 0f;
			for (int cellIndex = 0; cellIndex < cells.Count; cellIndex++)
			{
				detailSum += grid.Cells[cells[cellIndex]].TextureDetail;
				contrastSum += grid.Cells[cells[cellIndex]].LocalContrast;
			}

			if (detailSum / Math.Max(1, cells.Count) > 0.05f || contrastSum / Math.Max(1, cells.Count) > 0.06f)
			{
				continue;
			}

			float blueRedSum = 0f;
			float valueSum = 0f;
			for (int cellIndex = 0; cellIndex < cells.Count; cellIndex++)
			{
				MinimapCellFeatures cell = grid.Cells[cells[cellIndex]];
				blueRedSum += cell.Blue - cell.Red;
				valueSum += cell.Value;
			}

			if (blueRedSum / Math.Max(1, cells.Count) < 0.055f || valueSum / Math.Max(1, cells.Count) < 0.14f)
			{
				continue;
			}

			for (int cellIndex = 0; cellIndex < cells.Count; cellIndex++)
			{
				mask[cells[cellIndex]] = true;
			}
		}

		int wetCells = 0;
		for (int index = 0; index < mask.Length; index++)
		{
			if (mask[index])
			{
				wetCells++;
			}
		}

		if (wetCells < mask.Length * options.MinimumWaterFraction)
		{
			Array.Clear(mask);
		}

		return mask;
	}

	private static bool IsWaterColor(MinimapCellFeatures cell)
	{
		bool blueOverRed = cell.Green >= cell.Red * WaterGreenOverRedFloor;
		bool blueHue = cell.Hue >= 165f && cell.Hue <= 265f;
		if (blueHue && blueOverRed && cell.Saturation >= 0.16f && cell.Value > 0.06f)
		{
			return true;
		}

		if (cell.Blue > cell.Red * 1.10f && cell.Blue > cell.Green * 0.98f && cell.Blue - cell.Red > 0.05f && blueOverRed)
		{
			return true;
		}

		if (cell.Saturation < 0.14f && cell.Value < 0.34f && cell.Blue > cell.Red * 1.06f && blueOverRed)
		{
			return true;
		}

		return false;
	}

	private static float[] BuildForestMask(MinimapCellFeatures[] cells, TerrainSurfaceKind[] kinds, bool[] waterMask, int width, int depth)
	{
		var forest = new float[width * depth];
		for (int index = 0; index < forest.Length; index++)
		{
			if (waterMask[index])
			{
				continue;
			}

			MinimapCellFeatures cell = cells[index];
			bool greenDominant = cell.Green >= cell.Red * 1.02f && cell.Green > cell.Blue * 0.97f;
			if (!greenDominant)
			{
				continue;
			}

			if (kinds[index] == TerrainSurfaceKind.Forest)
			{
				forest[index] = 1f;
				continue;
			}

			if (cell.Value < 0.42f && cell.Saturation > 0.18f)
			{
				forest[index] = 1f;
			}
		}

		bool[] mask = new bool[forest.Length];
		for (int index = 0; index < forest.Length; index++)
		{
			mask[index] = forest[index] > 0.5f;
		}

		bool[] cleaned = MinimapMaskOperations.MajorityFilter(mask, width, depth, 1);
		var result = new float[forest.Length];
		for (int index = 0; index < result.Length; index++)
		{
			result[index] = cleaned[index] ? 1f : 0f;
		}

		return result;
	}

	private static float[] BuildCellHeights(MinimapCellFeatures[] cells, TerrainSurfaceKind[] kinds, bool[] waterMask, int width, int depth, TerrainReconstructionOptions options)
	{
		var heights = new float[width * depth];
		float landBase = options.BaseHeightTier * options.TierHeight;

		var offsets = new float[width * depth];
		for (int index = 0; index < offsets.Length; index++)
		{
			offsets[index] = KindHeightOffset(kinds[index], options.TierHeight);
		}

		float[] broad = BoxBlur(offsets, width, depth, Math.Max(2, Math.Min(width, depth) / 14) | 1);
		for (int index = 0; index < heights.Length; index++)
		{
			MinimapCellFeatures cell = cells[index];
			float relief = Math.Clamp(cell.LocalContrast / 0.05f, 0f, 1f) * options.TierHeight * 0.5f;
			heights[index] = landBase + offsets[index] * 0.35f + broad[index] * 0.25f + relief;
		}

		int landShoreFalloff = Math.Max(1, Math.Min(width, depth) / 24);
		for (int index = 0; index < heights.Length; index++)
		{
			if (waterMask[index])
			{
				heights[index] = 0f;
				continue;
			}

			if (IsNearBorder(index % width, index / width, width, depth, landShoreFalloff) && BorderIsWater(waterMask, width, depth))
			{
				heights[index] -= options.TierHeight * 0.35f;
			}
		}

		if (!options.QuantizeHeights)
		{
			return heights;
		}

		for (int index = 0; index < heights.Length; index++)
		{
			if (waterMask[index])
			{
				continue;
			}

			float tierOffset = MathF.Round((heights[index] - landBase) / (options.TierHeight * 0.5f)) * 0.5f;
			heights[index] = landBase + tierOffset * options.TierHeight;
		}

		return heights;
	}

	private static bool BorderIsWater(bool[] waterMask, int width, int depth)
	{
		int wet = 0;
		int total = 0;
		for (int x = 0; x < width; x++)
		{
			if (waterMask[x]) wet++;
			if (waterMask[(depth - 1) * width + x]) wet++;
			total += 2;
		}

		for (int z = 0; z < depth; z++)
		{
			if (waterMask[z * width]) wet++;
			if (waterMask[z * width + width - 1]) wet++;
			total += 2;
		}

		return wet > total / 3;
	}

	private static bool IsNearBorder(int x, int z, int width, int depth, int margin)
	{
		return x < margin || z < margin || x >= width - margin || z >= depth - margin;
	}

	private static float KindHeightOffset(TerrainSurfaceKind kind, float tierHeight)
	{
		return kind switch
		{
			TerrainSurfaceKind.Water => -tierHeight,
			TerrainSurfaceKind.Sand => -tierHeight * 0.16f,
			TerrainSurfaceKind.Soil => -tierHeight * 0.03f,
			TerrainSurfaceKind.Grass => 0f,
			TerrainSurfaceKind.Forest => tierHeight * 0.03f,
			TerrainSurfaceKind.Rock => tierHeight * 0.35f,
			TerrainSurfaceKind.Snow => tierHeight * 0.9f,
			_ => 0f
		};
	}

	private static (float[] SurfaceHeights, byte[] Modes) BuildWater(float[] cellHeights, bool[] waterMask, int width, int depth, TerrainReconstructionOptions options)
	{
		var surfaceHeights = new float[width * depth];
		var modes = new byte[width * depth];
		List<List<int>> components = MinimapMaskOperations.LabelComponents(waterMask, width, depth, 1);
		int[] distanceToLand = MinimapMaskOperations.DistanceToMask(Invert(waterMask), width, depth);
		float maximumDistance = Math.Max(2f, Math.Min(width, depth) * 0.10f);

		var componentSurfaces = new float[components.Count];
		for (int componentIndex = 0; componentIndex < components.Count; componentIndex++)
		{
			List<int> cells = components[componentIndex];
			var shoreHeights = new List<float>();
			for (int cellIndex = 0; cellIndex < cells.Count; cellIndex++)
			{
				int cell = cells[cellIndex];
				int cellX = cell % width;
				int cellZ = cell / width;
				CollectShoreHeights(cellHeights, waterMask, width, depth, cellX - 1, cellZ, shoreHeights);
				CollectShoreHeights(cellHeights, waterMask, width, depth, cellX + 1, cellZ, shoreHeights);
				CollectShoreHeights(cellHeights, waterMask, width, depth, cellX, cellZ - 1, shoreHeights);
				CollectShoreHeights(cellHeights, waterMask, width, depth, cellX, cellZ + 1, shoreHeights);
			}

			float surface = shoreHeights.Count > 0 ? Median(shoreHeights) - options.WaterSurfaceDrop : -options.WaterSurfaceDrop;
			componentSurfaces[componentIndex] = surface;
		}

		int[] labels = LabelWaterCells(waterMask, width, depth);
		for (int index = 0; index < waterMask.Length; index++)
		{
			if (!waterMask[index])
			{
				continue;
			}

			int label = labels[index];
			float surface = label > 0 && label <= componentSurfaces.Length ? componentSurfaces[label - 1] : -options.WaterSurfaceDrop;
			float normalisedDepth = Math.Clamp(distanceToLand[index] / maximumDistance, 0f, 1f);
			float bottom = surface - (options.TierHeight * 0.35f + normalisedDepth * options.TierHeight * 1.1f);
			float surfaceTierFloor = MathF.Floor(surface / options.TierHeight) * options.TierHeight;
			float deepestHoldableBottom = surfaceTierFloor - options.TierHeight * 0.75f;
			if (bottom > deepestHoldableBottom) bottom = deepestHoldableBottom;
			cellHeights[index] = bottom;
			surfaceHeights[index] = surface;
			modes[index] = normalisedDepth > 0.45f ? (byte)2 : (byte)1;
		}

		return (surfaceHeights, modes);
	}

	private static int[] LabelWaterCells(bool[] waterMask, int width, int depth)
	{
		var labels = new int[waterMask.Length];
		var queue = new Queue<int>();
		int label = 0;
		for (int start = 0; start < waterMask.Length; start++)
		{
			if (!waterMask[start] || labels[start] != 0) continue;
			label++;
			queue.Enqueue(start);
			labels[start] = label;
			while (queue.Count > 0)
			{
				int cell = queue.Dequeue();
				int cellX = cell % width;
				int cellZ = cell / width;
				Visit(cellX - 1, cellZ);
				Visit(cellX + 1, cellZ);
				Visit(cellX, cellZ - 1);
				Visit(cellX, cellZ + 1);
			}
		}

		return labels;

		void Visit(int x, int z)
		{
			if (x < 0 || x >= width || z < 0 || z >= depth) return;
			int index = z * width + x;
			if (!waterMask[index] || labels[index] != 0) return;
			labels[index] = label;
			queue.Enqueue(index);
		}
	}

	private static void CollectShoreHeights(float[] cellHeights, bool[] waterMask, int width, int depth, int x, int z, List<float> heights)
	{
		if (x < 0 || x >= width || z < 0 || z >= depth) return;
		int index = z * width + x;
		if (waterMask[index]) return;
		heights.Add(cellHeights[index]);
	}

	private static float Median(List<float> values)
	{
		values.Sort();
		return values[values.Count / 2];
	}

	private static bool[] Invert(bool[] mask)
	{
		var inverted = new bool[mask.Length];
		for (int index = 0; index < mask.Length; index++)
		{
			inverted[index] = !mask[index];
		}

		return inverted;
	}

	private static float[] BuildVertexHeights(float[] cellHeights, int width, int depth)
	{
		var vertices = new float[(width + 1) * (depth + 1)];
		for (int z = 0; z <= depth; z++)
		{
			for (int x = 0; x <= width; x++)
			{
				double sum = 0;
				int count = 0;
				Accumulate(cellHeights, width, depth, x - 1, z - 1, ref sum, ref count);
				Accumulate(cellHeights, width, depth, x, z - 1, ref sum, ref count);
				Accumulate(cellHeights, width, depth, x - 1, z, ref sum, ref count);
				Accumulate(cellHeights, width, depth, x, z, ref sum, ref count);
				vertices[z * (width + 1) + x] = (float)(sum / Math.Max(1, count));
			}
		}

		return vertices;
	}

	private static void Accumulate(float[] cellHeights, int width, int depth, int x, int z, ref double sum, ref int count)
	{
		if (x < 0 || x >= width || z < 0 || z >= depth) return;
		sum += cellHeights[z * width + x];
		count++;
	}

	private static float[] BoxBlur(float[] values, int width, int depth, int radius)
	{
		int effectiveRadius = Math.Max(1, radius / 2);
		var horizontal = new float[values.Length];
		var result = new float[values.Length];
		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				float sum = 0;
				int count = 0;
				for (int offset = -effectiveRadius; offset <= effectiveRadius; offset++)
				{
					int sampleX = x + offset;
					if (sampleX < 0 || sampleX >= width) continue;
					sum += values[z * width + sampleX];
					count++;
				}

				horizontal[z * width + x] = sum / Math.Max(1, count);
			}
		}

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				float sum = 0;
				int count = 0;
				for (int offset = -effectiveRadius; offset <= effectiveRadius; offset++)
				{
					int sampleZ = z + offset;
					if (sampleZ < 0 || sampleZ >= depth) continue;
					sum += horizontal[sampleZ * width + x];
					count++;
				}

				result[z * width + x] = sum / Math.Max(1, count);
			}
		}

		return result;
	}

	private static void AssignSplats(ReconstructedTerrain terrain, int[] segmentLabels, int[] groundSwatches, MapGenerationPalette palette)
	{
		int width = terrain.Width;
		int depth = terrain.Depth;
		int[] cliffSwatches = ChooseCliffSwatches(terrain, segmentLabels, groundSwatches, palette);
		for (int z = 0; z <= depth; z++)
		{
			for (int x = 0; x <= width; x++)
			{
				int cellIndex = DominantVertexCell(terrain, x, z);
				int nodeIndex = z * (width + 1) + x;
				if (terrain.WaterMask[cellIndex])
				{
					float red = terrain.RegionColours[cellIndex * 3];
					float green = terrain.RegionColours[cellIndex * 3 + 1];
					float blue = terrain.RegionColours[cellIndex * 3 + 2];
					TerrainSwatch bed = palette.FindNearestColour(red, green, blue);
					terrain.SplatIndices[nodeIndex] = bed.Index;
					terrain.CliffSplatIndices[nodeIndex] = bed.Index;
					continue;
				}

				int label = segmentLabels[cellIndex];
				if (label > 0 && label < groundSwatches.Length && groundSwatches[label] >= 0)
				{
					terrain.SplatIndices[nodeIndex] = groundSwatches[label];
					terrain.CliffSplatIndices[nodeIndex] = cliffSwatches[label] >= 0 ? cliffSwatches[label] : groundSwatches[label];
					continue;
				}

				float fallbackRed = terrain.RegionColours[cellIndex * 3];
				float fallbackGreen = terrain.RegionColours[cellIndex * 3 + 1];
				float fallbackBlue = terrain.RegionColours[cellIndex * 3 + 2];
				TerrainSwatch fallback = palette.FindNearestColour(fallbackRed, fallbackGreen, fallbackBlue);
				terrain.SplatIndices[nodeIndex] = fallback.Index;
				terrain.CliffSplatIndices[nodeIndex] = fallback.Index;
			}
		}
	}

	private static int[] ChooseCliffSwatches(ReconstructedTerrain terrain, int[] segmentLabels, int[] groundSwatches, MapGenerationPalette palette)
	{
		int segmentCount = 0;
		for (int index = 0; index < segmentLabels.Length; index++)
		{
			segmentCount = Math.Max(segmentCount, segmentLabels[index]);
		}

		var chosen = new int[segmentCount + 1];
		Array.Fill(chosen, -1);
		var seen = new bool[segmentCount + 1];
		for (int index = 0; index < segmentLabels.Length; index++)
		{
			int label = segmentLabels[index];
			if (label <= 0 || seen[label] || label >= groundSwatches.Length || groundSwatches[label] < 0)
			{
				continue;
			}

			seen[label] = true;
			float red = terrain.RegionColours[index * 3];
			float green = terrain.RegionColours[index * 3 + 1];
			float blue = terrain.RegionColours[index * 3 + 2];
			chosen[label] = palette.FindNearestColour(red, green, blue).Index;
		}

		return chosen;
	}

	private static int DominantVertexCell(ReconstructedTerrain terrain, int vertexX, int vertexZ)
	{
		int width = terrain.Width;
		int depth = terrain.Depth;
		Span<int> candidates = stackalloc int[4];
		int count = 0;
		for (int offsetZ = -1; offsetZ <= 0; offsetZ++)
		{
			for (int offsetX = -1; offsetX <= 0; offsetX++)
			{
				int x = vertexX + offsetX;
				int z = vertexZ + offsetZ;
				if (x < 0 || x >= width || z < 0 || z >= depth)
				{
					continue;
				}

				int index = z * width + x;
				if (terrain.WaterMask[index])
				{
					continue;
				}

				candidates[count++] = index;
			}
		}

		if (count == 0)
		{
			int fallbackX = Math.Min(vertexX, width - 1);
			int fallbackZ = Math.Min(vertexZ, depth - 1);
			return fallbackZ * width + fallbackX;
		}

		int best = candidates[0];
		int bestVotes = 0;
		for (int candidateIndex = 0; candidateIndex < count; candidateIndex++)
		{
			int votes = 0;
			for (int otherIndex = 0; otherIndex < count; otherIndex++)
			{
				if (candidates[otherIndex] == candidates[candidateIndex])
				{
					votes++;
				}
			}

			if (votes > bestVotes)
			{
				bestVotes = votes;
				best = candidates[candidateIndex];
			}
		}

		return best;
	}

	private static void AssignPathing(ReconstructedTerrain terrain)
	{
		for (int index = 0; index < terrain.PathingCodes.Length; index++)
		{
			terrain.PathingCodes[index] = (byte)TerrainPathing.AutomaticPathingCode(terrain.WaterMask[index]);
		}
	}

	private static int CellIndexForWorld(GeneratedProp prop, int width, int depth, float quadSize)
	{
		int cellX = Math.Clamp((int)(prop.X / quadSize + width * 0.5f), 0, width - 1);
		int cellZ = Math.Clamp((int)(prop.Z / quadSize + depth * 0.5f), 0, depth - 1);
		return cellZ * width + cellX;
	}
}
