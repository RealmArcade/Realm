using System;
using System.Collections.Generic;
using Realm.Ecs.Components.Terrain;

namespace Realm.MapGeneration;

public static class MinimapTerrainReconstructor
{
	public const float CloseMatchSquaredDistance = 0.02f;

	private const int MinimumBasinCells = 4;
	private const float LiquidCandidateScoreWeight = 30f;
	private const float LiquidCandidateMaximumHueDistance = 45f;
	private const float BlueHueMinimum = 175f;
	private const float BlueHueMaximum = 320f;
	private const float RedHueMaximum = 65f;
	private const float RedHueMinimum = 325f;
	private const int MaximumDoodadQuads = 4;
	private const int DeepWaterDistance = 2;
	private const float ShallowWaterFloorDrop = 0.55f;
	private const float DeepWaterFloorDrop = 1.1f;
	private const float WaterSurfaceLift = 0.25f;

	public static ReconstructedTerrain Reconstruct(MinimapImage image, MapGenerationPalette palette, PropCatalog catalog, TerrainReconstructionOptions options)
	{
		int width = Math.Max(8, options.Width);
		int depth = Math.Max(8, options.Depth);
		int cellCount = width * depth;
		float landBase = options.BaseHeightTier * options.TierHeight;

		var grid = new MinimapFeatureGrid(image, width, depth);
		TerrainSwatch[] swatches = PaintSwatches(grid, palette, out int poorlyMatchedCells, out float worstMatchDistance);
		MinimapTerrainSegments segments = MinimapTerrainSegmenter.Build(grid, swatches, width, depth);
		Dictionary<int, int> swatchSteps = RankSwatches(grid, palette, swatches, options.MaximumHeightSteps);
		var stepByCell = new int[cellCount];
		for (int index = 0; index < cellCount; index++)
		{
			if (swatches[index].HasColour && swatchSteps.TryGetValue(swatches[index].Index, out int step))
			{
				stepByCell[index] = step;
			}
		}

		ClampMultiStepCliffs(stepByCell, width, depth);

		var cellHeights = new float[cellCount];
		for (int index = 0; index < cellCount; index++)
		{
			cellHeights[index] = landBase + stepByCell[index] * options.TierHeight;
		}

		var waterMask = new bool[cellCount];
		var waterProfiles = new byte[cellCount];
		var waterSurface = new float[cellCount];
		var waterModes = new byte[cellCount];
		FillBasins(
			grid,
			palette,
			swatches,
			stepByCell,
			width,
			depth,
			landBase,
			options.TierHeight,
			waterMask,
			waterProfiles,
			waterSurface,
			waterModes,
			cellHeights);

		var terrain = new ReconstructedTerrain
		{
			Width = width,
			Depth = depth,
			QuadSize = options.QuadSize,
			TierHeight = options.TierHeight,
			VertexHeights = BuildVertexHeights(cellHeights, width, depth),
			CellHeights = cellHeights,
			WaterSurfaceHeights = waterSurface,
			WaterModes = waterModes,
			SplatIndices = new int[(width + 1) * (depth + 1)],
			CliffSplatIndices = new int[(width + 1) * (depth + 1)],
			PathingCodes = new byte[cellCount],
			CellKinds = BuildCellKinds(swatches, waterMask),
			WaterMask = waterMask,
			ForestMask = new bool[cellCount],
			FeatureColours = BuildFeatureColours(grid),
			RegionColours = BuildRegionColours(grid, segments),
			SegmentLabels = segments.Labels,
			WaterProfileIndices = waterProfiles,
			MatchedCellCount = cellCount,
			PoorlyMatchedCellCount = poorlyMatchedCells,
			WorstMatchDistance = worstMatchDistance
		};

		AssignSplats(terrain, swatches);
		AssignPathing(terrain);

		if (options.PlaceProps)
		{
			PlaceDoodads(terrain, segments, swatches, catalog, options);
		}

		return terrain;
	}

	private const int ColourCacheBits = 5;
	private const int ColourCacheLevels = 1 << ColourCacheBits;
	private const int ColourCacheSize = 1 << (ColourCacheBits * 3);

	private static TerrainSwatch[] PaintSwatches(MinimapFeatureGrid grid, MapGenerationPalette palette, out int poorlyMatchedCells, out float worstMatchDistance)
	{
		var swatches = new TerrainSwatch[grid.Cells.Length];
		var cachedMatches = new TerrainSwatch[ColourCacheSize];
		var cachedDistances = new float[ColourCacheSize];
		var cachedKnown = new bool[ColourCacheSize];
		poorlyMatchedCells = 0;
		worstMatchDistance = 0f;
		for (int index = 0; index < grid.Cells.Length; index++)
		{
			MinimapCellFeatures cell = grid.Cells[index];
			int cacheSlot = QuantizeColour(cell.Red, cell.Green, cell.Blue);
			if (!cachedKnown[cacheSlot])
			{
				cachedKnown[cacheSlot] = true;
				if (palette.TryFindGroundMatch(cell.Red, cell.Green, cell.Blue, out TerrainSwatch cached, out float cachedDistance))
				{
					cachedMatches[cacheSlot] = cached;
					cachedDistances[cacheSlot] = cachedDistance;
				}
				else
				{
					cachedMatches[cacheSlot] = TerrainSwatch.Empty(0);
					cachedDistances[cacheSlot] = float.MaxValue;
				}
			}

			TerrainSwatch swatch = cachedMatches[cacheSlot];
			if (!swatch.HasColour)
			{
				swatches[index] = TerrainSwatch.Empty(0);
				poorlyMatchedCells++;
				continue;
			}

			swatches[index] = swatch;
			float distance = cachedDistances[cacheSlot];
			float squaredDistance = distance * distance * TerrainSwatch.SquaredDistanceScale;
			if (squaredDistance > worstMatchDistance)
			{
				worstMatchDistance = squaredDistance;
			}

			if (squaredDistance > CloseMatchSquaredDistance)
			{
				poorlyMatchedCells++;
			}
		}

		return swatches;
	}

	private static int QuantizeColour(float red, float green, float blue)
	{
		int quantizedRed = (int)(Math.Clamp(red, 0f, 1f) * (ColourCacheLevels - 1) + 0.5f);
		int quantizedGreen = (int)(Math.Clamp(green, 0f, 1f) * (ColourCacheLevels - 1) + 0.5f);
		int quantizedBlue = (int)(Math.Clamp(blue, 0f, 1f) * (ColourCacheLevels - 1) + 0.5f);
		return (quantizedRed << (ColourCacheBits * 2)) | (quantizedGreen << ColourCacheBits) | quantizedBlue;
	}

	private static Dictionary<int, int> RankSwatches(MinimapFeatureGrid grid, MapGenerationPalette palette, TerrainSwatch[] swatches, int maximumSteps)
	{
		var paintedAreas = new Dictionary<int, long>();
		var sumRed = new Dictionary<int, double>();
		var sumGreen = new Dictionary<int, double>();
		var sumBlue = new Dictionary<int, double>();
		var paintedSwatches = new Dictionary<int, TerrainSwatch>();
		for (int index = 0; index < swatches.Length; index++)
		{
			TerrainSwatch swatch = swatches[index];
			if (!swatch.HasColour)
			{
				continue;
			}

			int key = swatch.Index;
			MinimapCellFeatures cell = grid.Cells[index];
			paintedAreas.TryGetValue(key, out long area);
			paintedAreas[key] = area + 1;
			sumRed.TryGetValue(key, out double red);
			sumRed[key] = red + cell.Red;
			sumGreen.TryGetValue(key, out double green);
			sumGreen[key] = green + cell.Green;
			sumBlue.TryGetValue(key, out double blue);
			sumBlue[key] = blue + cell.Blue;
			paintedSwatches[key] = swatch;
		}

		var order = new List<int>(paintedAreas.Keys);
		var scores = new Dictionary<int, long>();
		for (int index = 0; index < order.Count; index++)
		{
			int key = order[index];
			long area = paintedAreas[key];
			float liquidity = LiquidCandidateConfidence(
				paintedSwatches[key],
				(float)(sumRed[key] / area),
				(float)(sumGreen[key] / area),
				(float)(sumBlue[key] / area),
				palette);
			scores[key] = area + (long)(area * liquidity * LiquidCandidateScoreWeight);
		}

		order.Sort((left, right) =>
		{
			int byScore = scores[right].CompareTo(scores[left]);
			if (byScore != 0)
			{
				return byScore;
			}

			int byArea = paintedAreas[right].CompareTo(paintedAreas[left]);
			return byArea != 0 ? byArea : left.CompareTo(right);
		});

		var steps = new Dictionary<int, int>();
		int maximum = Math.Max(0, maximumSteps);
		for (int rank = 0; rank < order.Count; rank++)
		{
			steps[order[rank]] = Math.Min(rank, maximum);
		}

		return steps;
	}

	private static float LiquidCandidateConfidence(TerrainSwatch texture, float red, float green, float blue, MapGenerationPalette palette)
	{
		LabColour target = LabColour.FromSrgb(red, green, blue);
		if (!IsLiquidHue(target.Hue))
		{
			return 0f;
		}

		if (!palette.TryFindLiquidMatch(red, green, blue, out TerrainSwatch liquid, out _))
		{
			return 0f;
		}

		LabColour liquidColour = LabColour.FromSrgb(liquid.Red, liquid.Green, liquid.Blue);
		if (!IsLiquidHue(liquidColour.Hue))
		{
			return 0f;
		}

		LabColour textureColour = LabColour.FromSrgb(texture.Red, texture.Green, texture.Blue);
		float liquidHueDistance = liquidColour.HueDistance(target);
		float textureHueDistance = textureColour.HueDistance(target);
		if (liquidHueDistance >= textureHueDistance || liquidHueDistance > LiquidCandidateMaximumHueDistance)
		{
			return 0f;
		}

		return (textureHueDistance - liquidHueDistance) / MathF.Max(textureHueDistance, 1f);
	}

	private static bool IsLiquidHue(float hueDegrees)
	{
		bool blue = hueDegrees >= BlueHueMinimum && hueDegrees <= BlueHueMaximum;
		bool red = hueDegrees >= RedHueMinimum || hueDegrees <= RedHueMaximum;
		return blue || red;
	}

	private static void ClampMultiStepCliffs(int[] steps, int width, int depth)
	{
		bool changed = true;
		while (changed)
		{
			changed = false;
			for (int z = 0; z < depth; z++)
			{
				for (int x = 0; x < width; x++)
				{
					int index = z * width + x;
					int lowest = steps[index];
					if (x > 0)
					{
						lowest = Math.Min(lowest, steps[index - 1]);
					}

					if (x + 1 < width)
					{
						lowest = Math.Min(lowest, steps[index + 1]);
					}

					if (z > 0)
					{
						lowest = Math.Min(lowest, steps[index - width]);
					}

					if (z + 1 < depth)
					{
						lowest = Math.Min(lowest, steps[index + width]);
					}

					if (steps[index] <= lowest + 1)
					{
						continue;
					}

					steps[index] = lowest + 1;
					changed = true;
				}
			}
		}
	}

	private static void FillBasins(
		MinimapFeatureGrid grid,
		MapGenerationPalette palette,
		TerrainSwatch[] swatches,
		int[] steps,
		int width,
		int depth,
		float landBase,
		float tierHeight,
		bool[] waterMask,
		byte[] waterProfiles,
		float[] waterSurface,
		byte[] waterModes,
		float[] cellHeights)
	{
		int cellCount = width * depth;
		var visited = new bool[cellCount];
		var queue = new Queue<int>();
		var shoreQueue = new Queue<int>();
		var cells = new List<int>();
		var distance = new int[cellCount];
		int step = 0;

		for (int start = 0; start < cellCount; start++)
		{
			if (visited[start])
			{
				continue;
			}

			step = steps[start];
			cells.Clear();
			queue.Clear();
			queue.Enqueue(start);
			visited[start] = true;
			bool enclosed = true;
			double sumRed = 0d;
			double sumGreen = 0d;
			double sumBlue = 0d;
			double swatchRed = 0d;
			double swatchGreen = 0d;
			double swatchBlue = 0d;

			while (queue.Count > 0)
			{
				int cell = queue.Dequeue();
				cells.Add(cell);
				MinimapCellFeatures feature = grid.Cells[cell];
				sumRed += feature.Red;
				sumGreen += feature.Green;
				sumBlue += feature.Blue;
				TerrainSwatch swatch = swatches[cell];
				swatchRed += swatch.Red;
				swatchGreen += swatch.Green;
				swatchBlue += swatch.Blue;
				int cellX = cell % width;
				int cellZ = cell / width;
				enclosed &= Extend(cellX - 1, cellZ);
				enclosed &= Extend(cellX + 1, cellZ);
				enclosed &= Extend(cellX, cellZ - 1);
				enclosed &= Extend(cellX, cellZ + 1);
			}

			if (!enclosed || cells.Count < MinimumBasinCells)
			{
				continue;
			}

			float meanRed = (float)(sumRed / cells.Count);
			float meanGreen = (float)(sumGreen / cells.Count);
			float meanBlue = (float)(sumBlue / cells.Count);
			if (!palette.TryFindLiquidMatch(meanRed, meanGreen, meanBlue, out TerrainSwatch liquid, out float liquidDistance))
			{
				continue;
			}

			LabColour target = LabColour.FromSrgb(meanRed, meanGreen, meanBlue);
			LabColour texture = LabColour.FromSrgb(
				(float)(swatchRed / cells.Count),
				(float)(swatchGreen / cells.Count),
				(float)(swatchBlue / cells.Count));
			if (liquidDistance >= texture.DeltaE2000(target))
			{
				continue;
			}

			Array.Fill(distance, int.MaxValue);
			shoreQueue.Clear();
			for (int cellIndex = 0; cellIndex < cells.Count; cellIndex++)
			{
				if (!TouchesOtherStep(cells[cellIndex], step))
				{
					continue;
				}

				distance[cells[cellIndex]] = 0;
				shoreQueue.Enqueue(cells[cellIndex]);
			}

			while (shoreQueue.Count > 0)
			{
				int cell = shoreQueue.Dequeue();
				int next = distance[cell] + 1;
				Spread(cell % width - 1, cell / width, next);
				Spread(cell % width + 1, cell / width, next);
				Spread(cell % width, cell / width - 1, next);
				Spread(cell % width, cell / width + 1, next);
			}

			float tier = landBase + step * tierHeight;
			byte profile = (byte)Math.Clamp(liquid.Index, 0, 255);
			for (int cellIndex = 0; cellIndex < cells.Count; cellIndex++)
			{
				int cell = cells[cellIndex];
				bool deep = distance[cell] > DeepWaterDistance;
				waterMask[cell] = true;
				waterProfiles[cell] = profile;
				waterSurface[cell] = tier + WaterSurfaceLift;
				waterModes[cell] = deep ? (byte)2 : (byte)1;
				cellHeights[cell] = tier - (deep ? DeepWaterFloorDrop : ShallowWaterFloorDrop);
			}
		}

		return;

		bool Extend(int x, int z)
		{
			if (x < 0 || x >= width || z < 0 || z >= depth)
			{
				return false;
			}

			int neighbour = z * width + x;
			if (steps[neighbour] < step)
			{
				return false;
			}

			if (steps[neighbour] != step || visited[neighbour])
			{
				return true;
			}

			visited[neighbour] = true;
			queue.Enqueue(neighbour);
			return true;
		}

		bool TouchesOtherStep(int cell, int step)
		{
			int x = cell % width;
			int z = cell / width;
			return IsOther(x - 1, z) || IsOther(x + 1, z) || IsOther(x, z - 1) || IsOther(x, z + 1);

			bool IsOther(int sampleX, int sampleZ)
			{
				if (sampleX < 0 || sampleX >= width || sampleZ < 0 || sampleZ >= depth)
				{
					return true;
				}

				return steps[sampleZ * width + sampleX] != step;
			}
		}

		void Spread(int x, int z, int next)
		{
			if (x < 0 || x >= width || z < 0 || z >= depth)
			{
				return;
			}

			int neighbour = z * width + x;
			if (steps[neighbour] != step || distance[neighbour] <= next)
			{
				return;
			}

			distance[neighbour] = next;
			shoreQueue.Enqueue(neighbour);
		}
	}

	private static TerrainSurfaceKind[] BuildCellKinds(TerrainSwatch[] swatches, bool[] waterMask)
	{
		var kinds = new TerrainSurfaceKind[swatches.Length];
		for (int index = 0; index < kinds.Length; index++)
		{
			kinds[index] = waterMask[index] ? TerrainSurfaceKind.Water : swatches[index].Kind;
		}

		return kinds;
	}

	private static float[] BuildRegionColours(MinimapFeatureGrid grid, MinimapTerrainSegments segments)
	{
		var colours = new float[grid.Cells.Length * 3];
		for (int index = 0; index < grid.Cells.Length; index++)
		{
			MinimapCellFeatures cell = segments.Cells[index];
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

	private static float[] BuildVertexHeights(float[] cellHeights, int width, int depth)
	{
		var vertices = new float[(width + 1) * (depth + 1)];
		for (int z = 0; z <= depth; z++)
		{
			for (int x = 0; x <= width; x++)
			{
				float highest = float.MinValue;
				for (int offsetZ = -1; offsetZ <= 0; offsetZ++)
				{
					int sampleZ = z + offsetZ;
					if (sampleZ < 0 || sampleZ >= depth)
					{
						continue;
					}

					for (int offsetX = -1; offsetX <= 0; offsetX++)
					{
						int sampleX = x + offsetX;
						if (sampleX < 0 || sampleX >= width)
						{
							continue;
						}

						highest = MathF.Max(highest, cellHeights[sampleZ * width + sampleX]);
					}
				}

				vertices[z * (width + 1) + x] = highest == float.MinValue ? 0f : highest;
			}
		}

		return vertices;
	}

	private static void AssignSplats(ReconstructedTerrain terrain, TerrainSwatch[] swatches)
	{
		int width = terrain.Width;
		int depth = terrain.Depth;
		for (int z = 0; z <= depth; z++)
		{
			for (int x = 0; x <= width; x++)
			{
				int cell = DominantCellAtVertex(swatches, width, depth, x, z);
				int swatch = swatches[cell].Index;
				int node = z * (width + 1) + x;
				terrain.SplatIndices[node] = swatch;
				terrain.CliffSplatIndices[node] = swatch;
			}
		}
	}

	private static int DominantCellAtVertex(TerrainSwatch[] swatches, int width, int depth, int vertexX, int vertexZ)
	{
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

				candidates[count++] = z * width + x;
			}
		}

		if (count == 0)
		{
			return Math.Min(vertexZ, depth - 1) * width + Math.Min(vertexX, width - 1);
		}

		int best = candidates[0];
		int bestVotes = 0;
		for (int candidateIndex = 0; candidateIndex < count; candidateIndex++)
		{
			int votes = 0;
			for (int otherIndex = 0; otherIndex < count; otherIndex++)
			{
				if (swatches[candidates[otherIndex]].Index == swatches[candidates[candidateIndex]].Index)
				{
					votes++;
				}
			}

			if (votes <= bestVotes)
			{
				continue;
			}

			bestVotes = votes;
			best = candidates[candidateIndex];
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

	private static void PlaceDoodads(ReconstructedTerrain terrain, MinimapTerrainSegments segments, TerrainSwatch[] swatches, PropCatalog catalog, TerrainReconstructionOptions options)
	{
		if (catalog.IsEmpty)
		{
			return;
		}

		var roofColours = new LabColour?[catalog.Entries.Count];
		var roofSampled = new bool[catalog.Entries.Count];
		int width = terrain.Width;
		int depth = terrain.Depth;
		for (int label = 1; label <= segments.SegmentCount; label++)
		{
			List<int> cells = segments.SegmentCells[label - 1];
			if (cells.Count == 0 || cells.Count > MaximumDoodadQuads)
			{
				continue;
			}

			int first = cells[0];
			if (terrain.WaterMask[first])
			{
				continue;
			}

			MinimapCellFeatures feature = segments.Cells[first];
			LabColour target = LabColour.FromSrgb(feature.Red, feature.Green, feature.Blue);
			TerrainSwatch texture = swatches[first];
			float textureHue = target.HueDistance(LabColour.FromSrgb(texture.Red, texture.Green, texture.Blue));

			int bestEntry = -1;
			float bestHue = float.MaxValue;
			for (int entryIndex = 0; entryIndex < catalog.Entries.Count; entryIndex++)
			{
				PropCatalogEntry entry = catalog.Entries[entryIndex];
				if (string.IsNullOrWhiteSpace(entry.TemplateId))
				{
					continue;
				}

				if (!roofSampled[entryIndex])
				{
					roofSampled[entryIndex] = true;
					roofColours[entryIndex] = PropRoofColours.TryGet(entry, out LabColour roof) ? roof : null;
				}

				LabColour? sampled = roofColours[entryIndex];
				if (!sampled.HasValue)
				{
					continue;
				}

				float hue = target.HueDistance(sampled.Value);
				if (hue >= bestHue)
				{
					continue;
				}

				bestHue = hue;
				bestEntry = entryIndex;
			}

			if (bestEntry < 0 || bestHue >= textureHue)
			{
				continue;
			}

			float sumX = 0f;
			float sumZ = 0f;
			for (int cellIndex = 0; cellIndex < cells.Count; cellIndex++)
			{
				sumX += cells[cellIndex] % width + 0.5f;
				sumZ += cells[cellIndex] / width + 0.5f;
			}

			float cellX = sumX / cells.Count;
			float cellZ = sumZ / cells.Count;
			int centreCell = Math.Clamp((int)cellZ, 0, depth - 1) * width + Math.Clamp((int)cellX, 0, width - 1);
			float worldX = (cellX / width - 0.5f) * width * terrain.QuadSize;
			float worldZ = (cellZ / depth - 0.5f) * depth * terrain.QuadSize;
			float rotation = DeterministicHash.Jitter(label, (int)cellX, options.Seed, 7) * 360f;
			PropCatalogEntry chosen = catalog.Entries[bestEntry];
			terrain.Props.Add(new GeneratedProp(chosen.TemplateId, chosen.Category, worldX, terrain.CellHeights[centreCell], worldZ, rotation, chosen.Scale));
		}
	}
}
