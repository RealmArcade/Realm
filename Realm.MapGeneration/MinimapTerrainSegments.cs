using System;
using System.Collections.Generic;

namespace Realm.MapGeneration;

public class MinimapTerrainSegments
{
	public int Width { get; }

	public int Depth { get; }

	public int SegmentCount { get; }

	public int[] Labels { get; }

	public int[] SwatchIndices { get; }

	public TerrainSurfaceKind[] Kinds { get; }

	public List<List<int>> SegmentCells { get; }

	public MinimapCellFeatures[] Cells { get; }

	public MinimapTerrainSegments(
		int width,
		int depth,
		int segmentCount,
		int[] labels,
		int[] swatchIndices,
		TerrainSurfaceKind[] kinds,
		List<List<int>> segmentCells,
		MinimapCellFeatures[] cells)
	{
		Width = width;
		Depth = depth;
		SegmentCount = segmentCount;
		Labels = labels;
		SwatchIndices = swatchIndices;
		Kinds = kinds;
		SegmentCells = segmentCells;
		Cells = cells;
	}
}

public static class MinimapTerrainSegmenter
{
	public static MinimapTerrainSegments Build(MinimapFeatureGrid grid, TerrainSwatch[] swatches, int width, int depth)
	{
		int cellCount = width * depth;
		var labels = new int[cellCount];
		var segmentCells = new List<List<int>>();
		var queue = new Queue<int>();

		for (int start = 0; start < cellCount; start++)
		{
			if (labels[start] != 0)
			{
				continue;
			}

			int label = segmentCells.Count + 1;
			int swatch = swatches[start].Index;
			var segment = new List<int>();
			labels[start] = label;
			queue.Enqueue(start);
			while (queue.Count > 0)
			{
				int cell = queue.Dequeue();
				segment.Add(cell);
				int cellX = cell % width;
				int cellZ = cell / width;
				Visit(cellX - 1, cellZ, swatch, label);
				Visit(cellX + 1, cellZ, swatch, label);
				Visit(cellX, cellZ - 1, swatch, label);
				Visit(cellX, cellZ + 1, swatch, label);
			}

			segmentCells.Add(segment);
		}

		int segmentCount = segmentCells.Count;
		var swatchIndices = new int[segmentCount + 1];
		var kinds = new TerrainSurfaceKind[segmentCount + 1];
		for (int label = 1; label <= segmentCount; label++)
		{
			int first = segmentCells[label - 1][0];
			swatchIndices[label] = swatches[first].Index;
			kinds[label] = swatches[first].Kind;
		}

		MinimapCellFeatures[] cells = BuildSegmentColours(grid, labels, segmentCount);
		return new MinimapTerrainSegments(width, depth, segmentCount, labels, swatchIndices, kinds, segmentCells, cells);

		void Visit(int x, int z, int swatchIndex, int label)
		{
			if (x < 0 || x >= width || z < 0 || z >= depth)
			{
				return;
			}

			int index = z * width + x;
			if (labels[index] != 0 || swatches[index].Index != swatchIndex)
			{
				return;
			}

			labels[index] = label;
			queue.Enqueue(index);
		}
	}

	private static MinimapCellFeatures[] BuildSegmentColours(MinimapFeatureGrid grid, int[] labels, int segmentCount)
	{
		var cells = new MinimapCellFeatures[labels.Length];
		var sumRed = new double[segmentCount + 1];
		var sumGreen = new double[segmentCount + 1];
		var sumBlue = new double[segmentCount + 1];
		var counts = new int[segmentCount + 1];
		for (int index = 0; index < labels.Length; index++)
		{
			int label = labels[index];
			if (label <= 0)
			{
				continue;
			}

			MinimapCellFeatures cell = grid.Cells[index];
			sumRed[label] += cell.Red;
			sumGreen[label] += cell.Green;
			sumBlue[label] += cell.Blue;
			counts[label]++;
		}

		var segmentColours = new MinimapCellFeatures[segmentCount + 1];
		for (int label = 1; label <= segmentCount; label++)
		{
			int count = counts[label];
			if (count == 0)
			{
				continue;
			}

			segmentColours[label] = MinimapCellFeatures.FromColour(
				(float)(sumRed[label] / count),
				(float)(sumGreen[label] / count),
				(float)(sumBlue[label] / count),
				0f,
				0f);
		}

		for (int index = 0; index < labels.Length; index++)
		{
			int label = labels[index];
			if (label > 0 && counts[label] > 0)
			{
				cells[index] = segmentColours[label];
			}
		}

		return cells;
	}
}
