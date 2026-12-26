using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Blake3;
using Realm.Ecs.Components.Terrain;
using Realm.MapGeneration;
using Realm.Shared;
using Realm.Shared.Metadata;
using Realm.Shared.Terrain;

namespace Realm.Tools.Cli;

public static class MapThemeGenerator
{
	private const float BaseLandHeight = 0.9f;
	private const float WaterSurfaceHeight = 0.25f;
	private const float QuadSize = 2f;
	private const int MaxProps = 900;

	private static readonly string[] SkippedDirectories = { "bin", "obj", ".git", ".godot", ".sidecarcache", ".vs" };

	private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

	private sealed record PropInfo(string FileName, string BaseName, string Category, string Path);

	private sealed record PropTemplate(string TemplateId, string FileName, string SourcePath, bool IsResource);

	public static int ListStyles(MapGenerationOptions options)
	{
		string? pack = ResolvePackFolder(options.PackPath);
		if (pack == null)
		{
			Console.Error.WriteLine("Could not find the Asset_Pack folder. Pass --pack <folder>.");
			return 1;
		}

		string texturesFolder = Path.Combine(pack, "Assets", "textures");
		if (!Directory.Exists(texturesFolder))
		{
			Console.Error.WriteLine($"No textures folder in {pack}.");
			return 1;
		}

		var groups = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		foreach (string file in Directory.EnumerateFiles(texturesFolder, "*.rtex"))
		{
			string name = Path.GetFileNameWithoutExtension(file);
			string[] parts = name.Split('_');
			if (parts.Length < 3)
			{
				continue;
			}

			for (int take = 2; take <= Math.Min(3, parts.Length - 1); take++)
			{
				string prefix = string.Join('_', parts.Take(take));
				groups.TryGetValue(prefix, out int current);
				groups[prefix] = current + 1;
			}
		}

		foreach (var pair in groups.Where(pair => pair.Value >= 3).OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key))
		{
			Console.WriteLine($"{pair.Key} ({pair.Value} textures)");
		}

		Console.WriteLine($"Pack: {pack}");
		return 0;
	}

	public static int Generate(MapGenerationOptions options)
	{
		string? pack = ResolvePackFolder(options.PackPath);
		if (pack == null)
		{
			Console.Error.WriteLine("Could not find the Asset_Pack folder. Pass --pack <folder>.");
			return 1;
		}

		string templateFolder = options.Template ?? ResolveTemplateFolder();
		if (!Directory.Exists(templateFolder) || !File.Exists(Path.Combine(templateFolder, "metadata.json")))
		{
			Console.Error.WriteLine($"Template folder '{templateFolder}' is not a map folder.");
			return 1;
		}

		string style = (options.Style ?? string.Empty).Trim();
		if (string.IsNullOrEmpty(style))
		{
			Console.Error.WriteLine("Pass --style <name>. Run 'mapgen styles' to list the styles in the pack.");
			return 1;
		}

		string layout = (options.Layout ?? "symmetry").Trim().ToLowerInvariant();
		string[] layouts = { "symmetry", "elevation", "winding", "labyrinth", "grid", "islands" };
		if (!layouts.Contains(layout))
		{
			Console.Error.WriteLine($"Unknown layout '{layout}'. Use one of: {string.Join(", ", layouts)}.");
			return 1;
		}

		int width = Math.Clamp(options.Width, 32, 512);
		int depth = Math.Clamp(options.Depth, 32, 512);
		int players = options.Players is 4 ? 4 : 2;
		int seed = options.Seed != 0 ? options.Seed : (int)(DateTime.UtcNow.Ticks & 0x7fffffff);
		string mapName = string.IsNullOrWhiteSpace(options.Name) ? "Generated Map" : options.Name!.Trim();
		string outputFolder = options.Output ?? Path.Combine(Directory.GetCurrentDirectory(), "GeneratedMap");

		try
		{
			return Build(options, pack, templateFolder, style, layout, width, depth, players, seed, mapName, outputFolder);
		}
		catch (Exception exception)
		{
			Console.Error.WriteLine($"Terrain generation failed: {exception.Message}");
			return 1;
		}
	}

	private static int Build(MapGenerationOptions options, string pack, string templateFolder, string style, string layout,
		int width, int depth, int players, int seed, string mapName, string outputFolder)
	{
		List<string> styleTextures = SelectTextures(pack, style, seed);
		if (styleTextures.Count < 4)
		{
			Console.Error.WriteLine($"Style '{style}' matched only {styleTextures.Count} textures in the pack. Run 'mapgen styles' to list the available styles.");
			return 1;
		}

		TextureSet textures = PickSwatches(styleTextures, seed);

		// Props.
		List<PropInfo> packModels = FindModels(pack);
		PropSelection propSelection = SelectProps(packModels, style, seed);

		// Terrain.
		var builder = new TerrainBuilder(width, depth, layout, seed, players);
		builder.Generate();
		GeneratedWorld world = builder.World;

		// Write folder, copying the template first.
		PrepareOutput(outputFolder, templateFolder);

		string textureDir = Path.Combine(outputFolder, "Assets", "textures");
		string resourceDir = Path.Combine(outputFolder, "Assets", "models", "resources");
		string propDir = Path.Combine(outputFolder, "Assets", "models", "props");
		foreach (string dir in new[] { textureDir, resourceDir, propDir })
		{
			Directory.CreateDirectory(dir);
		}

		foreach (string stale in Directory.EnumerateFiles(textureDir, "*.rtex").ToArray()) File.Delete(stale);
		foreach (string stale in Directory.EnumerateFiles(resourceDir, "*.rmesh").ToArray()) File.Delete(stale);
		foreach (string stale in Directory.EnumerateFiles(propDir, "*.rmesh").ToArray()) File.Delete(stale);

		var textureFiles = new List<string>();
		foreach (string source in textures.Files)
		{
			string fileName = Path.GetFileName(source);
			File.Copy(source, Path.Combine(textureDir, fileName), true);
			textureFiles.Add(fileName);
		}

		var modelFiles = new List<string>();
		var templateEntries = new List<PropTemplate>();
		foreach (PropTemplate template in propSelection.Templates)
		{
			string destinationDir = template.IsResource ? resourceDir : propDir;
			File.Copy(template.SourcePath, Path.Combine(destinationDir, template.FileName), true);
			if (!modelFiles.Contains(template.FileName, StringComparer.OrdinalIgnoreCase))
			{
				modelFiles.Add(template.FileName);
			}

			templateEntries.Add(template);
		}

		// Skybox.
		string skybox = SelectSkybox(pack, style);
		string? skyboxFileName = null;
		if (skybox != null)
		{
			string skyboxDir = Path.Combine(outputFolder, "Assets", "skyboxes");
			Directory.CreateDirectory(skyboxDir);
			skyboxFileName = Path.GetFileName(skybox);
			File.Copy(skybox, Path.Combine(skyboxDir, skyboxFileName), true);
		}

		// Place props.
		var placedProps = PlaceProps(world, textures, propSelection, width, depth, seed);

		AssignSplats(world, textures, width, depth, seed);

		var terrain = new ReconstructedTerrain
		{
			Width = width,
			Depth = depth,
			QuadSize = QuadSize,
			TierHeight = 1f,
			VertexHeights = world.VertexHeights,
			CellHeights = world.CellHeights,
			WaterSurfaceHeights = world.WaterSurfaceHeights,
			WaterModes = world.WaterModes,
			WaterProfileIndices = world.WaterProfileIndices,
			SplatIndices = world.SplatIndices,
			CliffSplatIndices = world.CliffSplatIndices,
			PathingCodes = world.PathingCodes
		};

		foreach (PlacedProp placed in placedProps)
		{
			terrain.Props.Add(new GeneratedProp(placed.TemplateId, PropCatalogEntry.Classify(placed.TemplateId, placed.TemplateId),
				placed.X, placed.Y, placed.Z, placed.RotationY, placed.Scale));
		}

		MapSaveData saveData = MapFolderTerrainWriter.CreateSaveData(terrain, mapName);
		if (skyboxFileName != null)
		{
			saveData.SkyboxPath = $"Assets/skyboxes/{skyboxFileName}";
		}

		saveData.Coordinates = world.Coordinates;
		saveData.SpawnAnchors = world.SpawnAnchors;
		MapFolderTerrainWriter.WriteSaveData(outputFolder, saveData);
		MapFolderTerrainWriter.WriteTerrainImages(outputFolder, terrain);

		// Metadata.
		UpdateMetadata(templateFolder, outputFolder, mapName, width, depth, players, textures, templateEntries);

		// Manifest.
		UpdateManifest(templateFolder, outputFolder, mapName, textureFiles, modelFiles, skyboxFileName);

		// Minimap preview.
		string previewPath = Path.Combine(outputFolder, "generated_minimap.png");
		MinimapRenderer.SaveFolder(outputFolder, previewPath, new MinimapRenderOptions { Resolution = 512 });

		Console.WriteLine($"Generated {mapName}: {width}x{depth}, layout={layout}, style={style}, seed={seed}, players={players}");
		Console.WriteLine($"Textures: {string.Join(", ", textureFiles)}");
		Console.WriteLine($"Models: {string.Join(", ", modelFiles)}");
		Console.WriteLine($"Props placed: {placedProps.Count}");
		Console.WriteLine($"Generated minimap: {previewPath}");
		Console.WriteLine($"GENERATED_MAP_FOLDER={outputFolder}");
		return 0;
	}

	private static void PrepareOutput(string outputFolder, string templateFolder)
	{
		// Replace an existing generated map folder but never touch an unrelated non-empty folder.
		if (Directory.Exists(outputFolder))
		{
			string metadata = Path.Combine(outputFolder, "metadata.json");
			if (File.Exists(metadata))
			{
				Directory.Delete(outputFolder, true);
			}
			else if (Directory.EnumerateFileSystemEntries(outputFolder).Any())
			{
				throw new InvalidOperationException($"The output folder '{outputFolder}' is not empty and is not a map folder.");
			}
		}

		CopyDirectory(templateFolder, outputFolder);
		string preview = Path.Combine(outputFolder, "generated_minimap.png");
		if (File.Exists(preview)) File.Delete(preview);
	}

	private static void CopyDirectory(string sourceFolder, string destinationFolder)
	{
		Directory.CreateDirectory(destinationFolder);
		foreach (string file in Directory.EnumerateFiles(sourceFolder))
		{
			File.Copy(file, Path.Combine(destinationFolder, Path.GetFileName(file)), true);
		}

		foreach (string directory in Directory.EnumerateDirectories(sourceFolder))
		{
			string name = Path.GetFileName(directory);
			if (SkippedDirectories.Contains(name, StringComparer.OrdinalIgnoreCase))
			{
				continue;
			}

			CopyDirectory(directory, Path.Combine(destinationFolder, name));
		}
	}

	private static string? ResolvePackFolder(string? explicitPath)
	{
		var candidates = new List<string>();
		if (!string.IsNullOrWhiteSpace(explicitPath)) candidates.Add(explicitPath!);
		string? env = Environment.GetEnvironmentVariable("REALM_ASSET_PACK");
		if (!string.IsNullOrWhiteSpace(env)) candidates.Add(env!);
		candidates.Add(@"D:\Realm_Asset_Generation\Asset_Pack");
		candidates.Add(@"C:\Program Files (x86)\Steam\steamapps\workshop\content\5537420\3861388872");
		candidates.Add(@"C:\Program Files\Steam\steamapps\workshop\content\5537420\3861388872");
		foreach (string candidate in candidates)
		{
			if (Directory.Exists(Path.Combine(candidate, "Assets", "textures")))
			{
				return candidate;
			}
		}

		return null;
	}

	private static string ResolveTemplateFolder()
	{
		string local = Path.Combine(Directory.GetCurrentDirectory(), "MapTemplate");
		if (Directory.Exists(local)) return local;
		string repo = @"D:\git\realm\Realm\MapTemplate";
		if (Directory.Exists(repo)) return repo;
		string beside = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "MapTemplate"));
		return beside;
	}

	private static List<string> SelectTextures(string pack, string style, int seed)
	{
		string folder = Path.Combine(pack, "Assets", "textures");
		string normalized = style.Replace(' ', '_').ToLowerInvariant();
		var all = Directory.EnumerateFiles(folder, "*.rtex").Select(Path.GetFileName).Where(name => name != null).Select(name => name!).ToList();
		var matches = all.Where(name => name.StartsWith(normalized + "_", StringComparison.OrdinalIgnoreCase) || name.StartsWith(normalized + ".", StringComparison.OrdinalIgnoreCase)).ToList();
		if (matches.Count < 4)
		{
			matches = all.Where(name => name.Contains(normalized, StringComparison.OrdinalIgnoreCase)).ToList();
		}

		matches.Sort(StringComparer.OrdinalIgnoreCase);
		return matches.Select(name => Path.Combine(folder, name)).ToList();
	}

	private sealed class TextureSet
	{
		public List<string> Files { get; } = new();
		public List<string> Names { get; } = new();
		public int Ground0 { get; set; }
		public int Ground1 { get; set; }
		public int Ground2 { get; set; }
		public int PathAccent { get; set; }
		public int Rock { get; set; }
		public int Cliff { get; set; }
	}

	private static TextureSet PickSwatches(List<string> files, int seed)
	{
		var random = new Random(seed ^ 0x51ed270b);
		var scored = new List<(string File, string Name, int Ground, int Rock, int Path)>();
		foreach (string file in files)
		{
			string name = Path.GetFileNameWithoutExtension(file);
			string lower = name.ToLowerInvariant();
			int rock = Score(lower, "rock", "stone", "granite", "cliff", "basalt", "slate", "crag", "boulder", "shale", "obsidian");
			int path = Score(lower, "path", "cobble", "tile", "brick", "road", "street", "plaza", "paved", "bridge", "floor", "plank");
			int ground = Score(lower, "grass", "moss", "soil", "dirt", "sand", "mud", "snow", "ash", "earth", "dust", "silt", "clay", "leaf", "grit", "gravel", "swamp", "turf", "bog", "frost", "scrub", "peat", "loam", "meadow", "field");
			scored.Add((file, name, ground, rock, path));
		}

		// Deterministically shuffle within score bands.
		List<(string File, string Name, int Ground, int Rock, int Path)> Shuffle(List<(string File, string Name, int Ground, int Rock, int Path)> list)
		{
			var copy = list.ToList();
			for (int index = copy.Count - 1; index > 0; index--)
			{
				int swap = random.Next(index + 1);
				(copy[index], copy[swap]) = (copy[swap], copy[index]);
			}

			return copy;
		}

		var set = new TextureSet();
		var chosen = new List<(string File, string Name)>();
		void Add(string file, string name)
		{
			if (chosen.Any(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return;
			chosen.Add((file, name));
			set.Files.Add(Path.Combine(Path.GetDirectoryName(files[0])!, file));
			set.Names.Add(name);
		}

		var groundPool = Shuffle(scored.Where(item => item.Ground > 0).OrderByDescending(item => item.Ground).ToList());
		if (groundPool.Count == 0) groundPool = Shuffle(scored);
		foreach (var item in groundPool.Take(3)) Add(Path.GetFileName(item.File), item.Name);

		var pathPool = Shuffle(scored.Where(item => item.Path > 0).OrderByDescending(item => item.Path).ToList());
		if (pathPool.Count > 0) Add(Path.GetFileName(pathPool[0].File), pathPool[0].Name);

		var rockPool = Shuffle(scored.Where(item => item.Rock > 0).OrderByDescending(item => item.Rock).ToList());
		if (rockPool.Count == 0) rockPool = Shuffle(scored.Where(item => !chosen.Any(c => c.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase))).ToList());
		foreach (var item in rockPool.Where(item => !chosen.Any(c => c.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase))).Take(2))
		{
			Add(Path.GetFileName(item.File), item.Name);
		}

		if (chosen.Count < 4)
		{
			foreach (var item in Shuffle(scored))
			{
				if (chosen.Count >= 4) break;
				Add(Path.GetFileName(item.File), item.Name);
			}
		}

		// Swatch assignments.
		set.Ground0 = 0;
		set.Ground1 = chosen.Count > 1 ? 1 : 0;
		set.Ground2 = chosen.Count > 2 ? 2 : set.Ground1;
		set.PathAccent = chosen.Count > 3 ? FindIndex(set.Names, pathPool.FirstOrDefault().Name, 3) : set.Ground0;
		set.Rock = chosen.Count > 4 ? FindIndex(set.Names, rockPool.FirstOrDefault().Name, 4) : set.Ground2;
		set.Cliff = chosen.Count > 5 ? 5 : set.Rock;
		return set;
	}

	private static int FindIndex(List<string> names, string? wanted, int fallback)
	{
		if (!string.IsNullOrEmpty(wanted))
		{
			int index = names.FindIndex(name => name.Equals(wanted, StringComparison.OrdinalIgnoreCase));
			if (index >= 0) return index;
		}

		return Math.Min(fallback, names.Count - 1);
	}

	private static int Score(string text, params string[] keywords)
	{
		int score = 0;
		foreach (string keyword in keywords)
		{
			if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase)) score++;
		}

		return score;
	}

	private static List<PropInfo> FindModels(string pack)
	{
		var models = new List<PropInfo>();
		string modelsRoot = Path.Combine(pack, "Assets", "models");
		if (!Directory.Exists(modelsRoot)) return models;

		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		string[] folders = { "Props", "Environment", "resources", "Resources", "props" };
		foreach (string folderName in folders)
		{
			string folder = Path.Combine(modelsRoot, folderName);
			if (!Directory.Exists(folder)) continue;
			foreach (string file in Directory.EnumerateFiles(folder, "*.rmesh"))
			{
				string fileName = Path.GetFileName(file);
				if (!seen.Add(fileName)) continue;
				string baseName = Sanitize(Path.GetFileNameWithoutExtension(fileName));
				string lower = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
				string category = ClassifyModel(lower);
				models.Add(new PropInfo(fileName, baseName, category, file));
			}
		}

		return models;
	}

	private static string ClassifyModel(string lower)
	{
		if (Score(lower, "tree", "pine", "palm", "bush", "shrub", "fern", "mushroom", "cactus", "flower", "plant", "grass_tuft", "bamboo", "reed", "vine", "bonsai", "birch", "willow", "maple", "oak") > 0)
		{
			return "tree";
		}

		if (Score(lower, "rock", "boulder", "crystal", "cliff", "crag", "spire", "geode", "ore", "stone_pile") > 0)
		{
			return "rock";
		}

		if (Score(lower, "ruin", "pillar", "arch", "statue", "altar", "shrine", "monument", "tower", "wall", "gate", "pedestal", "lantern", "fence", "tomb", "column", "obelisk", "barrel", "crate", "banner", "spike", "tent", "camp", "bridge", "well", "cart", "scaffold", "anvil", "forge", "totem") > 0)
		{
			return "structure";
		}

		return "other";
	}

	private static readonly Dictionary<string, string[]> StyleModelKeywords = new(StringComparer.OrdinalIgnoreCase)
	{
		["frozen"] = new[] { "ice", "snow", "frost", "frozen", "pine", "crystal" },
		["tundra"] = new[] { "ice", "snow", "frost", "pine", "crystal", "dead" },
		["volcanic"] = new[] { "lava", "volcanic", "magma", "obsidian", "fire", "charred", "scorched", "ember", "crystal", "burning" },
		["magma"] = new[] { "lava", "magma", "obsidian", "fire", "crystal", "ember" },
		["molten"] = new[] { "lava", "magma", "obsidian", "fire", "crystal", "ember" },
		["scorched"] = new[] { "dead", "burning", "charred", "skull", "bone", "crystal", "rock" },
		["crystal"] = new[] { "crystal", "amethyst", "arcane", "shard", "gem", "spire" },
		["caverns"] = new[] { "crystal", "cave", "mushroom", "rock", "stalagmite" },
		["neon"] = new[] { "cyber", "neon", "tech", "metal", "machine", "solar", "holo", "crystal", "tower" },
		["biotech"] = new[] { "lab", "tech", "metal", "machine", "crystal", "solar", "vial", "alchemical" },
		["iron"] = new[] { "iron", "metal", "forge", "anvil", "crate", "barrel", "tower", "crystal" },
		["jungle"] = new[] { "jungle", "palm", "fern", "tree", "vine", "banana", "temple", "ruin", "mushroom" },
		["mangrove"] = new[] { "palm", "tree", "fern", "mushroom", "swamp", "cattail", "ruin" },
		["fungal"] = new[] { "mushroom", "fungus", "tree", "bush", "spore", "crystal" },
		["marsh"] = new[] { "palm", "cattail", "reed", "mushroom", "tree", "ruin" },
		["ancient"] = new[] { "ruin", "temple", "stone", "pillar", "arch", "statue", "tree", "moss" },
		["sunken"] = new[] { "ruin", "coral", "shell", "statue", "pillar", "arch", "crystal" },
		["ruins"] = new[] { "ruin", "temple", "pillar", "arch", "statue", "column" },
		["overgrown"] = new[] { "ruin", "tree", "fern", "vine", "moss", "bush" },
		["whispering"] = new[] { "tree", "pine", "birch", "bush", "shrub", "flower", "mushroom", "rock" },
		["mystic"] = new[] { "tree", "crystal", "altar", "shrine", "lantern", "flower", "mushroom", "moss" },
		["dusty"] = new[] { "cactus", "dead", "bone", "skull", "rock", "ruin", "crystal" },
		["desert"] = new[] { "cactus", "palm", "dead", "bone", "skull", "rock", "ruin" },
		["wastes"] = new[] { "dead", "skull", "bone", "charred", "crystal", "rock", "ruin" },
		["petrified"] = new[] { "dead", "tree", "stump", "rock", "ruin", "crystal" },
		["floating"] = new[] { "crystal", "rock", "tree", "ruin", "shrine" },
		["abyssal"] = new[] { "coral", "shell", "crystal", "rock", "ruin", "statue" },
		["submerged"] = new[] { "coral", "shell", "crystal", "ruin", "statue", "arch" },
		["bioluminescent"] = new[] { "mushroom", "crystal", "flower", "fern", "tree", "bush" },
		["deep"] = new[] { "coral", "shell", "crystal", "rock", "ruin" }
	};

	private sealed class PropSelection
	{
		public List<PropTemplate> Templates { get; } = new();
		public List<PropTemplate> Trees { get; } = new();
		public List<PropTemplate> Rocks { get; } = new();
		public List<PropTemplate> Structures { get; } = new();
	}

	private static PropSelection SelectProps(List<PropInfo> models, string style, int seed)
	{
		var random = new Random(seed ^ 0x2545f491);
		string normalized = style.Replace(' ', '_').ToLowerInvariant();
		var keywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var pair in StyleModelKeywords)
		{
			if (normalized.Contains(pair.Key, StringComparison.OrdinalIgnoreCase))
			{
				foreach (string keyword in pair.Value) keywords.Add(keyword);
			}
		}

		foreach (string part in normalized.Split('_', StringSplitOptions.RemoveEmptyEntries))
		{
			keywords.Add(part);
		}

		int MatchScore(PropInfo info)
		{
			string lower = Path.GetFileNameWithoutExtension(info.FileName).ToLowerInvariant();
			int score = 0;
			foreach (string keyword in keywords)
			{
				if (keyword.Length >= 3 && lower.Contains(keyword, StringComparison.OrdinalIgnoreCase)) score += 2;
			}

			return score;
		}

		List<PropInfo> Pick(string category, int count)
		{
			var pool = models.Where(model => model.Category == category).ToList();
			var ordered = pool.OrderByDescending(MatchScore).ThenBy(_ => random.Next()).ToList();
			return ordered.Take(count).ToList();
		}

		var selection = new PropSelection();
		var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		void Add(PropInfo info, bool isResource, float scale)
		{
			if (!used.Add(info.BaseName)) return;
			string prefix = isResource ? "resource" : "prop";
			var template = new PropTemplate($"{prefix}/{info.BaseName}", info.FileName, info.Path, isResource);
			selection.Templates.Add(template);
			if (isResource) selection.Trees.Add(template);
			else if (info.Category == "tree") selection.Trees.Add(template);
			else if (info.Category == "rock") selection.Rocks.Add(template);
			else selection.Structures.Add(template);
		}

		// Trees are resource nodes so they can be harvested.
		foreach (PropInfo tree in Pick("tree", 5)) Add(tree, true, 2.2f);
		foreach (PropInfo rock in Pick("rock", 4)) Add(rock, false, 1.3f);
		foreach (PropInfo structure in Pick("structure", 5)) Add(structure, false, 1.25f);
		foreach (PropInfo other in Pick("other", 2)) Add(other, false, 1.1f);

		if (selection.Trees.Count == 0 && models.Count > 0)
		{
			foreach (PropInfo fallback in models.Take(3)) Add(fallback, true, 2f);
		}

		if (selection.Templates.Count == 0)
		{
			throw new InvalidOperationException("The Asset_Pack has no usable .rmesh models for props.");
		}

		return selection;
	}

	private static string? SelectSkybox(string pack, string style)
	{
		string folder = Path.Combine(pack, "Assets", "skyboxes");
		if (!Directory.Exists(folder)) return null;
		string normalized = style.ToLowerInvariant();
		string wanted = "storm_crag";
		if (normalized.Contains("frozen") || normalized.Contains("tundra")) wanted = "frozen_reach";
		else if (normalized.Contains("volcanic") || normalized.Contains("magma") || normalized.Contains("molten") || normalized.Contains("scorched")) wanted = "ash_wastes";
		else if (normalized.Contains("crystal") || normalized.Contains("cavern") || normalized.Contains("bioluminescent")) wanted = "crystal_caves";
		else if (normalized.Contains("jungle") || normalized.Contains("mystic") || normalized.Contains("whispering") || normalized.Contains("whispering_woods") || normalized.Contains("mangrove") || normalized.Contains("marsh")) wanted = "emerald_valley";
		else if (normalized.Contains("neon") || normalized.Contains("biotech") || normalized.Contains("iron")) wanted = "iron_citadel";
		else if (normalized.Contains("fungal") || normalized.Contains("abyssal") || normalized.Contains("swamp")) wanted = "venom_swamp";
		else if (normalized.Contains("dusty") || normalized.Contains("desert") || normalized.Contains("petrified") || normalized.Contains("wastes")) wanted = "dragon_spine";
		else if (normalized.Contains("sunken") || normalized.Contains("submerged") || normalized.Contains("deep") || normalized.Contains("floating")) wanted = "hidden_hollow";

		string candidate = Path.Combine(folder, wanted + ".rtex");
		if (File.Exists(candidate)) return candidate;
		string? fallback = Directory.EnumerateFiles(folder, "*.rtex").OrderBy(path => path).FirstOrDefault();
		return fallback;
	}

	private sealed record PlacedProp(string TemplateId, float X, float Y, float Z, float RotationY, float Scale);

	private static void AssignSplats(GeneratedWorld world, TextureSet textures, int width, int depth, int seed)
	{
		for (int z = 0; z <= depth; z++)
		{
			for (int x = 0; x <= width; x++)
			{
				int cx = Math.Clamp(x, 0, width - 1);
				int cz = Math.Clamp(z, 0, depth - 1);
				int cell = cz * width + cx;
				float height = world.CellHeights[cell];
				float slope = 0f;
				for (int dz = -1; dz <= 0; dz++)
				{
					for (int dx = -1; dx <= 0; dx++)
					{
						int nx = Math.Clamp(cx + dx, 0, width - 1);
						int nz = Math.Clamp(cz + dz, 0, depth - 1);
						slope = MathF.Max(slope, MathF.Abs(height - world.CellHeights[nz * width + nx]));
					}
				}

				int swatch;
				if (world.WaterModes[cell] > 0)
				{
					swatch = textures.Ground2;
				}
				else if ((world.PathingCodes[cell] & (byte)TerrainPathingFlags.Ground) == 0 || height > BaseLandHeight + 1.5f || slope > 0.8f)
				{
					swatch = textures.Rock;
				}
				else if (world.PathMask[cell] && textures.PathAccent != textures.Ground0)
				{
					swatch = Noise(x, z, seed + 301) > 0.25f ? textures.PathAccent : textures.Ground0;
				}
				else
				{
					float blend = Fbm(x, z, 0.09f, 3, seed + 401);
					if (blend < 0.4f) swatch = textures.Ground0;
					else if (blend < 0.62f) swatch = textures.Ground1;
					else swatch = textures.Ground2;
				}

				int index = z * (width + 1) + x;
				world.SplatIndices[index] = swatch;
				world.CliffSplatIndices[index] = textures.Rock;
			}
		}
	}

	private static List<PlacedProp> PlaceProps(GeneratedWorld world, TextureSet textures, PropSelection selection,
		int width, int depth, int seed)
	{
		var random = new Random(seed ^ 0x6a09e667);
		var placed = new List<PlacedProp>();
		var occupied = new bool[width * depth];

		float WorldX(double cellX) => (float)((cellX - width * 0.5) * QuadSize);
		float WorldZ(double cellZ) => (float)((cellZ - depth * 0.5) * QuadSize);

		float HeightAt(int x, int z) => world.CellHeights[Math.Clamp(z, 0, depth - 1) * width + Math.Clamp(x, 0, width - 1)];

		bool IsFree(int x, int z, int radius)
		{
			for (int dz = -radius; dz <= radius; dz++)
			{
				for (int dx = -radius; dx <= radius; dx++)
				{
					int cx = x + dx;
					int cz = z + dz;
					if (cx < 0 || cz < 0 || cx >= width || cz >= depth) return false;
					if (occupied[cz * width + cx]) return false;
					if (world.WaterModes[cz * width + cx] > 0) return false;
					if ((world.PathingCodes[cz * width + cx] & (byte)TerrainPathingFlags.Ground) == 0) return false;
					if (world.PathMask[cz * width + cx]) return false;
				}
			}

			return true;
		}

		void Place(PropTemplate template, int x, int z, float scaleMin, float scaleMax)
		{
			int radius = template.IsResource ? 2 : 1;
			if (!IsFree(x, z, radius)) return;
			if (world.ReservedMask[z * width + x]) return;
			for (int dz = -radius; dz <= radius; dz++)
			{
				for (int dx = -radius; dx <= radius; dx++)
				{
					occupied[(z + dz) * width + (x + dx)] = true;
				}
			}

			float scale = scaleMin + (float)random.NextDouble() * (scaleMax - scaleMin);
			float xWorld = WorldX(x + 0.5);
			float zWorld = WorldZ(z + 0.5);
			float y = HeightAt(x, z) + 0.05f;
			float rotation = (float)(random.NextDouble() * 360.0);
			placed.Add(new PlacedProp(template.TemplateId, xWorld, y, zWorld, rotation, MathF.Round(scale, 3)));
		}

		// Trees in clumps.
		for (int z = 2; z < depth - 2; z++)
		{
			for (int x = 2; x < width - 2; x++)
			{
				if (placed.Count >= MaxProps) break;
				if (world.ReservedMask[z * width + x]) continue;
				if (world.WaterModes[z * width + x] > 0) continue;
				float cluster = Fbm(x, z, 0.09f, 3, seed + 101);
				float detail = Noise(x, z, seed + 211);
				float height = Math.Clamp((HeightAt(x, z) - BaseLandHeight) / 2.5f, 0f, 1f);
				float treeChance = (cluster - 0.52f) * 3.2f - height * 0.5f;
				if (treeChance <= 0f || detail > treeChance * 0.75f) continue;
				if (selection.Trees.Count == 0) continue;
				PropTemplate tree = selection.Trees[random.Next(selection.Trees.Count)];
				Place(tree, x, z, 0.8f, 1.3f);
			}
		}

		// Rocks on higher ground and near water.
		for (int z = 2; z < depth - 2; z++)
		{
			for (int x = 2; x < width - 2; x++)
			{
				if (placed.Count >= MaxProps) break;
				if (world.ReservedMask[z * width + x] || world.WaterModes[z * width + x] > 0) continue;
				if (selection.Rocks.Count == 0) break;
				float height = HeightAt(x, z);
				bool nearWater = world.NearWaterMask[z * width + x];
				float chance = (nearWater ? 0.012f : 0f) + (height > BaseLandHeight + 1.3f ? 0.02f : 0.002f);
				if (random.NextDouble() > chance) continue;
				PropTemplate rock = selection.Rocks[random.Next(selection.Rocks.Count)];
				Place(rock, x, z, 0.7f, 1.4f);
			}
		}

		// Structures: sparse, on flat land away from the middle of paths.
		for (int z = 3; z < depth - 3; z++)
		{
			for (int x = 3; x < width - 3; x++)
			{
				if (placed.Count >= MaxProps) break;
				if (world.ReservedMask[z * width + x] || world.WaterModes[z * width + x] > 0 || world.PathMask[z * width + x]) continue;
				if (selection.Structures.Count == 0) break;
				if (random.NextDouble() > 0.0025) continue;
				PropTemplate structure = selection.Structures[random.Next(selection.Structures.Count)];
				Place(structure, x, z, 0.85f, 1.25f);
			}
		}

		return placed;
	}

	private static void UpdateMetadata(string templateFolder, string outputFolder, string mapName, int width, int depth,
		int players, TextureSet textures, List<PropTemplate> templates)
	{
		string templatePath = Path.Combine(templateFolder, "metadata.json");
		JsonObject root = JsonNode.Parse(File.ReadAllText(templatePath), documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })!.AsObject();

		if (root["MapProperties"] is JsonObject properties)
		{
			properties["MapName"] = mapName;
			properties["MapDescription"] = $"Generated {width}x{depth} map for {players} players.";
			properties["MapWidth"] = width;
			properties["MapHeight"] = depth;
			properties["SuggestedPlayers"] = players.ToString();
			properties["PlayableWidth"] = width;
			properties["PlayableHeight"] = depth;
		}

		JsonObject? textureTemplate = null;
		if (root["textures"] is JsonObject oldTextures)
		{
			textureTemplate = oldTextures.FirstOrDefault().Value?.DeepClone().AsObject();
		}

		var newTextures = new JsonObject();
		for (int index = 0; index < textures.Names.Count; index++)
		{
			string name = textures.Names[index];
			JsonObject entry = textureTemplate != null ? textureTemplate.DeepClone().AsObject() : new JsonObject();
			entry["SwatchIndex"] = index;
			entry["ScaleFactor"] = 4.0f;
			entry["TexturePath"] = name + ".rtex";
			entry["Brightness"] = 1.0f;
			entry["NormalScale"] = 1.0f;
			entry["GrassBladeHeight"] = 0.0f;
			entry["TileMode"] = "Stochastic";
			entry["UvScale"] = 0.24f;
			entry["DefaultPathingCode"] = (int)(TerrainPathingFlags.Ground | TerrainPathingFlags.Buildable | TerrainPathingFlags.Flying);
			newTextures[$"terrain/{name}"] = entry;
		}

		root["textures"] = newTextures;

		JsonObject? resourceTemplate = null;
		JsonObject? propTemplate = null;
		if (root["Templates"] is JsonObject oldTemplates)
		{
			if (oldTemplates["Resources"] is JsonArray oldResources && oldResources.Count > 0) resourceTemplate = oldResources[0]?.DeepClone().AsObject();
			if (oldTemplates["Props"] is JsonArray oldProps && oldProps.Count > 0) propTemplate = oldProps[0]?.DeepClone().AsObject();
		}

		var resources = new JsonArray();
		var props = new JsonArray();
		var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (PropTemplate template in templates)
		{
			if (!usedIds.Add(template.TemplateId)) continue;
			JsonObject? source = template.IsResource ? resourceTemplate : propTemplate;
			JsonObject entry = source != null ? source.DeepClone().AsObject() : new JsonObject();
			bool isTree = template.IsResource;
			string displayName = Prettify(Path.GetFileNameWithoutExtension(template.FileName));
			entry["TemplateID"] = template.TemplateId;
			entry["Name"] = displayName;
			entry["Description"] = string.Empty;
			entry["ModelPath"] = template.FileName;
			entry["VisualMode"] = "Mesh";
			entry["Scale"] = isTree ? 2.2f : 1.25f;
			entry["YOffset"] = isTree ? 2.2f : 1.25f;
			entry["CollisionCircle"] = isTree ? 1.0f : 0.8f;
			entry["Brightness"] = 0.5f;
			entry["Tint"] = "#ffffff";
			entry["NormalizeLuminance"] = true;
			entry["IgnorePlayerColor"] = true;
			entry["DespillPlayerColor"] = false;
			entry["PathingType"] = 255;
			if (isTree) resources.Add(entry);
			else props.Add(entry);
		}

		if (root["Templates"] is JsonObject newTemplates)
		{
			newTemplates["Resources"] = resources;
			newTemplates["Props"] = props;
			newTemplates["Units"] = new JsonArray();
			newTemplates["Buildings"] = new JsonArray();
		}

		File.WriteAllText(Path.Combine(outputFolder, "metadata.json"), root.ToJsonString(WriteOptions));
	}

	private static string Prettify(string baseName)
	{
		string[] words = baseName.Replace('-', '_').Split('_', StringSplitOptions.RemoveEmptyEntries);
		return string.Join(' ', words.Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
	}

	private static string Sanitize(string baseName)
	{
		char[] chars = baseName.Trim().Select(character => char.IsLetterOrDigit(character) || character == '_' || character == '-' ? char.ToLowerInvariant(character) : '_').ToArray();
		string result = new string(chars);
		while (result.Contains("__", StringComparison.Ordinal)) result = result.Replace("__", "_", StringComparison.Ordinal);
		return result.Trim('_');
	}

	private static void UpdateManifest(string templateFolder, string outputFolder, string mapName, List<string> textureFiles,
		List<string> modelFiles, string? skyboxFileName)
	{
		string templatePath = Path.Combine(templateFolder, "manifest.json");
		JsonObject root = JsonNode.Parse(File.ReadAllText(templatePath))!.AsObject();
		root["MapName"] = mapName;
		if (root["Assets"] is not JsonObject assets)
		{
			assets = new JsonObject();
			root["Assets"] = assets;
		}

		var terrainAssets = new JsonObject();
		foreach (string file in textureFiles)
		{
			string path = Path.Combine(outputFolder, "Assets", "textures", file);
			terrainAssets[file] = HashFile(path);
		}

		var propAssets = new JsonObject();
		foreach (string file in modelFiles)
		{
			string resourcePath = Path.Combine(outputFolder, "Assets", "models", "resources", file);
			string propPath = Path.Combine(outputFolder, "Assets", "models", "props", file);
			string path = File.Exists(resourcePath) ? resourcePath : propPath;
			if (File.Exists(path)) propAssets[file] = HashFile(path);
		}

		assets["Terrain"] = terrainAssets;
		assets["Prop"] = propAssets;
		if (!string.IsNullOrEmpty(skyboxFileName))
		{
			string skyboxPath = Path.Combine(outputFolder, "Assets", "skyboxes", skyboxFileName!);
			if (File.Exists(skyboxPath))
			{
				var skyboxAssets = new JsonObject { [skyboxFileName!] = HashFile(skyboxPath) };
				assets["Skybox"] = skyboxAssets;
			}
		}

		File.WriteAllText(Path.Combine(outputFolder, "manifest.json"), root.ToJsonString(WriteOptions));
	}

	private static string HashFile(string path)
	{
		return RealmMetadataHelper.ComputeBlake3(File.ReadAllBytes(path), path);
	}

	// ---------- Noise ----------

	private static float Hash(int x, int z, int seed)
	{
		unchecked
		{
			uint h = (uint)(x * 374761393 + z * 668265263 + seed * 1274126177);
			h = (h ^ (h >> 13)) * 1274126177u;
			h ^= h >> 16;
			return (h & 0x00ffffff) / 16777216f;
		}
	}

	private static float Smooth(float t) => t * t * (3f - 2f * t);

	private static float Noise(float x, float z, int seed)
	{
		int xi = (int)MathF.Floor(x);
		int zi = (int)MathF.Floor(z);
		float xf = x - xi;
		float zf = z - zi;
		float u = Smooth(xf);
		float v = Smooth(zf);
		float a = Hash(xi, zi, seed);
		float b = Hash(xi + 1, zi, seed);
		float c = Hash(xi, zi + 1, seed);
		float d = Hash(xi + 1, zi + 1, seed);
		return a + (b - a) * u + (c - a) * v + (a - b - c + d) * u * v;
	}

	private static float Fbm(float x, float z, float frequency, int octaves, int seed)
	{
		float total = 0f;
		float amplitude = 1f;
		float norm = 0f;
		float fx = x * frequency;
		float fz = z * frequency;
		for (int octave = 0; octave < octaves; octave++)
		{
			total += Noise(fx, fz, seed + octave * 17) * amplitude;
			norm += amplitude;
			amplitude *= 0.5f;
			fx *= 2f;
			fz *= 2f;
		}

		return total / norm;
	}

	// ---------- World generation ----------

	private sealed class GeneratedWorld
	{
		public int Width;
		public int Depth;
		public float[] CellHeights = Array.Empty<float>();
		public float[] VertexHeights = Array.Empty<float>();
		public float[] WaterSurfaceHeights = Array.Empty<float>();
		public byte[] WaterModes = Array.Empty<byte>();
		public byte[] WaterProfileIndices = Array.Empty<byte>();
		public byte[] PathingCodes = Array.Empty<byte>();
		public int[] SplatIndices = Array.Empty<int>();
		public int[] CliffSplatIndices = Array.Empty<int>();
		public bool[] PathMask = Array.Empty<bool>();
		public bool[] ReservedMask = Array.Empty<bool>();
		public bool[] NearWaterMask = Array.Empty<bool>();
		public List<CoordinateSaveData> Coordinates = new();
		public List<SpawnAnchorSaveData> SpawnAnchors = new();
	}

	private sealed class TerrainBuilder
	{
		private readonly int _width;
		private readonly int _depth;
		private readonly string _layout;
		private readonly int _seed;
		private readonly int _players;
		private readonly List<(float X, float Z, float Radius)> _starts = new();
		private readonly List<List<(float X, float Z)>> _paths = new();
		private float[,] _heights;
		private bool[,] _water;
		private bool[,] _path;
		private bool[,] _blocked;
		private bool[,] _reserved;

		public GeneratedWorld World { get; private set; } = null!;

		public TerrainBuilder(int width, int depth, string layout, int seed, int players)
		{
			_width = width;
			_depth = depth;
			_layout = layout;
			_seed = seed;
			_players = players;
			_heights = new float[width, depth];
			_water = new bool[width, depth];
			_path = new bool[width, depth];
			_blocked = new bool[width, depth];
			_reserved = new bool[width, depth];
		}

		private float Cx(float fraction) => fraction * (_width - 1);
		private float Cz(float fraction) => fraction * (_depth - 1);

		public void Generate()
		{
			SetupStarts();
			switch (_layout)
			{
				case "elevation": GenerateElevation(); break;
				case "winding": GenerateWinding(); break;
				case "labyrinth": GenerateLabyrinth(); break;
				case "grid": GenerateGrid(); break;
				case "islands": GenerateIslands(); break;
				default: GenerateSymmetry(); break;
			}

			// Flatten start areas and paths.
			foreach ((float sx, float sz, float radius) in _starts)
			{
				for (int z = 0; z < _depth; z++)
				{
					for (int x = 0; x < _width; x++)
					{
						float dx = x - sx;
						float dz = z - sz;
						if (dx * dx + dz * dz > radius * radius) continue;
						_water[x, z] = false;
						_blocked[x, z] = false;
						_reserved[x, z] = true;
						float blend = Math.Clamp(1f - MathF.Sqrt(dx * dx + dz * dz) / radius, 0f, 1f);
						float target = BaseLandHeight + (float)(Hash(x, z, _seed + 9) - 0.5f) * 0.06f;
						_heights[x, z] = _heights[x, z] + (target - _heights[x, z]) * MathF.Min(1f, blend * 2.2f);
					}
				}
			}

			foreach (List<(float X, float Z)> polyline in _paths)
			{
				for (int index = 0; index + 1 < polyline.Count; index++)
				{
					CarvePath(polyline[index], polyline[index + 1], 2.6f);
				}
			}

			// Noise roughness on land.
			for (int z = 0; z < _depth; z++)
			{
				for (int x = 0; x < _width; x++)
				{
					if (_water[x, z] || _blocked[x, z] || _path[x, z] || _reserved[x, z]) continue;
					float n = (Fbm(x, z, 0.05f, 3, _seed + 31) - 0.5f) * 0.35f;
					_heights[x, z] = MathF.Max(BaseLandHeight - 0.1f, _heights[x, z] + n);
				}
			}

			Finish();
		}

		private void SetupStarts()
		{
			bool four = _players == 4 || _layout is "elevation" or "grid";
			if (four)
			{
				_starts.Add((Cx(0.13f), Cz(0.13f), 11f));
				_starts.Add((Cx(0.87f), Cz(0.13f), 11f));
				_starts.Add((Cx(0.13f), Cz(0.87f), 11f));
				_starts.Add((Cx(0.87f), Cz(0.87f), 11f));
			}
			else
			{
				_starts.Add((Cx(0.13f), Cz(0.13f), 12f));
				_starts.Add((Cx(0.87f), Cz(0.87f), 12f));
			}
		}

		private float BaseHeight(int x, int z)
		{
			return BaseLandHeight + (Fbm(x, z, 0.035f, 3, _seed) - 0.5f) * 0.5f;
		}

		private void Raise(int x, int z, float additive)
		{
			_heights[x, z] += additive;
		}

		private void AddWaterCircle(float cx, float cz, float radius, bool deepCenter = true)
		{
			for (int z = 0; z < _depth; z++)
			{
				for (int x = 0; x < _width; x++)
				{
					float dx = x - cx;
					float dz = z - cz;
					float dist = MathF.Sqrt(dx * dx + dz * dz);
					if (dist > radius) continue;
					if (_path[x, z] || _reserved[x, z]) continue;
					_water[x, z] = true;
					float depth = deepCenter ? Math.Clamp((radius - dist) / MathF.Max(1f, radius), 0f, 1f) : 0.2f;
					_heights[x, z] = BaseLandHeight - 0.6f - depth * 1.8f;
				}
			}
		}

		private void GenerateSymmetry()
		{
			// Point-symmetric terrain. Generate one noise field and fold it around the centre.
			var raw = new float[_width, _depth];
			for (int z = 0; z < _depth; z++)
			{
				for (int x = 0; x < _width; x++)
				{
					float n = Fbm(x, z, 0.045f, 4, _seed + 3);
					float ridge = MathF.Abs(Fbm(x, z, 0.025f, 2, _seed + 77) - 0.5f) * 2f;
					raw[x, z] = BaseLandHeight + (n - 0.45f) * 1.6f + ridge * 1.4f;
				}
			}

			for (int z = 0; z < _depth; z++)
			{
				for (int x = 0; x < _width; x++)
				{
					int mx = _width - 1 - x;
					int mz = _depth - 1 - z;
					_heights[x, z] = (raw[x, z] + raw[mx, mz]) * 0.5f;
				}
			}

			// Border ridges to frame the battlefield.
			for (int z = 0; z < _depth; z++)
			{
				for (int x = 0; x < _width; x++)
				{
					int edge = Math.Min(Math.Min(x, _width - 1 - x), Math.Min(z, _depth - 1 - z));
					if (edge < 8)
					{
						float gap = Noise(x, z, _seed + 55);
						if (gap > 0.35f) Raise(x, z, (8 - edge) * 0.35f);
					}
				}
			}

			float centerX = Cx(0.5f);
			float centerZ = Cz(0.5f);
			AddWaterCircle(centerX, centerZ, MathF.Min(_width, _depth) * 0.11f);
			AddWaterCircle(Cx(0.5f), Cz(0.15f), MathF.Min(_width, _depth) * 0.05f);
			AddWaterCircle(Cx(0.5f), Cz(0.85f), MathF.Min(_width, _depth) * 0.05f);

			// Two mirrored lanes around the centre lake.
			_paths.Add(new List<(float, float)>
			{
				(_starts[0].X, _starts[0].Z), (Cx(0.30f), Cz(0.46f)), (Cx(0.42f), Cz(0.30f)), (Cx(0.60f), Cz(0.34f)),
				(Cx(0.72f), Cz(0.52f)), (Cx(0.62f), Cz(0.70f)), (_starts[^1].X, _starts[^1].Z)
			});
		}

		private void GenerateElevation()
		{
			float centerX = Cx(0.5f);
			float centerZ = Cz(0.5f);
			float radius = MathF.Min(_width, _depth) * 0.5f;

			for (int z = 0; z < _depth; z++)
			{
				for (int x = 0; x < _width; x++)
				{
					float dx = x - centerX;
					float dz = z - centerZ;
					float dist = MathF.Sqrt(dx * dx + dz * dz) / radius;
					float plateau = Math.Clamp(1f - dist / 0.46f, 0f, 1f);
					float terrace = plateau > 0f ? 2.9f * MathF.Pow(plateau, 0.65f) : 0f;
					// Quantize into tiers so cliffs get sharp edges.
					terrace = MathF.Round(terrace * 1.4f) / 1.4f;
					_heights[x, z] = BaseHeight(x, z) + terrace;
				}
			}

			// Moat ring around the central plateau, open at four diagonal ramps.
			for (int z = 0; z < _depth; z++)
			{
				for (int x = 0; x < _width; x++)
				{
					float dx = x - centerX;
					float dz = z - centerZ;
					float dist = MathF.Sqrt(dx * dx + dz * dz) / radius;
					if (dist < 0.44f || dist > 0.54f) continue;
					float angle = MathF.Atan2(dz, dx);
					float rampAngle = MathF.Round(angle / (MathF.PI / 2f)) * (MathF.PI / 2f);
					if (MathF.Abs(AngleDelta(angle, rampAngle)) < 0.28f) continue;
					_water[x, z] = true;
					_heights[x, z] = BaseLandHeight - 0.8f;
				}
			}

			foreach ((float sx, float sz, float _) in _starts)
			{
				_paths.Add(new List<(float, float)> { (sx, sz), (centerX, centerZ) });
			}
		}

		private static float AngleDelta(float a, float b)
		{
			float delta = a - b;
			while (delta > MathF.PI) delta -= 2f * MathF.PI;
			while (delta < -MathF.PI) delta += 2f * MathF.PI;
			return delta;
		}

		private void GenerateWinding()
		{
			for (int z = 0; z < _depth; z++)
			{
				for (int x = 0; x < _width; x++)
				{
					float wave = MathF.Sin(x * 0.075f + MathF.Sin(z * 0.045f + _seed * 0.01f) * 2.4f);
					float wave2 = MathF.Sin(z * 0.07f + MathF.Sin(x * 0.05f + 1.7f) * 2.2f);
					float ridge = MathF.Max(0f, wave) + MathF.Max(0f, wave2) * 0.8f;
					float height = BaseHeight(x, z) + ridge * 2.1f;
					_heights[x, z] = BaseLandHeight + MathF.Round((height - BaseLandHeight) * 1.5f) / 1.5f;
				}
			}

			// Two winding lanes between the two bases.
			for (int lane = 0; lane < 2; lane++)
			{
				var points = new List<(float, float)>();
				int samples = 12;
				for (int i = 0; i <= samples; i++)
				{
					float t = i / (float)samples;
					float x = Cx(0.14f + 0.72f * t);
					float z = Cz(0.30f + lane * 0.40f + MathF.Sin(t * MathF.PI * 2.2f + lane * 1.4f) * 0.13f);
					points.Add((x, z));
				}

				_paths.Add(points);
			}

			_paths.Add(new List<(float, float)> { (_starts[0].X, _starts[0].Z), (Cx(0.14f), Cz(0.30f)) });
			_paths.Add(new List<(float, float)> { (_starts[0].X, _starts[0].Z), (Cx(0.14f), Cz(0.70f)) });
			_paths.Add(new List<(float, float)> { (_starts[^1].X, _starts[^1].Z), (Cx(0.86f), Cz(0.30f)) });
			_paths.Add(new List<(float, float)> { (_starts[^1].X, _starts[^1].Z), (Cx(0.86f), Cz(0.70f)) });

			// Small ponds in low spots.
			for (int z = 0; z < _depth; z++)
			{
				for (int x = 0; x < _width; x++)
				{
					if (_heights[x, z] < BaseLandHeight + 0.35f && Fbm(x, z, 0.11f, 2, _seed + 5) > 0.62f)
					{
						_water[x, z] = true;
						_heights[x, z] = BaseLandHeight - 0.9f;
					}
				}
			}
		}

		private void GenerateLabyrinth()
		{
			int cellSize = 10;
			int cols = Math.Max(5, _width / cellSize);
			int rows = Math.Max(5, _depth / cellSize);
			var random = new Random(_seed ^ 0x1b873593);
			bool[,,] open = new bool[cols, rows, 4]; // 0=N 1=E 2=S 3=W
			bool[,] visited = new bool[cols, rows];
			var stack = new Stack<(int X, int Y)>();
			stack.Push((0, 0));
			visited[0, 0] = true;
			int[] mazeDx = { 0, 1, 0, -1 };
			int[] mazeDy = { -1, 0, 1, 0 };
			while (stack.Count > 0)
			{
				var (cx, cy) = stack.Peek();
				var options = new List<int>();
				for (int dir = 0; dir < 4; dir++)
				{
					int nx = cx + mazeDx[dir];
					int ny = cy + mazeDy[dir];
					if (nx < 0 || ny < 0 || nx >= cols || ny >= rows || visited[nx, ny]) continue;
					options.Add(dir);
				}

				if (options.Count == 0)
				{
					stack.Pop();
					continue;
				}

				int pick = options[random.Next(options.Count)];
				int targetX = cx + mazeDx[pick];
				int targetY = cy + mazeDy[pick];
				open[cx, cy, pick] = true;
				open[targetX, targetY, (pick + 2) % 4] = true;
				visited[targetX, targetY] = true;
				stack.Push((targetX, targetY));
			}

			// Extra loops so the maze has flanking routes.
			for (int y = 1; y < rows - 1; y++)
			{
				for (int x = 1; x < cols - 1; x++)
				{
					if (random.NextDouble() < 0.16)
					{
						int dir = random.Next(4);
						int nx = x + mazeDx[dir];
						int ny = y + mazeDy[dir];
						if (nx <= 0 || ny <= 0 || nx >= cols - 1 || ny >= rows - 1) continue;
						open[x, y, dir] = true;
						open[nx, ny, (dir + 2) % 4] = true;
					}
				}
			}

			float cellW = _width / (float)cols;
			float cellD = _depth / (float)rows;
			for (int z = 0; z < _depth; z++)
			{
				for (int x = 0; x < _width; x++)
				{
					_heights[x, z] = BaseLandHeight;
					_blocked[x, z] = true;
					float localX = x / cellW;
					float localZ = z / cellD;
					int gx = Math.Clamp((int)localX, 0, cols - 1);
					int gy = Math.Clamp((int)localZ, 0, rows - 1);
					float fx = localX - gx;
					float fz = localZ - gy;
					const float wall = 0.27f;
					bool insideCell = fx > wall && fx < 1f - wall && fz > wall && fz < 1f - wall;
					bool doorway = false;
					if (fx <= wall && fz > wall && fz < 1f - wall) doorway = open[gx, gy, 3];
					else if (fx >= 1f - wall && fz > wall && fz < 1f - wall) doorway = open[gx, gy, 1];
					else if (fz <= wall && fx > wall && fx < 1f - wall) doorway = open[gx, gy, 0];
					else if (fz >= 1f - wall && fx > wall && fx < 1f - wall) doorway = open[gx, gy, 2];
					else if (fx <= wall && fz <= wall) doorway = open[gx, gy, 3] && open[gx, gy, 0];
					else if (fx >= 1f - wall && fz <= wall) doorway = open[gx, gy, 1] && open[gx, gy, 0];
					else if (fx <= wall && fz >= 1f - wall) doorway = open[gx, gy, 3] && open[gx, gy, 2];
					else if (fx >= 1f - wall && fz >= 1f - wall) doorway = open[gx, gy, 1] && open[gx, gy, 2];

					if (insideCell || doorway)
					{
						_blocked[x, z] = false;
					}
					else
					{
						_heights[x, z] = BaseLandHeight + 2.6f + Fbm(x, z, 0.2f, 2, _seed + 13) * 0.4f;
					}
				}
			}

			// Open corner bases and connect them to the nearest corridor.
			foreach ((float sx, float sz, float _) in _starts)
			{
				for (int z = 0; z < _depth; z++)
				{
					for (int x = 0; x < _width; x++)
					{
						float dx = x - sx;
						float dz = z - sz;
						if (dx * dx + dz * dz > 14f * 14f) continue;
						_blocked[x, z] = false;
						_heights[x, z] = BaseLandHeight;
					}
				}
			}
		}

		private void GenerateGrid()
		{
			int block = 16;
			for (int z = 0; z < _depth; z++)
			{
				for (int x = 0; x < _width; x++)
				{
					bool streetX = x % block < 4;
					bool streetZ = z % block < 4;
					bool street = streetX || streetZ;
					float blockHeight = street ? BaseLandHeight : BaseLandHeight + 0.45f;
					_heights[x, z] = blockHeight + (Fbm(x, z, 0.08f, 2, _seed + 17) - 0.5f) * 0.12f;
					if (street)
					{
						_path[x, z] = true;
					}

					// Canals along the two centre axes, broken where streets cross.
					int midX = _width / 2;
					int midZ = _depth / 2;
					bool canal = (Math.Abs(x - midX) <= 2 || Math.Abs(z - midZ) <= 2) && !street;
					if (canal)
					{
						_water[x, z] = true;
						_heights[x, z] = BaseLandHeight - 1.0f;
					}
				}
			}

			// Four small plaza wells in each quadrant.
			float qx = _width * 0.25f;
			float qz = _depth * 0.25f;
			foreach (int qzStep in new[] { 1, 3 })
			{
				foreach (int qxStep in new[] { 1, 3 })
				{
					AddWaterCircle(qx * qxStep, qz * qzStep, 4.5f, false);
				}
			}
		}

		private void GenerateIslands()
		{
			float minSide = MathF.Min(_width, _depth);
			for (int z = 0; z < _depth; z++)
			{
				for (int x = 0; x < _width; x++)
				{
					float landNoise = Fbm(x, z, 0.04f, 4, _seed + 41);
					bool isLand = landNoise > 0.46f;
					float dx = x - Cx(0.5f);
					float dz = z - Cz(0.5f);
					if (dx * dx + dz * dz < minSide * minSide * 0.02f) isLand = true;
					foreach ((float sx, float sz, float startRadius) in _starts)
					{
						float sdx = x - sx;
						float sdz = z - sz;
						if (sdx * sdx + sdz * sdz < (startRadius + 3f) * (startRadius + 3f)) isLand = true;
					}

					if (isLand)
					{
						_heights[x, z] = BaseLandHeight + (landNoise - 0.46f) * 2.2f + (Fbm(x, z, 0.12f, 2, _seed + 43) - 0.5f) * 0.4f;
					}
					else
					{
						_water[x, z] = true;
						_heights[x, z] = BaseLandHeight - 1.4f - landNoise * 0.6f;
					}
				}
			}

			// Causeways from every base to the centre island.
			foreach ((float sx, float sz, float _) in _starts)
			{
				_paths.Add(new List<(float, float)> { (sx, sz), (Cx(0.5f), Cz(0.5f)) });
			}

			if (_players == 4)
			{
				_paths.Add(new List<(float, float)> { (_starts[0].X, _starts[0].Z), (_starts[1].X, _starts[1].Z) });
				_paths.Add(new List<(float, float)> { (_starts[2].X, _starts[2].Z), (_starts[3].X, _starts[3].Z) });
			}
		}

		private void CarvePath((float X, float Z) from, (float X, float Z) to, float width)
		{
			float dx = to.X - from.X;
			float dz = to.Z - from.Z;
			float lengthSquared = dx * dx + dz * dz;
			float radius = width;
			int minX = Math.Max(0, (int)MathF.Floor(MathF.Min(from.X, to.X) - radius - 1));
			int maxX = Math.Min(_width - 1, (int)MathF.Ceiling(MathF.Max(from.X, to.X) + radius + 1));
			int minZ = Math.Max(0, (int)MathF.Floor(MathF.Min(from.Z, to.Z) - radius - 1));
			int maxZ = Math.Min(_depth - 1, (int)MathF.Ceiling(MathF.Max(from.Z, to.Z) + radius + 1));
			for (int z = minZ; z <= maxZ; z++)
			{
				for (int x = minX; x <= maxX; x++)
				{
					float t = lengthSquared > 0f ? Math.Clamp(((x - from.X) * dx + (z - from.Z) * dz) / lengthSquared, 0f, 1f) : 0f;
					float px = from.X + dx * t;
					float pz = from.Z + dz * t;
					float ddx = x - px;
					float ddz = z - pz;
					float dist = MathF.Sqrt(ddx * ddx + ddz * ddz);
					if (dist > radius) continue;
					_path[x, z] = true;
					_water[x, z] = false;
					_blocked[x, z] = false;
					float target = BaseLandHeight;
					if (dist > radius - 1f)
					{
						target += (dist - (radius - 1f)) * 0.6f;
					}

					_heights[x, z] = target;
				}
			}
		}

		private void Finish()
		{
			int width = _width;
			int depth = _depth;
			var world = new GeneratedWorld
			{
				Width = width,
				Depth = depth,
				CellHeights = new float[width * depth],
				VertexHeights = new float[(width + 1) * (depth + 1)],
				WaterSurfaceHeights = new float[width * depth],
				WaterModes = new byte[width * depth],
				WaterProfileIndices = new byte[width * depth],
				PathingCodes = new byte[width * depth],
				SplatIndices = new int[(width + 1) * (depth + 1)],
				CliffSplatIndices = new int[(width + 1) * (depth + 1)],
				PathMask = new bool[width * depth],
				ReservedMask = new bool[width * depth],
				NearWaterMask = new bool[width * depth]
			};

			// Cell heights.
			for (int z = 0; z < depth; z++)
			{
				for (int x = 0; x < width; x++)
				{
					int index = z * width + x;
					world.CellHeights[index] = _heights[x, z];
					world.PathMask[index] = _path[x, z];
					world.ReservedMask[index] = _reserved[x, z];
				}
			}

			// Mark near-water cells.
			for (int z = 0; z < depth; z++)
			{
				for (int x = 0; x < width; x++)
				{
					if (!_water[x, z]) continue;
					for (int dz = -2; dz <= 2; dz++)
					{
						for (int dx = -2; dx <= 2; dx++)
						{
							int nx = x + dx;
							int nz = z + dz;
							if (nx < 0 || nz < 0 || nx >= width || nz >= depth) continue;
							world.NearWaterMask[nz * width + nx] = true;
						}
					}
				}
			}

			// Water modes and pathing.
			for (int z = 0; z < depth; z++)
			{
				for (int x = 0; x < width; x++)
				{
					int index = z * width + x;
					if (_water[x, z])
					{
						bool deep = !world.NearWaterMask[index] || z > 0 && x > 0 && x < width - 1 && z < depth - 1 &&
							_heights[x - 1, z] < BaseLandHeight - 0.2f && _heights[x + 1, z] < BaseLandHeight - 0.2f &&
							_heights[x, z - 1] < BaseLandHeight - 0.2f && _heights[x, z + 1] < BaseLandHeight - 0.2f && _heights[x, z] < BaseLandHeight - 1.3f;
						world.WaterModes[index] = (byte)(deep ? 2 : 1);
						world.WaterProfileIndices[index] = (byte)(deep ? 1 : 0);
						world.WaterSurfaceHeights[index] = WaterSurfaceHeight;
						world.PathingCodes[index] = (byte)TerrainPathing.AutomaticPathingCode(true);
						world.CellHeights[index] = _heights[x, z];
					}
					else if (_blocked[x, z])
					{
						world.WaterModes[index] = 0;
						world.PathingCodes[index] = (byte)TerrainPathingFlags.Flying;
						world.WaterSurfaceHeights[index] = 0f;
					}
					else
					{
						world.WaterModes[index] = 0;
						world.PathingCodes[index] = (byte)TerrainPathing.AutomaticPathingCode(false);
						world.WaterSurfaceHeights[index] = 0f;
					}
				}
			}

			// Vertex heights.
			for (int z = 0; z <= depth; z++)
			{
				for (int x = 0; x <= width; x++)
				{
					float sum = 0f;
					int count = 0;
					for (int dz = -1; dz <= 0; dz++)
					{
						for (int dx = -1; dx <= 0; dx++)
						{
							int cx = x + dx;
							int cz = z + dz;
							if (cx < 0 || cz < 0 || cx >= width || cz >= depth) continue;
							sum += _heights[cx, cz];
							count++;
						}
					}

					world.VertexHeights[z * (width + 1) + x] = count > 0 ? sum / count : BaseLandHeight;
				}
			}

			// Splat assignment needs the texture set; written in a second pass after metadata knows names.
			World = world;
			// Coordinates and spawn anchors.
			for (int player = 0; player < _starts.Count; player++)
			{
				(float sx, float sz, float radius) = _starts[player];
				float minX = (float)((sx - radius - width * 0.5) * QuadSize);
				float maxX = (float)((sx + radius - width * 0.5) * QuadSize);
				float minZ = (float)((sz - radius - depth * 0.5) * QuadSize);
				float maxZ = (float)((sz + radius - depth * 0.5) * QuadSize);
				world.Coordinates.Add(new CoordinateSaveData { Name = $"Spawn{player + 1}", MinX = minX, MinZ = minZ, MaxX = maxX, MaxZ = maxZ });
				world.SpawnAnchors.Add(new SpawnAnchorSaveData { Player = player, CoordinateName = $"Spawn{player + 1}" });
			}

			world.Coordinates.Add(new CoordinateSaveData
			{
				Name = "Center",
				MinX = -(width * QuadSize * 0.12f),
				MaxX = width * QuadSize * 0.12f,
				MinZ = -(depth * QuadSize * 0.12f),
				MaxZ = depth * QuadSize * 0.12f
			});
		}
	}
}
