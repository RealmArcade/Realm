using System;
using System.Collections.Generic;

namespace Realm.MapGeneration;

public static partial class TerrainTutorialPlanner
{
	[Flags]
	private enum ClipboardLayerMask
	{
		None = 0,
		Heights = 1,
		Textures = 2,
		Water = 4,
		Pathing = 8,
		Entities = 16,
		Structure = Heights | Textures,
		AllTerrain = Heights | Textures | Water | Pathing
	}

	private readonly record struct ClipboardCellSample(
		float NorthWestHeight,
		float NorthEastHeight,
		float SouthEastHeight,
		float SouthWestHeight,
		int NorthWestGround,
		int NorthEastGround,
		int SouthEastGround,
		int SouthWestGround,
		int NorthWestCliff,
		int NorthEastCliff,
		int SouthEastCliff,
		int SouthWestCliff,
		byte WaterMode,
		byte WaterProfile,
		float WaterField,
		byte PathingCode);

	private readonly record struct ClipboardPasteCandidate(
		int SourceMinX,
		int SourceMinZ,
		int SourceWidth,
		int SourceDepth,
		int DestinationMinX,
		int DestinationMinZ,
		int RotationSteps,
		string Reflection,
		ClipboardLayerMask Mask,
		int FixedValues,
		double DirectActionEstimate);

	private static readonly (int RotationSteps, string Reflection)[] ClipboardTransforms =
	{
		(0, "None"),
		(0, "Horizontal"),
		(1, "None"),
		(1, "Horizontal"),
		(2, "None"),
		(2, "Horizontal"),
		(3, "None"),
		(3, "Horizontal")
	};

	private class ClipboardMismatchPrefix
	{
		public int Width;
		public int Depth;
		public int[] Height = Array.Empty<int>();
		public int[] Texture = Array.Empty<int>();
		public int[] Water = Array.Empty<int>();
		public int[] Pathing = Array.Empty<int>();
	}

	private static void SearchAndApplyClipboardCompositeTools(BuildContext context)
	{
		if (context.AllowSelectArea && context.AllowPasteArea)
		{
			SearchAndApplyClipboardRegionStamps(context);
		}

		if (context.AllowPlaceProp && context.AllowSelectArea && context.AllowPasteArea)
		{
			SearchAndApplyClipboardPropClusters(context);
		}
	}

	private static void SearchAndApplyClipboardRegionStamps(BuildContext context)
	{
		ClipboardLayerMask[] masks =
		{
			ClipboardLayerMask.Structure,
			ClipboardLayerMask.AllTerrain,
			ClipboardLayerMask.Heights,
			ClipboardLayerMask.Textures,
			ClipboardLayerMask.Water | ClipboardLayerMask.Pathing
		};
		for (int iteration = 0; iteration < 4; iteration++)
		{
			ClipboardMismatchPrefix mismatchPrefix = BuildClipboardMismatchPrefix(context);
			ClipboardPasteCandidate? bestCandidate = null;
			double bestBenefit = 0.0;
			for (int maskIndex = 0; maskIndex < masks.Length; maskIndex++)
			{
				ClipboardLayerMask mask = masks[maskIndex];
				ClipboardPasteCandidate? candidate = FindBestClipboardPasteCandidate(context, mask, mismatchPrefix);
				if (candidate == null)
				{
					continue;
				}

				double benefit = candidate.Value.DirectActionEstimate - 4.0;
				if (benefit <= bestBenefit)
				{
					continue;
				}

				bestBenefit = benefit;
				bestCandidate = candidate;
			}

			if (bestCandidate == null)
			{
				break;
			}

			ApplyClipboardRegionStamp(context, bestCandidate.Value);
		}
	}

	private static ClipboardPasteCandidate? FindBestClipboardPasteCandidate(BuildContext context, ClipboardLayerMask mask, ClipboardMismatchPrefix mismatchPrefix)
	{
		int width = context.Width;
		int depth = context.Depth;
		int[] sizes = { 2, 4, 6, 8 };
		ClipboardPasteCandidate? bestCandidate = null;
		double bestBenefit = 0.0;
		for (int transformIndex = 0; transformIndex < ClipboardTransforms.Length; transformIndex++)
		{
			(int rotationSteps, string reflection) = ClipboardTransforms[transformIndex];
			for (int sizeIndex = 0; sizeIndex < sizes.Length; sizeIndex++)
			{
				int size = sizes[sizeIndex];
				if (size > width || size > depth)
				{
					continue;
				}

				int centerX = size / 2;
				int centerZ = size / 2;
				var sourceBuckets = new Dictionary<ulong, List<(int SourceX, int SourceZ)>>();
				for (int sourceZ = 0; sourceZ <= depth - size; sourceZ++)
				{
					for (int sourceX = 0; sourceX <= width - size; sourceX++)
					{
						if (!IsClipboardSourceClean(context, sourceX, sourceZ, size, size, mask, mismatchPrefix))
						{
							continue;
						}

						ClipboardCellSample centerSample = ReadTransformedClipboardCell(
							context.CurrentHeights,
							context.CurrentGround,
							context.CurrentCliff,
							context.CurrentWaterModes,
							context.CurrentWaterProfiles,
							context.CurrentWaterFields,
							context.CurrentPathing,
							width,
							depth,
							context.Stride,
							sourceX,
							sourceZ,
							size,
							size,
							size,
							size,
							centerX,
							centerZ,
							rotationSteps,
							reflection);
						ulong hash = HashClipboardSample(centerSample, mask);
						if (!sourceBuckets.TryGetValue(hash, out List<(int SourceX, int SourceZ)>? bucket))
						{
							bucket = new List<(int SourceX, int SourceZ)>();
							sourceBuckets[hash] = bucket;
						}

						if (bucket.Count < 16)
						{
							bucket.Add((sourceX, sourceZ));
						}
					}
				}

				if (sourceBuckets.Count == 0)
				{
					continue;
				}

				for (int destinationZ = 0; destinationZ <= depth - size; destinationZ++)
				{
					for (int destinationX = 0; destinationX <= width - size; destinationX++)
					{
						if (!HasClipboardDestinationMismatch(context, destinationX, destinationZ, size, size, mask, mismatchPrefix))
						{
							continue;
						}

						ClipboardCellSample targetCenter = ReadTargetClipboardCell(context, destinationX + centerX, destinationZ + centerZ);
						ulong targetHash = HashClipboardSample(targetCenter, mask);
						if (!sourceBuckets.TryGetValue(targetHash, out List<(int SourceX, int SourceZ)>? sources))
						{
							continue;
						}

						for (int sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
						{
							(int sourceX, int sourceZ) = sources[sourceIndex];
							if (!TryEvaluateClipboardPaste(
								    context,
								    sourceX,
								    sourceZ,
								    size,
								    size,
								    destinationX,
								    destinationZ,
								    rotationSteps,
								    reflection,
								    mask,
								    context.CurrentHeights,
								    context.CurrentGround,
								    context.CurrentCliff,
								    context.CurrentWaterModes,
								    context.CurrentWaterProfiles,
								    context.CurrentWaterFields,
								    context.CurrentPathing,
								    out int fixedValues,
								    out double directActionEstimate))
							{
								continue;
							}

							double benefit = directActionEstimate - 4.0;
							if (benefit <= bestBenefit)
							{
								continue;
							}

							ClipboardPasteCandidate candidate = new ClipboardPasteCandidate(
								sourceX,
								sourceZ,
								size,
								size,
								destinationX,
								destinationZ,
								rotationSteps,
								reflection,
								mask,
								fixedValues,
								directActionEstimate);
							if (rotationSteps == 0 && string.Equals(reflection, "None", StringComparison.Ordinal))
							{
								candidate = ExpandClipboardCandidate(context, candidate);
								benefit = candidate.DirectActionEstimate - 4.0;
								if (benefit <= bestBenefit)
								{
									continue;
								}
							}

							bestBenefit = benefit;
							bestCandidate = candidate;
						}
					}
				}
			}
		}

		return bestCandidate;
	}

	private static ClipboardCellSample ReadTargetClipboardCell(BuildContext context, int cellX, int cellZ)
	{
		int stride = context.Stride;
		int vertex = cellZ * stride + cellX;
		int cellIndex = cellZ * context.Width + cellX;
		return new ClipboardCellSample(
			context.TargetHeights[vertex],
			context.TargetHeights[vertex + 1],
			context.TargetHeights[vertex + stride + 1],
			context.TargetHeights[vertex + stride],
			context.TargetGround[vertex],
			context.TargetGround[vertex + 1],
			context.TargetGround[vertex + stride + 1],
			context.TargetGround[vertex + stride],
			context.TargetCliff[vertex],
			context.TargetCliff[vertex + 1],
			context.TargetCliff[vertex + stride + 1],
			context.TargetCliff[vertex + stride],
			context.TargetWaterModes[cellIndex],
			context.TargetWaterProfiles[cellIndex],
			context.TargetWaterFields[cellIndex],
			context.TargetPathing[cellIndex]);
	}

	private static ulong HashClipboardSample(ClipboardCellSample sample, ClipboardLayerMask mask)
	{
		ulong hash = 14695981039346656037UL;
		MixClipboardSample(ref hash, sample, mask);
		return hash;
	}

	private static ClipboardMismatchPrefix BuildClipboardMismatchPrefix(BuildContext context)
	{
		int width = context.Width;
		int depth = context.Depth;
		int vertexColumns = width + 1;
		int vertexRows = depth + 1;
		var heightFlags = new bool[vertexColumns * vertexRows];
		var textureFlags = new bool[vertexColumns * vertexRows];
		for (int vertexZ = 0; vertexZ <= depth; vertexZ++)
		{
			int row = vertexZ * context.Stride;
			int flagRow = vertexZ * vertexColumns;
			for (int vertexX = 0; vertexX <= width; vertexX++)
			{
				int vertex = row + vertexX;
				if (MathF.Abs(context.CurrentHeights[vertex] - context.TargetHeights[vertex]) > 0.01f)
				{
					heightFlags[flagRow + vertexX] = true;
				}

				if (context.CurrentGround[vertex] != context.TargetGround[vertex]
				    || context.CurrentCliff[vertex] != context.TargetCliff[vertex])
				{
					textureFlags[flagRow + vertexX] = true;
				}
			}
		}

		var waterFlags = new bool[width * depth];
		var pathingFlags = new bool[width * depth];
		for (int cellZ = 0; cellZ < depth; cellZ++)
		{
			int cellRow = cellZ * width;
			for (int cellX = 0; cellX < width; cellX++)
			{
				int cell = cellRow + cellX;
				if (context.CurrentWaterModes[cell] != context.TargetWaterModes[cell]
				    || context.CurrentWaterProfiles[cell] != context.TargetWaterProfiles[cell]
				    || MathF.Abs(context.CurrentWaterFields[cell] - context.TargetWaterFields[cell]) > 0.01f)
				{
					waterFlags[cell] = true;
				}

				if (context.CurrentPathing[cell] != context.TargetPathing[cell])
				{
					pathingFlags[cell] = true;
				}
			}
		}

		return new ClipboardMismatchPrefix
		{
			Width = width,
			Depth = depth,
			Height = BuildClipboardFlagPrefix(heightFlags, vertexColumns, vertexRows),
			Texture = BuildClipboardFlagPrefix(textureFlags, vertexColumns, vertexRows),
			Water = BuildClipboardFlagPrefix(waterFlags, width, depth),
			Pathing = BuildClipboardFlagPrefix(pathingFlags, width, depth)
		};
	}

	private static int[] BuildClipboardFlagPrefix(bool[] flags, int columns, int rows)
	{
		int prefixColumns = columns + 1;
		var prefix = new int[(rows + 1) * prefixColumns];
		for (int row = 0; row < rows; row++)
		{
			int running = 0;
			int flagRow = row * columns;
			int prefixRow = (row + 1) * prefixColumns;
			int previousPrefixRow = row * prefixColumns;
			for (int column = 0; column < columns; column++)
			{
				if (flags[flagRow + column])
				{
					running++;
				}

				prefix[prefixRow + column + 1] = prefix[previousPrefixRow + column + 1] + running;
			}
		}

		return prefix;
	}

	private static int QueryClipboardFlagPrefix(int[] prefix, int columns, int minimumX, int minimumZ, int maximumXExclusive, int maximumZExclusive)
	{
		int prefixStride = columns + 1;
		return prefix[maximumZExclusive * prefixStride + maximumXExclusive]
		       - prefix[minimumZ * prefixStride + maximumXExclusive]
		       - prefix[maximumZExclusive * prefixStride + minimumX]
		       + prefix[minimumZ * prefixStride + minimumX];
	}

	private static bool IsClipboardSourceClean(BuildContext context, int sourceX, int sourceZ, int sourceWidth, int sourceDepth, ClipboardLayerMask mask, ClipboardMismatchPrefix mismatchPrefix)
	{
		if ((mask & ClipboardLayerMask.Heights) != 0
		    && QueryClipboardFlagPrefix(mismatchPrefix.Height, mismatchPrefix.Width + 1, sourceX, sourceZ, sourceX + sourceWidth + 1, sourceZ + sourceDepth + 1) > 0)
		{
			return false;
		}

		if ((mask & ClipboardLayerMask.Textures) != 0
		    && QueryClipboardFlagPrefix(mismatchPrefix.Texture, mismatchPrefix.Width + 1, sourceX, sourceZ, sourceX + sourceWidth + 1, sourceZ + sourceDepth + 1) > 0)
		{
			return false;
		}

		if ((mask & ClipboardLayerMask.Water) != 0
		    && QueryClipboardFlagPrefix(mismatchPrefix.Water, mismatchPrefix.Width, sourceX, sourceZ, sourceX + sourceWidth, sourceZ + sourceDepth) > 0)
		{
			return false;
		}

		if ((mask & ClipboardLayerMask.Pathing) != 0
		    && QueryClipboardFlagPrefix(mismatchPrefix.Pathing, mismatchPrefix.Width, sourceX, sourceZ, sourceX + sourceWidth, sourceZ + sourceDepth) > 0)
		{
			return false;
		}

		return true;
	}

	private static bool HasClipboardDestinationMismatch(BuildContext context, int destinationX, int destinationZ, int destinationWidth, int destinationDepth, ClipboardLayerMask mask, ClipboardMismatchPrefix mismatchPrefix)
	{
		if ((mask & ClipboardLayerMask.Heights) != 0
		    && QueryClipboardFlagPrefix(mismatchPrefix.Height, mismatchPrefix.Width + 1, destinationX, destinationZ, destinationX + destinationWidth + 1, destinationZ + destinationDepth + 1) > 0)
		{
			return true;
		}

		if ((mask & ClipboardLayerMask.Textures) != 0
		    && QueryClipboardFlagPrefix(mismatchPrefix.Texture, mismatchPrefix.Width + 1, destinationX, destinationZ, destinationX + destinationWidth + 1, destinationZ + destinationDepth + 1) > 0)
		{
			return true;
		}

		if ((mask & ClipboardLayerMask.Water) != 0
		    && QueryClipboardFlagPrefix(mismatchPrefix.Water, mismatchPrefix.Width, destinationX, destinationZ, destinationX + destinationWidth, destinationZ + destinationDepth) > 0)
		{
			return true;
		}

		if ((mask & ClipboardLayerMask.Pathing) != 0
		    && QueryClipboardFlagPrefix(mismatchPrefix.Pathing, mismatchPrefix.Width, destinationX, destinationZ, destinationX + destinationWidth, destinationZ + destinationDepth) > 0)
		{
			return true;
		}

		return false;
	}

	private static ClipboardPasteCandidate ExpandClipboardCandidate(BuildContext context, ClipboardPasteCandidate candidate)
	{
		ClipboardPasteCandidate current = candidate;
		int maxSize = 16;
		bool expanded = true;
		while (expanded)
		{
			expanded = false;
			int[] directions = { 0, 1, 2, 3 };
			for (int directionIndex = 0; directionIndex < directions.Length; directionIndex++)
			{
				int direction = directions[directionIndex];
				int sourceX = current.SourceMinX;
				int sourceZ = current.SourceMinZ;
				int sourceWidth = current.SourceWidth;
				int sourceDepth = current.SourceDepth;
				int destinationX = current.DestinationMinX;
				int destinationZ = current.DestinationMinZ;
				if (direction == 0)
				{
					if (sourceWidth >= maxSize || sourceX <= 0 || destinationX <= 0)
					{
						continue;
					}

					sourceX--;
					destinationX--;
					sourceWidth++;
				}
				else if (direction == 1)
				{
					if (sourceWidth >= maxSize)
					{
						continue;
					}

					sourceWidth++;
				}
				else if (direction == 2)
				{
					if (sourceDepth >= maxSize)
					{
						continue;
					}

					sourceDepth++;
				}
				else
				{
					if (sourceDepth >= maxSize || sourceZ <= 0 || destinationZ <= 0)
					{
						continue;
					}

					sourceZ--;
					destinationZ--;
					sourceDepth++;
				}

				if (sourceX < 0 || sourceZ < 0 || sourceX + sourceWidth > context.Width || sourceZ + sourceDepth > context.Depth)
				{
					continue;
				}

				if (destinationX < 0 || destinationZ < 0 || destinationX + sourceWidth > context.Width || destinationZ + sourceDepth > context.Depth)
				{
					continue;
				}

				if (!IsClipboardSourceClean(context, sourceX, sourceZ, sourceWidth, sourceDepth, current.Mask))
				{
					continue;
				}

				if (!TryEvaluateClipboardPaste(
					    context,
					    sourceX,
					    sourceZ,
					    sourceWidth,
					    sourceDepth,
					    destinationX,
					    destinationZ,
					    0,
					    "None",
					    current.Mask,
					    context.CurrentHeights,
					    context.CurrentGround,
					    context.CurrentCliff,
					    context.CurrentWaterModes,
					    context.CurrentWaterProfiles,
					    context.CurrentWaterFields,
					    context.CurrentPathing,
					    out int fixedValues,
					    out double directActionEstimate))
				{
					continue;
				}

				current = new ClipboardPasteCandidate(
					sourceX,
					sourceZ,
					sourceWidth,
					sourceDepth,
					destinationX,
					destinationZ,
					0,
					"None",
					current.Mask,
					fixedValues,
					directActionEstimate);
				expanded = true;
				break;
			}
		}

		return current;
	}

	private static bool IsClipboardSourceClean(BuildContext context, int sourceX, int sourceZ, int sourceWidth, int sourceDepth, ClipboardLayerMask mask)
	{
		int stride = context.Stride;
		if ((mask & ClipboardLayerMask.Heights) != 0)
		{
			for (int localZ = 0; localZ <= sourceDepth; localZ++)
			{
				int vertexRow = (sourceZ + localZ) * stride + sourceX;
				int targetRow = (sourceZ + localZ) * stride + sourceX;
				for (int localX = 0; localX <= sourceWidth; localX++)
				{
					if (MathF.Abs(context.CurrentHeights[vertexRow + localX] - context.TargetHeights[targetRow + localX]) > 0.01f)
					{
						return false;
					}
				}
			}
		}

		if ((mask & ClipboardLayerMask.Textures) != 0)
		{
			for (int localZ = 0; localZ <= sourceDepth; localZ++)
			{
				int vertexRow = (sourceZ + localZ) * stride + sourceX;
				for (int localX = 0; localX <= sourceWidth; localX++)
				{
					int vertex = vertexRow + localX;
					if (context.CurrentGround[vertex] != context.TargetGround[vertex]
					    || context.CurrentCliff[vertex] != context.TargetCliff[vertex])
					{
						return false;
					}
				}
			}
		}

		if ((mask & (ClipboardLayerMask.Water | ClipboardLayerMask.Pathing)) != 0)
		{
			int width = context.Width;
			for (int localZ = 0; localZ < sourceDepth; localZ++)
			{
				int cellRow = (sourceZ + localZ) * width + sourceX;
				for (int localX = 0; localX < sourceWidth; localX++)
				{
					int cell = cellRow + localX;
					if ((mask & ClipboardLayerMask.Water) != 0
					    && (context.CurrentWaterModes[cell] != context.TargetWaterModes[cell]
					        || context.CurrentWaterProfiles[cell] != context.TargetWaterProfiles[cell]
					        || MathF.Abs(context.CurrentWaterFields[cell] - context.TargetWaterFields[cell]) > 0.01f))
					{
						return false;
					}

					if ((mask & ClipboardLayerMask.Pathing) != 0 && context.CurrentPathing[cell] != context.TargetPathing[cell])
					{
						return false;
					}
				}
			}
		}

		return true;
	}

	private static bool HasClipboardDestinationMismatch(BuildContext context, int destinationX, int destinationZ, int destinationWidth, int destinationDepth, ClipboardLayerMask mask)
	{
		int stride = context.Stride;
		if ((mask & ClipboardLayerMask.Heights) != 0)
		{
			for (int localZ = 0; localZ <= destinationDepth; localZ++)
			{
				int vertexRow = (destinationZ + localZ) * stride + destinationX;
				for (int localX = 0; localX <= destinationWidth; localX++)
				{
					int vertex = vertexRow + localX;
					if (MathF.Abs(context.CurrentHeights[vertex] - context.TargetHeights[vertex]) > 0.01f)
					{
						return true;
					}
				}
			}
		}

		if ((mask & ClipboardLayerMask.Textures) != 0)
		{
			for (int localZ = 0; localZ <= destinationDepth; localZ++)
			{
				int vertexRow = (destinationZ + localZ) * stride + destinationX;
				for (int localX = 0; localX <= destinationWidth; localX++)
				{
					int vertex = vertexRow + localX;
					if (context.CurrentGround[vertex] != context.TargetGround[vertex]
					    || context.CurrentCliff[vertex] != context.TargetCliff[vertex])
					{
						return true;
					}
				}
			}
		}

		if ((mask & (ClipboardLayerMask.Water | ClipboardLayerMask.Pathing)) != 0)
		{
			int width = context.Width;
			for (int localZ = 0; localZ < destinationDepth; localZ++)
			{
				int cellRow = (destinationZ + localZ) * width + destinationX;
				for (int localX = 0; localX < destinationWidth; localX++)
				{
					int cell = cellRow + localX;
					if ((mask & ClipboardLayerMask.Water) != 0
					    && (context.CurrentWaterModes[cell] != context.TargetWaterModes[cell]
					        || MathF.Abs(context.CurrentWaterFields[cell] - context.TargetWaterFields[cell]) > 0.01f))
					{
						return true;
					}

					if ((mask & ClipboardLayerMask.Pathing) != 0 && context.CurrentPathing[cell] != context.TargetPathing[cell])
					{
						return true;
					}
				}
			}
		}

		return false;
	}

	private static ClipboardCellSample ReadTransformedClipboardCell(
		float[] heights,
		int[] ground,
		int[] cliff,
		byte[] waterModes,
		byte[] waterProfiles,
		float[] waterFields,
		byte[] pathing,
		int mapWidth,
		int mapDepth,
		int stride,
		int sourceMinX,
		int sourceMinZ,
		int sourceWidth,
		int sourceDepth,
		int destinationWidth,
		int destinationDepth,
		int localX,
		int localZ,
		int rotationSteps,
		string reflection)
	{
		int pasteX;
		int pasteZ;
		if (rotationSteps == 0)
		{
			pasteX = localX;
			pasteZ = localZ;
		}
		else if (rotationSteps == 1)
		{
			pasteX = localZ;
			pasteZ = sourceDepth - 1 - localX;
		}
		else if (rotationSteps == 2)
		{
			pasteX = sourceWidth - 1 - localX;
			pasteZ = sourceDepth - 1 - localZ;
		}
		else
		{
			pasteX = sourceWidth - 1 - localZ;
			pasteZ = localX;
		}

		int sourceX = string.Equals(reflection, "Horizontal", StringComparison.Ordinal) ? sourceWidth - 1 - pasteX : pasteX;
		int sourceZ = string.Equals(reflection, "Vertical", StringComparison.Ordinal) ? sourceDepth - 1 - pasteZ : pasteZ;
		int globalX = sourceMinX + sourceX;
		int globalZ = sourceMinZ + sourceZ;
		int vertex = globalZ * stride + globalX;
		int cellIndex = globalZ * mapWidth + globalX;
		float northWest = heights[vertex];
		float northEast = heights[vertex + 1];
		float southEast = heights[vertex + stride + 1];
		float southWest = heights[vertex + stride];
		int groundNorthWest = ground[vertex];
		int groundNorthEast = ground[vertex + 1];
		int groundSouthEast = ground[vertex + stride + 1];
		int groundSouthWest = ground[vertex + stride];
		int cliffNorthWest = cliff[vertex];
		int cliffNorthEast = cliff[vertex + 1];
		int cliffSouthEast = cliff[vertex + stride + 1];
		int cliffSouthWest = cliff[vertex + stride];

		if (string.Equals(reflection, "Horizontal", StringComparison.Ordinal))
		{
			(northWest, northEast, southEast, southWest) = (northEast, northWest, southWest, southEast);
			(groundNorthWest, groundNorthEast, groundSouthEast, groundSouthWest) = (groundNorthEast, groundNorthWest, groundSouthWest, groundSouthEast);
			(cliffNorthWest, cliffNorthEast, cliffSouthEast, cliffSouthWest) = (cliffNorthEast, cliffNorthWest, cliffSouthWest, cliffSouthEast);
		}
		else if (string.Equals(reflection, "Vertical", StringComparison.Ordinal))
		{
			(northWest, northEast, southEast, southWest) = (southWest, southEast, northEast, northWest);
			(groundNorthWest, groundNorthEast, groundSouthEast, groundSouthWest) = (groundSouthWest, groundSouthEast, groundNorthEast, groundNorthWest);
			(cliffNorthWest, cliffNorthEast, cliffSouthEast, cliffSouthWest) = (cliffSouthWest, cliffSouthEast, cliffNorthEast, cliffNorthWest);
		}

		if (rotationSteps == 1)
		{
			(northWest, northEast, southEast, southWest) = (southWest, northWest, northEast, southEast);
			(groundNorthWest, groundNorthEast, groundSouthEast, groundSouthWest) = (groundSouthWest, groundNorthWest, groundNorthEast, groundSouthEast);
			(cliffNorthWest, cliffNorthEast, cliffSouthEast, cliffSouthWest) = (cliffSouthWest, cliffNorthWest, cliffNorthEast, cliffSouthEast);
		}
		else if (rotationSteps == 2)
		{
			(northWest, northEast, southEast, southWest) = (southEast, southWest, northWest, northEast);
			(groundNorthWest, groundNorthEast, groundSouthEast, groundSouthWest) = (groundSouthEast, groundSouthWest, groundNorthWest, groundNorthEast);
			(cliffNorthWest, cliffNorthEast, cliffSouthEast, cliffSouthWest) = (cliffSouthEast, cliffSouthWest, cliffNorthWest, cliffNorthEast);
		}
		else if (rotationSteps == 3)
		{
			(northWest, northEast, southEast, southWest) = (northEast, southEast, southWest, northWest);
			(groundNorthWest, groundNorthEast, groundSouthEast, groundSouthWest) = (groundNorthEast, groundSouthEast, groundSouthWest, groundNorthWest);
			(cliffNorthWest, cliffNorthEast, cliffSouthEast, cliffSouthWest) = (cliffNorthEast, cliffSouthEast, cliffSouthWest, cliffNorthWest);
		}

		return new ClipboardCellSample(
			northWest,
			northEast,
			southEast,
			southWest,
			groundNorthWest,
			groundNorthEast,
			groundSouthEast,
			groundSouthWest,
			cliffNorthWest,
			cliffNorthEast,
			cliffSouthEast,
			cliffSouthWest,
			waterModes[cellIndex],
			waterProfiles[cellIndex],
			waterFields[cellIndex],
			pathing[cellIndex]);
	}

	private static ulong HashClipboardTransformedSource(
		BuildContext context,
		float[] heights,
		int[] ground,
		int[] cliff,
		byte[] waterModes,
		byte[] waterProfiles,
		float[] waterFields,
		byte[] pathing,
		int sourceX,
		int sourceZ,
		int sourceWidth,
		int sourceDepth,
		int rotationSteps,
		string reflection,
		ClipboardLayerMask mask)
	{
		int destinationWidth = (rotationSteps == 1 || rotationSteps == 3) ? sourceDepth : sourceWidth;
		int destinationDepth = (rotationSteps == 1 || rotationSteps == 3) ? sourceWidth : sourceDepth;
		ulong hash = 14695981039346656037UL;
		for (int localZ = 0; localZ < destinationDepth; localZ++)
		{
			for (int localX = 0; localX < destinationWidth; localX++)
			{
				ClipboardCellSample sample = ReadTransformedClipboardCell(
					heights,
					ground,
					cliff,
					waterModes,
					waterProfiles,
					waterFields,
					pathing,
					context.Width,
					context.Depth,
					context.Stride,
					sourceX,
					sourceZ,
					sourceWidth,
					sourceDepth,
					destinationWidth,
					destinationDepth,
					localX,
					localZ,
					rotationSteps,
					reflection);
				MixClipboardSample(ref hash, sample, mask);
			}
		}

		return hash;
	}

	private static ulong HashClipboardDestinationTarget(BuildContext context, int destinationX, int destinationZ, int destinationWidth, int destinationDepth, ClipboardLayerMask mask)
	{
		ulong hash = 14695981039346656037UL;
		for (int localZ = 0; localZ < destinationDepth; localZ++)
		{
			int cellRow = (destinationZ + localZ) * context.Width + destinationX;
			int vertexRow = (destinationZ + localZ) * context.Stride + destinationX;
			for (int localX = 0; localX < destinationWidth; localX++)
			{
				int vertex = vertexRow + localX;
				int cellIndex = cellRow + localX;
				ClipboardCellSample sample = new ClipboardCellSample(
					context.TargetHeights[vertex],
					context.TargetHeights[vertex + 1],
					context.TargetHeights[vertex + context.Stride + 1],
					context.TargetHeights[vertex + context.Stride],
					context.TargetGround[vertex],
					context.TargetGround[vertex + 1],
					context.TargetGround[vertex + context.Stride + 1],
					context.TargetGround[vertex + context.Stride],
					context.TargetCliff[vertex],
					context.TargetCliff[vertex + 1],
					context.TargetCliff[vertex + context.Stride + 1],
					context.TargetCliff[vertex + context.Stride],
					context.TargetWaterModes[cellIndex],
					context.TargetWaterProfiles[cellIndex],
					context.TargetWaterFields[cellIndex],
					context.TargetPathing[cellIndex]);
				MixClipboardSample(ref hash, sample, mask);
			}
		}

		return hash;
	}

	private static void MixClipboardSample(ref ulong hash, ClipboardCellSample sample, ClipboardLayerMask mask)
	{
		if ((mask & ClipboardLayerMask.Heights) != 0)
		{
			MixClipboardFloat(ref hash, sample.NorthWestHeight);
			MixClipboardFloat(ref hash, sample.NorthEastHeight);
			MixClipboardFloat(ref hash, sample.SouthEastHeight);
			MixClipboardFloat(ref hash, sample.SouthWestHeight);
		}

		if ((mask & ClipboardLayerMask.Textures) != 0)
		{
			MixClipboardInt(ref hash, sample.NorthWestGround);
			MixClipboardInt(ref hash, sample.NorthEastGround);
			MixClipboardInt(ref hash, sample.SouthEastGround);
			MixClipboardInt(ref hash, sample.SouthWestGround);
			MixClipboardInt(ref hash, sample.NorthWestCliff);
			MixClipboardInt(ref hash, sample.NorthEastCliff);
			MixClipboardInt(ref hash, sample.SouthEastCliff);
			MixClipboardInt(ref hash, sample.SouthWestCliff);
		}

		if ((mask & ClipboardLayerMask.Water) != 0)
		{
			MixClipboardInt(ref hash, sample.WaterMode);
			MixClipboardInt(ref hash, sample.WaterProfile);
			MixClipboardFloat(ref hash, sample.WaterField);
		}

		if ((mask & ClipboardLayerMask.Pathing) != 0)
		{
			MixClipboardInt(ref hash, sample.PathingCode);
		}
	}

	private static void MixClipboardInt(ref ulong hash, int value)
	{
		hash ^= (uint)value;
		hash *= 1099511628211UL;
	}

	private static void MixClipboardFloat(ref ulong hash, float value)
	{
		int quantized = (int)MathF.Round(value * 1000f);
		MixClipboardInt(ref hash, quantized);
	}

	private static bool TryEvaluateClipboardPaste(
		BuildContext context,
		int sourceX,
		int sourceZ,
		int sourceWidth,
		int sourceDepth,
		int destinationX,
		int destinationZ,
		int rotationSteps,
		string reflection,
		ClipboardLayerMask mask,
		float[] heights,
		int[] ground,
		int[] cliff,
		byte[] waterModes,
		byte[] waterProfiles,
		float[] waterFields,
		byte[] pathing,
		out int fixedValues,
		out double directActionEstimate)
	{
		fixedValues = 0;
		directActionEstimate = 0.0;
		int destinationWidth = (rotationSteps == 1 || rotationSteps == 3) ? sourceDepth : sourceWidth;
		int destinationDepth = (rotationSteps == 1 || rotationSteps == 3) ? sourceWidth : sourceDepth;
		if (sourceX < 0 || sourceZ < 0 || sourceX + sourceWidth > context.Width || sourceZ + sourceDepth > context.Depth)
		{
			return false;
		}

		if (destinationX < 0 || destinationZ < 0 || destinationX + destinationWidth > context.Width || destinationZ + destinationDepth > context.Depth)
		{
			return false;
		}

		int heightMismatches = 0;
		int textureMismatches = 0;
		int waterMismatches = 0;
		int pathingMismatches = 0;
		int stride = context.Stride;
		for (int localZ = 0; localZ < destinationDepth; localZ++)
		{
			int destinationCellRow = (destinationZ + localZ) * context.Width + destinationX;
			int destinationVertexRow = (destinationZ + localZ) * stride + destinationX;
			for (int localX = 0; localX < destinationWidth; localX++)
			{
				ClipboardCellSample sample = ReadTransformedClipboardCell(
					heights,
					ground,
					cliff,
					waterModes,
					waterProfiles,
					waterFields,
					pathing,
					context.Width,
					context.Depth,
					stride,
					sourceX,
					sourceZ,
					sourceWidth,
					sourceDepth,
					destinationWidth,
					destinationDepth,
					localX,
					localZ,
					rotationSteps,
					reflection);
				int vertex = destinationVertexRow + localX;
				int cellIndex = destinationCellRow + localX;
				if ((mask & ClipboardLayerMask.Heights) != 0)
				{
					if (!ValuesMatch(sample.NorthWestHeight, context.TargetHeights[vertex])
					    || !ValuesMatch(sample.NorthEastHeight, context.TargetHeights[vertex + 1])
					    || !ValuesMatch(sample.SouthEastHeight, context.TargetHeights[vertex + stride + 1])
					    || !ValuesMatch(sample.SouthWestHeight, context.TargetHeights[vertex + stride]))
					{
						return false;
					}

					heightMismatches += CountHeightChanges(
						context.CurrentHeights[vertex],
						context.TargetHeights[vertex],
						context.CurrentHeights[vertex + 1],
						context.TargetHeights[vertex + 1],
						context.CurrentHeights[vertex + stride + 1],
						context.TargetHeights[vertex + stride + 1],
						context.CurrentHeights[vertex + stride],
						context.TargetHeights[vertex + stride]);
				}

				if ((mask & ClipboardLayerMask.Textures) != 0)
				{
					if (sample.NorthWestGround != context.TargetGround[vertex]
					    || sample.NorthEastGround != context.TargetGround[vertex + 1]
					    || sample.SouthEastGround != context.TargetGround[vertex + stride + 1]
					    || sample.SouthWestGround != context.TargetGround[vertex + stride]
					    || sample.NorthWestCliff != context.TargetCliff[vertex]
					    || sample.NorthEastCliff != context.TargetCliff[vertex + 1]
					    || sample.SouthEastCliff != context.TargetCliff[vertex + stride + 1]
					    || sample.SouthWestCliff != context.TargetCliff[vertex + stride])
					{
						return false;
					}

					textureMismatches += CountTextureChanges(
						context.CurrentGround[vertex],
						context.TargetGround[vertex],
						context.CurrentGround[vertex + 1],
						context.TargetGround[vertex + 1],
						context.CurrentGround[vertex + stride + 1],
						context.TargetGround[vertex + stride + 1],
						context.CurrentGround[vertex + stride],
						context.TargetGround[vertex + stride]);
					textureMismatches += CountTextureChanges(
						context.CurrentCliff[vertex],
						context.TargetCliff[vertex],
						context.CurrentCliff[vertex + 1],
						context.TargetCliff[vertex + 1],
						context.CurrentCliff[vertex + stride + 1],
						context.TargetCliff[vertex + stride + 1],
						context.CurrentCliff[vertex + stride],
						context.TargetCliff[vertex + stride]);
				}

				if ((mask & ClipboardLayerMask.Water) != 0)
				{
					if (sample.WaterMode != context.TargetWaterModes[cellIndex]
					    || sample.WaterProfile != context.TargetWaterProfiles[cellIndex]
					    || !ValuesMatch(sample.WaterField, context.TargetWaterFields[cellIndex]))
					{
						return false;
					}

					if (context.CurrentWaterModes[cellIndex] != context.TargetWaterModes[cellIndex]
					    || context.CurrentWaterProfiles[cellIndex] != context.TargetWaterProfiles[cellIndex]
					    || MathF.Abs(context.CurrentWaterFields[cellIndex] - context.TargetWaterFields[cellIndex]) > 0.01f)
					{
						waterMismatches++;
					}
				}

				if ((mask & ClipboardLayerMask.Pathing) != 0)
				{
					if (sample.PathingCode != context.TargetPathing[cellIndex])
					{
						return false;
					}

					if (context.CurrentPathing[cellIndex] != context.TargetPathing[cellIndex])
					{
						pathingMismatches++;
					}
				}
			}
		}

		fixedValues = heightMismatches + textureMismatches + waterMismatches + pathingMismatches;
		if (fixedValues <= 0)
		{
			return false;
		}

		directActionEstimate = 0.0;
		if (heightMismatches > 0)
		{
			directActionEstimate += Math.Max(1.0, heightMismatches / 48.0);
		}

		if (textureMismatches > 0)
		{
			directActionEstimate += Math.Max(1.0, textureMismatches / 48.0);
		}

		directActionEstimate += waterMismatches;
		directActionEstimate += pathingMismatches / 8.0;
		return true;
	}

	private static bool ValuesMatch(float first, float second)
	{
		return MathF.Abs(first - second) <= 0.01f;
	}

	private static int CountHeightChanges(
		float currentNorthWest,
		float targetNorthWest,
		float currentNorthEast,
		float targetNorthEast,
		float currentSouthEast,
		float targetSouthEast,
		float currentSouthWest,
		float targetSouthWest)
	{
		int count = 0;
		if (MathF.Abs(currentNorthWest - targetNorthWest) > 0.01f) count++;
		if (MathF.Abs(currentNorthEast - targetNorthEast) > 0.01f) count++;
		if (MathF.Abs(currentSouthEast - targetSouthEast) > 0.01f) count++;
		if (MathF.Abs(currentSouthWest - targetSouthWest) > 0.01f) count++;
		return count;
	}

	private static int CountTextureChanges(
		int currentNorthWest,
		int targetNorthWest,
		int currentNorthEast,
		int targetNorthEast,
		int currentSouthEast,
		int targetSouthEast,
		int currentSouthWest,
		int targetSouthWest)
	{
		int count = 0;
		if (currentNorthWest != targetNorthWest) count++;
		if (currentNorthEast != targetNorthEast) count++;
		if (currentSouthEast != targetSouthEast) count++;
		if (currentSouthWest != targetSouthWest) count++;
		return count;
	}

	private static void ApplyClipboardRegionStamp(BuildContext context, ClipboardPasteCandidate candidate)
	{
		int sourceX = candidate.SourceMinX;
		int sourceZ = candidate.SourceMinZ;
		int sourceWidth = candidate.SourceWidth;
		int sourceDepth = candidate.SourceDepth;
		int destinationWidth = (candidate.RotationSteps == 1 || candidate.RotationSteps == 3) ? sourceDepth : sourceWidth;
		int destinationDepth = (candidate.RotationSteps == 1 || candidate.RotationSteps == 3) ? sourceWidth : sourceDepth;
		float[] sourceHeights = (float[])context.CurrentHeights.Clone();
		int[] sourceGround = (int[])context.CurrentGround.Clone();
		int[] sourceCliff = (int[])context.CurrentCliff.Clone();
		byte[] sourceWaterModes = (byte[])context.CurrentWaterModes.Clone();
		byte[] sourceWaterProfiles = (byte[])context.CurrentWaterProfiles.Clone();
		float[] sourceWaterFields = (float[])context.CurrentWaterFields.Clone();
		byte[] sourcePathing = (byte[])context.CurrentPathing.Clone();
		EmitClipboardSelectEvents(context, candidate);

		int stride = context.Stride;
		int mapWidth = context.Width;
		for (int localZ = 0; localZ < destinationDepth; localZ++)
		{
			for (int localX = 0; localX < destinationWidth; localX++)
			{
				ClipboardCellSample sample = ReadTransformedClipboardCell(
					sourceHeights,
					sourceGround,
					sourceCliff,
					sourceWaterModes,
					sourceWaterProfiles,
					sourceWaterFields,
					sourcePathing,
					mapWidth,
					context.Depth,
					stride,
					sourceX,
					sourceZ,
					sourceWidth,
					sourceDepth,
					destinationWidth,
					destinationDepth,
					localX,
					localZ,
					candidate.RotationSteps,
					candidate.Reflection);
				int destinationX = candidate.DestinationMinX + localX;
				int destinationZ = candidate.DestinationMinZ + localZ;
				int vertex = destinationZ * stride + destinationX;
				int cellIndex = destinationZ * mapWidth + destinationX;
				if ((candidate.Mask & ClipboardLayerMask.Heights) != 0)
				{
					context.CurrentHeights[vertex] = sample.NorthWestHeight;
					context.CurrentHeights[vertex + 1] = sample.NorthEastHeight;
					context.CurrentHeights[vertex + stride + 1] = sample.SouthEastHeight;
					context.CurrentHeights[vertex + stride] = sample.SouthWestHeight;
				}

				if ((candidate.Mask & ClipboardLayerMask.Textures) != 0)
				{
					context.CurrentGround[vertex] = sample.NorthWestGround;
					context.CurrentGround[vertex + 1] = sample.NorthEastGround;
					context.CurrentGround[vertex + stride + 1] = sample.SouthEastGround;
					context.CurrentGround[vertex + stride] = sample.SouthWestGround;
					context.CurrentCliff[vertex] = sample.NorthWestCliff;
					context.CurrentCliff[vertex + 1] = sample.NorthEastCliff;
					context.CurrentCliff[vertex + stride + 1] = sample.SouthEastCliff;
					context.CurrentCliff[vertex + stride] = sample.SouthWestCliff;
				}

				if ((candidate.Mask & ClipboardLayerMask.Water) != 0)
				{
					context.CurrentWaterModes[cellIndex] = sample.WaterMode;
					context.CurrentWaterProfiles[cellIndex] = sample.WaterProfile;
					context.CurrentWaterFields[cellIndex] = sample.WaterField;
				}

				if ((candidate.Mask & ClipboardLayerMask.Pathing) != 0)
				{
					context.CurrentPathing[cellIndex] = sample.PathingCode;
				}
			}
		}

		TerrainTutorialPatch patch = BuildNodePatch(
			context,
			candidate.DestinationMinX,
			candidate.DestinationMinZ,
			candidate.DestinationMinX + destinationWidth,
			candidate.DestinationMinZ + destinationDepth,
			includeHeights: (candidate.Mask & ClipboardLayerMask.Heights) != 0,
			includeGround: (candidate.Mask & ClipboardLayerMask.Textures) != 0,
			includeCliff: (candidate.Mask & ClipboardLayerMask.Textures) != 0,
			includePathing: (candidate.Mask & ClipboardLayerMask.Pathing) != 0);
		if ((candidate.Mask & ClipboardLayerMask.Water) != 0)
		{
			int patchCellCount = destinationWidth * destinationDepth;
			patch.WaterModes = new byte[patchCellCount];
			patch.WaterProfiles = new byte[patchCellCount];
			patch.WaterSurfaceHeights = new float[patchCellCount];
			for (int localZ = 0; localZ < destinationDepth; localZ++)
			{
				for (int localX = 0; localX < destinationWidth; localX++)
				{
					int sourceCell = (candidate.DestinationMinZ + localZ) * mapWidth + candidate.DestinationMinX + localX;
					int patchCell = localZ * destinationWidth + localX;
					patch.WaterModes[patchCell] = context.CurrentWaterModes[sourceCell];
					patch.WaterProfiles[patchCell] = context.CurrentWaterProfiles[sourceCell];
					patch.WaterSurfaceHeights[patchCell] = context.CurrentWaterFields[sourceCell];
				}
			}
		}

		float centerGridX = candidate.DestinationMinX + destinationWidth * 0.5f;
		float centerGridZ = candidate.DestinationMinZ + destinationDepth * 0.5f;
		float worldX = (centerGridX - context.Width * 0.5f) * QuadSize;
		float worldZ = (centerGridZ - context.Depth * 0.5f) * QuadSize;
		float worldY = SampleCurrentHeight(context, worldX, worldZ);
		var pasteEdit = new PlannedEdit
		{
			Kind = EditKind.PaintUniform,
			Tool = "PasteArea",
			ToolFamily = "PasteArea",
			BlockMode = false,
			BlockLevelHeight = 2f,
			BrushRadius = context.Timeline.Config.BrushRadius,
			BrushStrength = context.Timeline.Config.BrushStrength,
			Square = context.Timeline.Config.Square,
			ExactHeight = context.Timeline.Config.ExactHeight,
			HeightFillRaises = context.Timeline.Config.HeightFillRaises,
			CellX = patch.CellX,
			CellZ = patch.CellZ,
			CellWidth = patch.CellWidth,
			CellDepth = patch.CellDepth,
			WorldX = worldX,
			WorldY = worldY,
			WorldZ = worldZ,
			Sequence = NextSequence(context),
			PseudoTool = MapPseudoToolCatalog.ClipboardRegionStamp
		};
		var rawEvent = new TerrainTutorialEvent
		{
			Kind = "patch",
			Tool = "PasteArea",
			PseudoTool = MapPseudoToolCatalog.ClipboardRegionStamp,
			SwatchIndex = -1,
			GroundSwatchIndex = -1,
			CliffSwatchIndex = -1,
			WaterProfileIndex = -1,
			PaintChannel = string.Empty,
			BlockMode = false,
			BlockLevelHeight = 2f,
			BrushRadius = pasteEdit.BrushRadius,
			BrushStrength = pasteEdit.BrushStrength,
			Square = pasteEdit.Square,
			ExactHeight = pasteEdit.ExactHeight,
			HeightFillRaises = pasteEdit.HeightFillRaises,
			WorldX = worldX,
			WorldY = worldY,
			WorldZ = worldZ,
			SelectionMinX = sourceX,
			SelectionMinZ = sourceZ,
			SelectionMaxX = sourceX + sourceWidth - 1,
			SelectionMaxZ = sourceZ + sourceDepth - 1,
			PasteStartX = candidate.DestinationMinX,
			PasteStartZ = candidate.DestinationMinZ,
			PasteLayers = DescribeClipboardMask(candidate.Mask),
			PasteRotation = candidate.RotationSteps * 90f,
			PasteReflection = candidate.Reflection,
			Patch = patch
		};
		EmitRawEvent(context, rawEvent, pasteEdit);
		UpdateCursor(context.Cursor, pasteEdit);
	}

	private static void EmitClipboardSelectEvents(BuildContext context, ClipboardPasteCandidate candidate)
	{
		int sourceX = candidate.SourceMinX;
		int sourceZ = candidate.SourceMinZ;
		int sourceWidth = candidate.SourceWidth;
		int sourceDepth = candidate.SourceDepth;
		string pseudoTool = MapPseudoToolCatalog.ClipboardRegionStamp;
		for (int phase = 0; phase < 3; phase++)
		{
			int cellX = phase == 0 ? sourceX : sourceX + sourceWidth - 1;
			int cellZ = phase == 0 ? sourceZ : sourceZ + sourceDepth - 1;
			float worldX = (cellX - context.Width * 0.5f) * QuadSize;
			float worldZ = (cellZ - context.Depth * 0.5f) * QuadSize;
			float worldY = SampleCurrentHeight(context, worldX, worldZ);
			var edit = new PlannedEdit
			{
				Kind = EditKind.PaintUniform,
				Tool = "SelectArea",
				ToolFamily = "SelectArea",
				BlockMode = false,
				BlockLevelHeight = 2f,
				BrushRadius = context.Timeline.Config.BrushRadius,
				BrushStrength = context.Timeline.Config.BrushStrength,
				Square = context.Timeline.Config.Square,
				ExactHeight = context.Timeline.Config.ExactHeight,
				HeightFillRaises = context.Timeline.Config.HeightFillRaises,
				WorldX = worldX,
				WorldY = worldY,
				WorldZ = worldZ,
				DragPhase = phase == 0 ? "start" : phase == 1 ? "end" : "copy",
				Sequence = NextSequence(context),
				PseudoTool = pseudoTool
			};
			var rawEvent = new TerrainTutorialEvent
			{
				Kind = "patch",
				Tool = "SelectArea",
				PseudoTool = pseudoTool,
				SwatchIndex = -1,
				GroundSwatchIndex = -1,
				CliffSwatchIndex = -1,
				WaterProfileIndex = -1,
				PaintChannel = string.Empty,
				BlockMode = false,
				BlockLevelHeight = 2f,
				BrushRadius = edit.BrushRadius,
				BrushStrength = edit.BrushStrength,
				Square = edit.Square,
				ExactHeight = edit.ExactHeight,
				HeightFillRaises = edit.HeightFillRaises,
				WorldX = worldX,
				WorldY = worldY,
				WorldZ = worldZ,
				DragPhase = edit.DragPhase,
				SelectionMinX = sourceX,
				SelectionMinZ = sourceZ,
				SelectionMaxX = sourceX + sourceWidth - 1,
				SelectionMaxZ = sourceZ + sourceDepth - 1
			};
			EmitRawEvent(context, rawEvent, edit);
			UpdateCursor(context.Cursor, edit);
		}
	}

	private static string DescribeClipboardMask(ClipboardLayerMask mask)
	{
		var layers = new List<string>();
		if ((mask & ClipboardLayerMask.Heights) != 0) layers.Add("Heights");
		if ((mask & ClipboardLayerMask.Textures) != 0) layers.Add("Textures");
		if ((mask & ClipboardLayerMask.Water) != 0) layers.Add("Water");
		if ((mask & ClipboardLayerMask.Pathing) != 0) layers.Add("Pathing");
		if ((mask & ClipboardLayerMask.Entities) != 0) layers.Add("Entities");
		return string.Join(",", layers);
	}

	private static void SearchAndApplyClipboardPropClusters(BuildContext context)
	{
		if (context.Target.Props.Count < 2)
		{
			return;
		}

		for (int iteration = 0; iteration < 8; iteration++)
		{
			List<MapPlacedProp> unmatchedTargets = FindUnmatchedTargetProps(context);
			if (unmatchedTargets.Count == 0)
			{
				break;
			}

			List<MapPlacedProp> placed = new List<MapPlacedProp>();
			for (int targetIndex = 0; targetIndex < unmatchedTargets.Count && placed.Count == 0; targetIndex++)
			{
				MapPlacedProp targetProp = unmatchedTargets[targetIndex];
				for (int sourceIndex = 0; sourceIndex < context.CurrentProps.Count && placed.Count == 0; sourceIndex++)
				{
					MapPlacedProp sourceProp = context.CurrentProps[sourceIndex];
					if (!string.Equals(sourceProp.TemplateId, targetProp.TemplateId, StringComparison.OrdinalIgnoreCase))
					{
						continue;
					}

					if (!IsPropAlreadyCorrect(context, sourceProp))
					{
						continue;
					}

					float offsetX = targetProp.X - sourceProp.X;
					float offsetY = targetProp.Y - sourceProp.Y;
					float offsetZ = targetProp.Z - sourceProp.Z;
					float offsetCellsX = offsetX / QuadSize;
					float offsetCellsZ = offsetZ / QuadSize;
					if (MathF.Abs(offsetX - MathF.Round(offsetCellsX) * QuadSize) > 0.05f
					    || MathF.Abs(offsetZ - MathF.Round(offsetCellsZ) * QuadSize) > 0.05f)
					{
						continue;
					}

					var candidateSources = new List<MapPlacedProp>();
					var candidateProps = new List<MapPlacedProp>();
					for (int clusterIndex = 0; clusterIndex < context.CurrentProps.Count; clusterIndex++)
					{
						MapPlacedProp member = context.CurrentProps[clusterIndex];
						if (!IsPropAlreadyCorrect(context, member))
						{
							continue;
						}

						MapPlacedProp transformed = new MapPlacedProp(
							member.TemplateId,
							member.X + offsetX,
							member.Y + offsetY,
							member.Z + offsetZ,
							member.RotationY,
							member.Scale);
						if (!TryFindMatchingTargetProp(context, transformed, out MapPlacedProp matchedTarget))
						{
							continue;
						}

						candidateSources.Add(member);
						if (!candidateProps.Contains(matchedTarget))
						{
							candidateProps.Add(matchedTarget);
						}
					}

					if (candidateProps.Count <= 1 || !candidateProps.Contains(targetProp))
					{
						continue;
					}

					int minimumSourceCellX = int.MaxValue;
					int minimumSourceCellZ = int.MaxValue;
					int maximumSourceCellX = int.MinValue;
					int maximumSourceCellZ = int.MinValue;
					for (int sourceMemberIndex = 0; sourceMemberIndex < candidateSources.Count; sourceMemberIndex++)
					{
						MapPlacedProp member = candidateSources[sourceMemberIndex];
						int cellX = (int)MathF.Floor(member.X / QuadSize + context.Width * 0.5f);
						int cellZ = (int)MathF.Floor(member.Z / QuadSize + context.Depth * 0.5f);
						minimumSourceCellX = Math.Min(minimumSourceCellX, cellX);
						minimumSourceCellZ = Math.Min(minimumSourceCellZ, cellZ);
						maximumSourceCellX = Math.Max(maximumSourceCellX, cellX);
						maximumSourceCellZ = Math.Max(maximumSourceCellZ, cellZ);
					}

					int offsetCellX = (int)MathF.Round(offsetCellsX);
					int offsetCellZ = (int)MathF.Round(offsetCellsZ);
					int minimumDestinationCellX = minimumSourceCellX + offsetCellX;
					int minimumDestinationCellZ = minimumSourceCellZ + offsetCellZ;
					int maximumDestinationCellX = maximumSourceCellX + offsetCellX;
					int maximumDestinationCellZ = maximumSourceCellZ + offsetCellZ;
					if (minimumSourceCellX < 0 || minimumSourceCellZ < 0
					    || maximumSourceCellX >= context.Width || maximumSourceCellZ >= context.Depth
					    || minimumDestinationCellX < 0 || minimumDestinationCellZ < 0
					    || maximumDestinationCellX >= context.Width || maximumDestinationCellZ >= context.Depth)
					{
						continue;
					}

					bool coherent = true;
					for (int memberIndex = 0; memberIndex < context.CurrentProps.Count; memberIndex++)
					{
						MapPlacedProp member = context.CurrentProps[memberIndex];
						int cellX = (int)MathF.Floor(member.X / QuadSize + context.Width * 0.5f);
						int cellZ = (int)MathF.Floor(member.Z / QuadSize + context.Depth * 0.5f);
						if (cellX < minimumSourceCellX || cellX > maximumSourceCellX
						    || cellZ < minimumSourceCellZ || cellZ > maximumSourceCellZ)
						{
							continue;
						}

						if (!candidateSources.Contains(member))
						{
							coherent = false;
							break;
						}
					}

					if (!coherent)
					{
						continue;
					}

					double benefit = candidateProps.Count - 4.0;
					if (benefit <= 0.0)
					{
						continue;
					}

					placed.AddRange(candidateProps);
					ApplyClipboardPropClusterStamp(
						context,
						minimumSourceCellX,
						minimumSourceCellZ,
						maximumSourceCellX,
						maximumSourceCellZ,
						minimumDestinationCellX,
						minimumDestinationCellZ,
						candidateProps);
					break;
				}
			}

			if (placed.Count == 0)
			{
				break;
			}
		}
	}

	private static List<MapPlacedProp> FindUnmatchedTargetProps(BuildContext context)
	{
		var unmatched = new List<MapPlacedProp>();
		for (int index = 0; index < context.Target.Props.Count; index++)
		{
			MapPlacedProp targetProp = context.Target.Props[index];
			if (!TryConsumeMatchingProp(new List<MapPlacedProp>(context.CurrentProps), targetProp))
			{
				unmatched.Add(targetProp);
			}
		}

		return unmatched;
	}

	private static bool IsPropAlreadyCorrect(BuildContext context, MapPlacedProp prop)
	{
		for (int index = 0; index < context.Target.Props.Count; index++)
		{
			MapPlacedProp targetProp = context.Target.Props[index];
			if (PropsMatch(prop, targetProp))
			{
				return true;
			}
		}

		return false;
	}

	private static bool TryFindMatchingTargetProp(BuildContext context, MapPlacedProp prop, out MapPlacedProp matched)
	{
		for (int index = 0; index < context.Target.Props.Count; index++)
		{
			MapPlacedProp targetProp = context.Target.Props[index];
			if (PropsMatch(prop, targetProp))
			{
				matched = targetProp;
				return true;
			}
		}

		matched = default;
		return false;
	}

	private static bool PropsMatch(MapPlacedProp first, MapPlacedProp second)
	{
		return string.Equals(first.TemplateId, second.TemplateId, StringComparison.OrdinalIgnoreCase)
		       && MathF.Abs(first.X - second.X) <= 0.05f
		       && MathF.Abs(first.Y - second.Y) <= 0.05f
		       && MathF.Abs(first.Z - second.Z) <= 0.05f
		       && MathF.Abs(first.RotationY - second.RotationY) <= 0.05f
		       && MathF.Abs(first.Scale - second.Scale) <= 0.05f;
	}

	private static void ApplyClipboardPropClusterStamp(
		BuildContext context,
		int minimumSourceCellX,
		int minimumSourceCellZ,
		int maximumSourceCellX,
		int maximumSourceCellZ,
		int destinationCellX,
		int destinationCellZ,
		List<MapPlacedProp> pastedProps)
	{
		for (int phase = 0; phase < 3; phase++)
		{
			int cellX = phase == 0 ? minimumSourceCellX : maximumSourceCellX;
			int cellZ = phase == 0 ? minimumSourceCellZ : maximumSourceCellZ;
			float worldX = (cellX - context.Width * 0.5f) * QuadSize;
			float worldZ = (cellZ - context.Depth * 0.5f) * QuadSize;
			float worldY = SampleCurrentHeight(context, worldX, worldZ);
			var edit = new PlannedEdit
			{
				Kind = EditKind.PaintUniform,
				Tool = "SelectArea",
				ToolFamily = "SelectArea",
				BlockMode = false,
				BlockLevelHeight = 2f,
				BrushRadius = context.Timeline.Config.BrushRadius,
				BrushStrength = context.Timeline.Config.BrushStrength,
				Square = context.Timeline.Config.Square,
				ExactHeight = context.Timeline.Config.ExactHeight,
				HeightFillRaises = context.Timeline.Config.HeightFillRaises,
				WorldX = worldX,
				WorldY = worldY,
				WorldZ = worldZ,
				DragPhase = phase == 0 ? "start" : phase == 1 ? "end" : "copy",
				Sequence = NextSequence(context),
				PseudoTool = MapPseudoToolCatalog.ClipboardPropClusterStamp
			};
			EmitRawEvent(context, new TerrainTutorialEvent
			{
				Kind = "patch",
				Tool = "SelectArea",
				PseudoTool = MapPseudoToolCatalog.ClipboardPropClusterStamp,
				SwatchIndex = -1,
				GroundSwatchIndex = -1,
				CliffSwatchIndex = -1,
				WaterProfileIndex = -1,
				PaintChannel = string.Empty,
				BlockMode = false,
				BlockLevelHeight = 2f,
				BrushRadius = edit.BrushRadius,
				BrushStrength = edit.BrushStrength,
				Square = edit.Square,
				ExactHeight = edit.ExactHeight,
				HeightFillRaises = edit.HeightFillRaises,
				WorldX = worldX,
				WorldY = worldY,
				WorldZ = worldZ,
				DragPhase = edit.DragPhase,
				SelectionMinX = minimumSourceCellX,
				SelectionMinZ = minimumSourceCellZ,
				SelectionMaxX = maximumSourceCellX,
				SelectionMaxZ = maximumSourceCellZ
			}, edit);
			UpdateCursor(context.Cursor, edit);
		}

		var propPlacements = new TerrainTutorialPropPlacement[pastedProps.Count];
		for (int index = 0; index < pastedProps.Count; index++)
		{
			MapPlacedProp prop = pastedProps[index];
			propPlacements[index] = new TerrainTutorialPropPlacement
			{
				TemplateId = prop.TemplateId,
				X = prop.X,
				Y = prop.Y,
				Z = prop.Z,
				RotationY = prop.RotationY,
				Scale = prop.Scale
			};
		}

		float pasteWorldX = (destinationCellX + 0.5f - context.Width * 0.5f) * QuadSize;
		float pasteWorldZ = (destinationCellZ + 0.5f - context.Depth * 0.5f) * QuadSize;
		float pasteWorldY = SampleCurrentHeight(context, pasteWorldX, pasteWorldZ);
		var pasteEdit = new PlannedEdit
		{
			Kind = EditKind.PaintUniform,
			Tool = "PasteArea",
			ToolFamily = "PasteArea",
			BlockMode = false,
			BlockLevelHeight = 2f,
			BrushRadius = context.Timeline.Config.BrushRadius,
			BrushStrength = context.Timeline.Config.BrushStrength,
			Square = context.Timeline.Config.Square,
			ExactHeight = context.Timeline.Config.ExactHeight,
			HeightFillRaises = context.Timeline.Config.HeightFillRaises,
			WorldX = pasteWorldX,
			WorldY = pasteWorldY,
			WorldZ = pasteWorldZ,
			Sequence = NextSequence(context),
			PseudoTool = MapPseudoToolCatalog.ClipboardPropClusterStamp
		};
		var patch = new TerrainTutorialPatch
		{
			CellX = destinationCellX,
			CellZ = destinationCellZ,
			CellWidth = 0,
			CellDepth = 0,
			Props = propPlacements
		};
		EmitRawEvent(context, new TerrainTutorialEvent
		{
			Kind = "patch",
			Tool = "PasteArea",
			PseudoTool = MapPseudoToolCatalog.ClipboardPropClusterStamp,
			SwatchIndex = -1,
			GroundSwatchIndex = -1,
			CliffSwatchIndex = -1,
			WaterProfileIndex = -1,
			PaintChannel = string.Empty,
			BlockMode = false,
			BlockLevelHeight = 2f,
			BrushRadius = pasteEdit.BrushRadius,
			BrushStrength = pasteEdit.BrushStrength,
			Square = pasteEdit.Square,
			ExactHeight = pasteEdit.ExactHeight,
			HeightFillRaises = pasteEdit.HeightFillRaises,
			WorldX = pasteWorldX,
			WorldY = pasteWorldY,
			WorldZ = pasteWorldZ,
			SelectionMinX = minimumSourceCellX,
			SelectionMinZ = minimumSourceCellZ,
			SelectionMaxX = maximumSourceCellX,
			SelectionMaxZ = maximumSourceCellZ,
			PasteStartX = destinationCellX,
			PasteStartZ = destinationCellZ,
			PasteLayers = "Entities",
			PasteReflection = "None",
			Patch = patch
		}, pasteEdit);
		UpdateCursor(context.Cursor, pasteEdit);
		context.CurrentProps.AddRange(pastedProps);
	}
}
