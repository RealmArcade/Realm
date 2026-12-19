using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Realm.Ecs.Components.Terrain;
using Realm.Shared.Maps;
using Realm.Shared.Terrain;

namespace Realm.Tools.Cli;

public static class MapTerrainCommands
{
	public static bool IsMapTerrainInvocation(string[] arguments)
	{
		return arguments.Length > 0 && string.Equals(arguments[0], "map_terrain", StringComparison.OrdinalIgnoreCase);
	}

	public static int ExecuteFromArguments(string[] arguments)
	{
		if (arguments.Length < 2)
		{
			Console.Error.WriteLine("Usage: map_terrain island --map <folder> [--center-x 0] [--center-z 4] [--radius 11] [--flat-radius 9] [--height 2] [--shore-height 0.5] [--backup <dir>] [--report <file>]");
			return 1;
		}

		var options = new MapTerrainOptions { Command = arguments[1] };
		for (int index = 2; index < arguments.Length; index++)
		{
			string argument = arguments[index];
			if (index + 1 >= arguments.Length)
			{
				Console.Error.WriteLine($"Option '{argument}' needs a value.");
				return 1;
			}

			string value = arguments[++index];
			switch (argument.ToLowerInvariant())
			{
				case "--map": options.Map = value; break;
				case "--center-x": options.CenterX = ParseFloat(argument, value); break;
				case "--center-z": options.CenterZ = ParseFloat(argument, value); break;
				case "--x": options.CenterX = ParseFloat(argument, value); break;
				case "--z": options.CenterZ = ParseFloat(argument, value); break;
				case "--radius": options.Radius = ParseFloat(argument, value); break;
				case "--flat-radius": options.FlatRadius = ParseFloat(argument, value); break;
				case "--height": options.Height = ParseFloat(argument, value); break;
				case "--shore-height": options.ShoreHeight = ParseFloat(argument, value); break;
				case "--quad-size": options.QuadSize = ParseFloat(argument, value); break;
				case "--ref-x": options.ReferenceX = ParseFloat(argument, value); break;
				case "--ref-z": options.ReferenceZ = ParseFloat(argument, value); break;
				case "--backup": options.Backup = value; break;
				case "--report": options.Report = value; break;
				default:
					Console.Error.WriteLine($"Unknown option '{argument}'.");
					return 1;
			}
		}

		if (string.IsNullOrWhiteSpace(options.Map))
		{
			Console.Error.WriteLine("--map is required.");
			return 1;
		}

		return Execute(options);
	}

	private static float ParseFloat(string option, string value)
	{
		if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
		{
			throw new ArgumentException($"Option '{option}' needs a number, got '{value}'.");
		}

		return parsed;
	}

	public static int Execute(MapTerrainOptions options)
	{
		if (string.Equals(options.Command, "probe", StringComparison.OrdinalIgnoreCase)) return ExecuteProbe(options);
		if (!string.Equals(options.Command, "island", StringComparison.OrdinalIgnoreCase))
		{
			Console.Error.WriteLine($"Unknown map_terrain command '{options.Command}'. Expected: island or probe.");
			return 1;
		}

		return ExecuteIsland(options);
	}

	private static int ExecuteProbe(MapTerrainOptions options)
	{
		string folder = Path.GetFullPath(options.Map ?? string.Empty);
		float[]? heights = MapTerrainFiles.TryReadHeights(folder, out int width, out int depth);
		if (heights == null)
		{
			Console.Error.WriteLine("terrain_heights.exr was not found.");
			return 1;
		}

		float halfW = width * options.QuadSize * 0.5f;
		float halfD = depth * options.QuadSize * 0.5f;
		float gridX = (options.CenterX + halfW) / options.QuadSize;
		float gridZ = (options.CenterZ + halfD) / options.QuadSize;
		int x0 = Math.Clamp((int)MathF.Floor(gridX), 0, width - 1);
		int z0 = Math.Clamp((int)MathF.Floor(gridZ), 0, depth - 1);
		float tx = Math.Clamp(gridX - x0, 0f, 1f);
		float tz = Math.Clamp(gridZ - z0, 0f, 1f);
		var cells = MapTerrainFiles.CellsFromHeights(heights, width, depth);
		float h00 = cells[x0, z0].Y_NW;
		float h10 = cells[Math.Min(width - 1, x0 + 1), z0].Y_NW;
		float h01 = cells[x0, Math.Min(depth - 1, z0 + 1)].Y_NW;
		float h11 = cells[Math.Min(width - 1, x0 + 1), Math.Min(depth - 1, z0 + 1)].Y_NW;
		float height = (1 - tx) * (1 - tz) * h00 + tx * (1 - tz) * h10 + (1 - tx) * tz * h01 + tx * tz * h11;
		Console.WriteLine($"probe ({options.CenterX:0.##},{options.CenterZ:0.##}) -> height {height:0.###} m, cell ({x0},{z0}) NW={cells[x0, z0].Y_NW:0.###}");
		return 0;
	}

	private static int ExecuteIsland(MapTerrainOptions options)
	{
		string folder = Path.GetFullPath(options.Map);
		if (!Directory.Exists(folder))
		{
			Console.Error.WriteLine($"Map folder '{folder}' does not exist.");
			return 1;
		}

		if (options.QuadSize <= 0f || options.Radius <= 0f || options.FlatRadius < 0f || options.FlatRadius >= options.Radius)
		{
			Console.Error.WriteLine("Invalid geometry: require quad-size > 0, radius > 0 and 0 <= flat-radius < radius.");
			return 1;
		}

		string terrainJsonPath = Path.Combine(folder, "terrain.json");
		if (!File.Exists(terrainJsonPath))
		{
			Console.Error.WriteLine($"terrain.json was not found in '{folder}'.");
			return 1;
		}

		int width;
		int depth;
		using (JsonDocument terrainDocument = JsonDocument.Parse(File.ReadAllText(terrainJsonPath)))
		{
			width = terrainDocument.RootElement.GetProperty("Width").GetInt32();
			depth = terrainDocument.RootElement.GetProperty("Depth").GetInt32();
		}

		float[]? heights = MapTerrainFiles.TryReadHeights(folder, out int heightsWidth, out int heightsHeight);
		if (heights == null || heightsWidth != width || heightsHeight != depth)
		{
			Console.Error.WriteLine($"terrain_heights.exr is {heightsWidth}x{heightsHeight}; terrain.json says {width}x{depth}.");
			return 1;
		}

		float[]? water = MapTerrainFiles.TryReadWater(folder, out int waterWidth, out int waterHeight);
		if (water == null || waterWidth != width || waterHeight != depth)
		{
			Console.Error.WriteLine($"terrain_water.exr is {waterWidth}x{waterHeight}; terrain.json says {width}x{depth}.");
			return 1;
		}

		byte[]? pathingPixels = MapTerrainFiles.TryReadPathing(folder, out int pathingWidth, out int pathingHeight);
		if (pathingPixels == null)
		{
			Console.Error.WriteLine("terrain_pathing.png was not found.");
			return 1;
		}

		var pathing = new int[width, depth];
		MapTerrainFiles.ApplyPathing(pathingPixels, pathingWidth, pathingHeight, pathing, width, depth);

		var cells = MapTerrainFiles.CellsFromHeights(heights, width, depth);
		MapTerrainFiles.ApplyWater(water, waterWidth, waterHeight, cells);

		float halfWidth = width * options.QuadSize * 0.5f;
		float halfDepth = depth * options.QuadSize * 0.5f;
		float centerX = options.CenterX;
		float centerZ = options.CenterZ;
		// A cell is ground when any part of it touches the island; one full cell covers the floor-pixel border.
		float coverageRadius = options.Radius + options.QuadSize;

		// Find a reference land cell for height/texture. It stays untouched; we only read it.
		int refCellX = -1;
		int refCellZ = -1;
		float refDistance = float.MaxValue;
		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				if (cells[x, z].WaterMode != WaterType.None) continue;
				if ((pathing[x, z] & 8) == 0) continue;

				float worldX = -halfWidth + (x + 0.5f) * options.QuadSize;
				float worldZ = -halfDepth + (z + 0.5f) * options.QuadSize;
				float dx = worldX - centerX;
				float dz = worldZ - centerZ;
				float distance = dx * dx + dz * dz;
				if (distance >= refDistance) continue;

				refDistance = distance;
				refCellX = x;
				refCellZ = z;
			}
		}

		if (options.ReferenceX.HasValue && options.ReferenceZ.HasValue)
		{
			refCellX = Math.Clamp((int)MathF.Floor((options.ReferenceX.Value + halfWidth) / options.QuadSize), 0, width - 1);
			refCellZ = Math.Clamp((int)MathF.Floor((options.ReferenceZ.Value + halfDepth) / options.QuadSize), 0, depth - 1);
		}

		if (refCellX < 0 || refCellZ < 0)
		{
			Console.Error.WriteLine("No reference land cell was found. Pass --ref-x/--ref-z or check the pathing image.");
			return 1;
		}

		float referenceHeight = cells[refCellX, refCellZ].CenterHeight;
		float islandHeight = options.Height ?? referenceHeight;
		if (islandHeight <= options.ShoreHeight)
		{
			Console.Error.WriteLine($"Island height {islandHeight:0.##} must be above shore height {options.ShoreHeight:0.##}.");
			return 1;
		}

		// Build vertex heights from the four corners of every cell, then apply the island height function per vertex.
		var vertexHeights = new float[width + 1, depth + 1];
		var vertexCounts = new int[width + 1, depth + 1];
		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				AddVertex(vertexHeights, vertexCounts, x, z, cells[x, z].Y_NW);
				AddVertex(vertexHeights, vertexCounts, x + 1, z, cells[x, z].Y_NE);
				AddVertex(vertexHeights, vertexCounts, x + 1, z + 1, cells[x, z].Y_SE);
				AddVertex(vertexHeights, vertexCounts, x, z + 1, cells[x, z].Y_SW);
			}
		}

		for (int z = 0; z <= depth; z++)
		{
			for (int x = 0; x <= width; x++)
			{
				vertexHeights[x, z] = vertexCounts[x, z] > 0 ? vertexHeights[x, z] / vertexCounts[x, z] : 0f;
			}
		}

		int changedHeights = 0;
		for (int z = 0; z <= depth; z++)
		{
			float worldZ = -halfDepth + z * options.QuadSize;
			for (int x = 0; x <= width; x++)
			{
				float worldX = -halfWidth + x * options.QuadSize;
				float distance = MathF.Sqrt((worldX - centerX) * (worldX - centerX) + (worldZ - centerZ) * (worldZ - centerZ));
				if (distance >= coverageRadius) continue;

				float target;
				if (distance <= options.FlatRadius)
				{
					target = islandHeight;
				}
				else
				{
					float t = (distance - options.FlatRadius) / (coverageRadius - options.FlatRadius);
					t = Math.Clamp(t, 0f, 1f);
					float smooth = t * t * (3f - 2f * t);
					target = islandHeight + (options.ShoreHeight - islandHeight) * smooth;
				}

				if (MathF.Abs(vertexHeights[x, z] - target) > 0.0001f)
				{
					vertexHeights[x, z] = target;
					changedHeights++;
				}
			}
		}

		int changedCells = 0;
		for (int z = 0; z < depth; z++)
		{
			float worldZ = -halfDepth + (z + 0.5f) * options.QuadSize;
			for (int x = 0; x < width; x++)
			{
				float worldX = -halfWidth + (x + 0.5f) * options.QuadSize;
				float distance = MathF.Sqrt((worldX - centerX) * (worldX - centerX) + (worldZ - centerZ) * (worldZ - centerZ));
				if (distance > coverageRadius) continue;

				var cell = new TerrainCell(
					vertexHeights[x, z],
					vertexHeights[x + 1, z],
					vertexHeights[x + 1, z + 1],
					vertexHeights[x, z + 1],
					WaterType.None,
					0,
					0f);
				cells[x, z] = cell;
				pathing[x, z] = 44;
				changedCells++;
			}
		}

		// Splat maps are per terrain vertex. Copy the reference land splat into the island.
		int splatWidth;
		int splatDepth;
		string[]? groundColors = null;
		string[]? cliffColors = null;
		if (MapTerrainFiles.TryReadSplatIndices(folder, MapTerrainFiles.SplatPrefix, out int groundWidth, out int groundDepth) != null && groundWidth > 0 && groundDepth > 0)
		{
			splatWidth = groundWidth;
			splatDepth = groundDepth;
			groundColors = MapTerrainFiles.ReadSplat(folder, MapTerrainFiles.SplatPrefix, splatWidth, splatDepth);
			cliffColors = MapTerrainFiles.ReadSplat(folder, MapTerrainFiles.CliffSplatPrefix, splatWidth, splatDepth);
			if (groundColors != null && cliffColors != null)
			{
				float refWorldX = options.ReferenceX ?? (-halfWidth + (refCellX + 0.5f) * options.QuadSize);
				float refWorldZ = options.ReferenceZ ?? (-halfDepth + (refCellZ + 0.5f) * options.QuadSize);
				int refNodeX = Math.Clamp((int)MathF.Round((refWorldX + halfWidth) / options.QuadSize), 0, splatWidth - 1);
				int refNodeZ = Math.Clamp((int)MathF.Round((refWorldZ + halfDepth) / options.QuadSize), 0, splatDepth - 1);
				TerrainSplatWeights refGround = TerrainSplatWeights.Deserialize(groundColors[refNodeZ * splatWidth + refNodeX]);
				TerrainSplatWeights refCliff = TerrainSplatWeights.Deserialize(cliffColors[refNodeZ * splatWidth + refNodeX]);

				for (int z = 0; z < splatDepth; z++)
				{
					float worldZ = -halfDepth + z * options.QuadSize;
					for (int x = 0; x < splatWidth; x++)
					{
						float worldX = -halfWidth + x * options.QuadSize;
						float distance = MathF.Sqrt((worldX - centerX) * (worldX - centerX) + (worldZ - centerZ) * (worldZ - centerZ));
						if (distance >= options.Radius) continue;

						int index = z * splatWidth + x;
						groundColors[index] = refGround.Serialize();
						cliffColors[index] = refCliff.Serialize();
					}
				}
			}
		}
		else
		{
			splatWidth = 0;
			splatDepth = 0;
		}

		string backupDirectory = options.Backup ?? Path.Combine(Path.GetTempPath(), "herobackup", "island-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
		Directory.CreateDirectory(backupDirectory);
		foreach (string fileName in MapTerrainFiles.TerrainDataFileNames)
		{
			string source = Path.Combine(folder, fileName);
			if (File.Exists(source)) File.Copy(source, Path.Combine(backupDirectory, fileName), true);
		}

		if (File.Exists(terrainJsonPath))
		{
			File.Copy(terrainJsonPath, Path.Combine(backupDirectory, "terrain.json"), true);
		}

		MapTerrainFiles.WriteHeightsAndWater(folder, width, depth, cells);
		MapTerrainFiles.WritePathing(folder, width, depth, pathing, WaterType.None);
		if (groundColors != null && splatWidth > 0 && splatDepth > 0)
		{
			MapTerrainFiles.WriteSplat(folder, MapTerrainFiles.SplatPrefix, splatWidth, splatDepth, groundColors);
		}

		if (cliffColors != null && splatWidth > 0 && splatDepth > 0)
		{
			MapTerrainFiles.WriteSplat(folder, MapTerrainFiles.CliffSplatPrefix, splatWidth, splatDepth, cliffColors);
		}

		string reportPath = options.Report ?? Path.Combine(backupDirectory, "island-report.json");
		string? reportDirectory = Path.GetDirectoryName(Path.GetFullPath(reportPath));
		if (!string.IsNullOrEmpty(reportDirectory)) Directory.CreateDirectory(reportDirectory);

		var report = new
		{
			map = folder,
			center = new { x = centerX, z = centerZ },
			radiusMeters = options.Radius,
			coverageRadiusMeters = coverageRadius,
			flatRadiusMeters = options.FlatRadius,
			quadSize = options.QuadSize,
			radiusCells = options.Radius / options.QuadSize,
			islandHeight,
			shoreHeight = options.ShoreHeight,
			reference = new
			{
				cellX = refCellX,
				cellZ = refCellZ,
				height = referenceHeight,
				worldX = -halfWidth + (refCellX + 0.5f) * options.QuadSize,
				worldZ = -halfDepth + (refCellZ + 0.5f) * options.QuadSize
			},
			changedVertices = changedHeights,
			changedCells,
			splatWidth,
			splatDepth,
			backup = backupDirectory
		};
		File.WriteAllText(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
		Console.WriteLine($"island: {changedCells} cells, {changedHeights} vertices, height {islandHeight:0.##} m, center ({centerX:0.##},{centerZ:0.##}), radius {options.Radius:0.##} m ({options.Radius / options.QuadSize:0.##} cells)");
		Console.WriteLine($"backup: {backupDirectory}");
		Console.WriteLine($"report: {reportPath}");
		return 0;
	}

	private static void AddVertex(float[,] heights, int[,] counts, int x, int z, float height)
	{
		heights[x, z] += height;
		counts[x, z]++;
	}
}
