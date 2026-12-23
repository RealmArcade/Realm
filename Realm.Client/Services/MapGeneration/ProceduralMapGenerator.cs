using System;
using System.Collections.Generic;
using System.Diagnostics;
using Realm.EditorAPI;
using Realm.Ecs.Components.Terrain;

namespace Realm.Client.Services.MapGeneration;

public class ProceduralMapGenerator
{
	public const int AnchorCount = 9;
	private const int MaximumScatterPoints = 20000;
	private const int PropStageIndex = (int)MapGenerationStage.ScatteringTrees;

	private static readonly float[] StageWeights = { 2f, 10f, 3f, 14f, 4f, 8f, 3f, 3f, 5f, 9f, 4f, 2f, 4f, 10f, 8f, 6f, 5f, 2f };
	private static readonly float[] StageStartPercents = BuildStageStartPercents();
	private static readonly float[] AnchorFractions = { 1f / 6f, 0.5f, 5f / 6f };

	private readonly IEditorAPI _editorApi;
	private readonly TerrainMaterialPalette _palette;
	private readonly string[] _treePropIds;
	private readonly string[] _decorationPropIds;
	private readonly int _width;
	private readonly int _depth;
	private readonly float _quadSize;
	private readonly int _seed;
	private readonly Action? _clearPlacedProps;
	private MapGenerationParameters _parameters;
	private SeededRandom _landRandom;
	private SeededRandom _treeRandom;
	private SeededRandom _decorationRandom;
	private readonly SeededValueNoise _coarseNoise;
	private readonly SeededValueNoise _detailNoise;
	private readonly AnchorCell[] _anchors = new AnchorCell[AnchorCount];
	private MapPathCarver? _pathCarver;
	private PathDistanceField? _pathDistance;

	private readonly bool[,] _land;
	private readonly bool[,] _landScratch;
	private readonly bool[,] _path;
	private readonly bool[,] _walkable;
	private readonly float[,] _density;
	private readonly sbyte[,] _tier;
	private readonly sbyte[,] _tierScratch;
	private readonly int[] _tierCounts = new int[32];
	private readonly int[,] _material;
	private readonly int[,] _distance;
	private readonly sbyte[] _flatTiers;
	private readonly int[] _flatMaterials;

	private float _landFillChance;
	private float _waterNoiseCutoff;
	private float _maximumMountainTiers;
	private float _primaryNoiseFrequency;
	private float _detailNoiseFrequency;
	private float _hillIslandThreshold;
	private int _pathBrushRadius;
	private float _treeScatterRadius;
	private float _decorationScatterRadius;

	private int _stageIndex;
	private float _stageProgress;
	private float _reportedPercent;

	private int _pass;
	private int _row;
	private bool _passPrepared;
	private int _anchorIndex;

	private PoissonScatter? _treeScatter;
	private PoissonScatter? _decorationScatter;
	private int _treePlantIndex;
	private int _decorationPlantIndex;
	private bool _placedPropsCleared;
	private readonly bool[] _waterScanned;
	private readonly List<int> _waterRegionCells = new();
	private readonly List<WaterPoolSelection> _waterPools = new();
	private int _waterScanIndex;
	private int _waterPoolIndex;

	public ProceduralMapGenerator(
		IEditorAPI editorApi,
		int width,
		int depth,
		float quadSize,
		string? seedText,
		MapGenerationParameters parameters,
		TerrainMaterialPalette palette,
		string[] treePropIds,
		string[] decorationPropIds,
		Action? clearPlacedProps = null)
	{
		_editorApi = editorApi;
		_width = Math.Max(1, width);
		_depth = Math.Max(1, depth);
		_quadSize = quadSize > 0f ? quadSize : TerrainState.DefaultQuadSize;
		_parameters = parameters.Clamped();
		_treePropIds = treePropIds ?? Array.Empty<string>();
		_decorationPropIds = decorationPropIds ?? Array.Empty<string>();
		_clearPlacedProps = clearPlacedProps;
		_seed = DeterministicSeed.HashText(seedText);
		_palette = ShiftPaletteForSeed(palette, _editorApi.GetTerrainTextureInfo(), _seed);
		Seed = seedText ?? string.Empty;
		_landRandom = new SeededRandom(_seed);
		_treeRandom = new SeededRandom(unchecked(_seed ^ 0x2545f491));
		_decorationRandom = new SeededRandom(unchecked(_seed ^ 0x6a09e667));
		_coarseNoise = new SeededValueNoise(_seed);
		_detailNoise = new SeededValueNoise(unchecked(_seed ^ 0x5f3759df));

		_land = new bool[_width, _depth];
		_landScratch = new bool[_width, _depth];
		_path = new bool[_width, _depth];
		_walkable = new bool[_width, _depth];
		_density = new float[_width, _depth];
		_tier = new sbyte[_width, _depth];
		_tierScratch = new sbyte[_width, _depth];
		_material = new int[_width, _depth];
		_distance = new int[_width, _depth];
		_flatTiers = new sbyte[_width * _depth];
		_flatMaterials = new int[_width * _depth];
		_waterScanned = new bool[_width * _depth];

		ApplyParameterDerived();
	}

	public string Seed { get; }

	public MapGenerationParameters Parameters => _parameters;

	public bool HasFailed { get; private set; }

	public bool IsComplete { get; private set; }

	public string? FailureMessage { get; private set; }

	public MapGenerationStage Stage => (MapGenerationStage)Math.Min(_stageIndex, StageWeights.Length - 1);

	public float Percent => IsComplete ? 100f : Math.Clamp(_reportedPercent, 0f, 99.9f);

	public bool SetParameters(MapGenerationParameters parameters)
	{
		MapGenerationParameters clamped = parameters.Clamped();
		if (clamped == _parameters)
		{
			return false;
		}

		MapGenerationParameters previous = _parameters;
		_parameters = clamped;
		ApplyParameterDerived();

		int restartStage = StageWeights.Length;
		if (clamped.HillsDensity != previous.HillsDensity)
		{
			restartStage = Math.Min(restartStage, (int)MapGenerationStage.ShapingLandMasses);
		}

		if (clamped.ChokePointWidth != previous.ChokePointWidth)
		{
			restartStage = Math.Min(restartStage, (int)MapGenerationStage.CarvingPaths);
		}

		if (clamped.TerrainRoughness != previous.TerrainRoughness ||
		    clamped.MountainHeight != previous.MountainHeight ||
		    clamped.WaterLevel != previous.WaterLevel)
		{
			restartStage = Math.Min(restartStage, (int)MapGenerationStage.RaisingMountainsAndWater);
		}

		if (clamped.TreeClumpDensity != previous.TreeClumpDensity ||
		    clamped.ResourceAbundance != previous.ResourceAbundance ||
		    clamped.DecorativePropDensity != previous.DecorativePropDensity)
		{
			restartStage = Math.Min(restartStage, PropStageIndex);
		}

		if (restartStage >= StageWeights.Length)
		{
			return false;
		}

		RestartFrom(restartStage);
		return true;
	}

	public bool Advance(int budgetMilliseconds)
	{
		if (IsComplete || HasFailed)
		{
			return true;
		}

		var stopwatch = Stopwatch.StartNew();
		do
		{
			int remainingBudget = Math.Max(1, budgetMilliseconds - (int)stopwatch.ElapsedMilliseconds);
			bool stageFinished;
			try
			{
				stageFinished = RunStageStep(remainingBudget);
			}
			catch (Exception exception)
			{
				HasFailed = true;
				FailureMessage = exception.Message;
				return true;
			}

			if (stageFinished)
			{
				AdvanceStage();
			}

			_reportedPercent = Math.Max(_reportedPercent, ComputePercent());
		}
		while (!IsComplete && stopwatch.ElapsedMilliseconds < budgetMilliseconds);

		return IsComplete;
	}

	private static TerrainMaterialPalette ShiftPaletteForSeed(TerrainMaterialPalette palette, TerrainTextureInfo[] textures, int seed)
	{
		var validIndices = new List<int>();
		for (int textureIndex = 0; textureIndex < textures.Length; textureIndex++)
		{
			if (!string.IsNullOrWhiteSpace(textures[textureIndex].TexturePath))
			{
				validIndices.Add(textures[textureIndex].SwatchIndex);
			}
		}

		if (validIndices.Count <= 1)
		{
			return palette;
		}

		validIndices.Sort();
		var random = new SeededRandom(unchecked(seed ^ 0x3c6ef372));
		int shift = random.NextInt(validIndices.Count);
		if (shift == 0)
		{
			return palette;
		}

		return new TerrainMaterialPalette(
			ShiftMaterialIndex(palette.Water, validIndices, shift),
			ShiftMaterialIndex(palette.Ground, validIndices, shift),
			ShiftMaterialIndex(palette.Rock, validIndices, shift),
			ShiftMaterialIndex(palette.Cliff, validIndices, shift));
	}

	private static int ShiftMaterialIndex(int materialIndex, List<int> validIndices, int shift)
	{
		int position = validIndices.IndexOf(materialIndex);
		if (position < 0)
		{
			position = 0;
			for (int validPosition = 0; validPosition < validIndices.Count; validPosition++)
			{
				position = validPosition;
				if (validIndices[validPosition] >= materialIndex)
				{
					break;
				}
			}
		}

		return validIndices[(position + shift) % validIndices.Count];
	}

	private void ApplyParameterDerived()
	{
		float hills = _parameters.HillsDensity;
		float roughness = _parameters.TerrainRoughness;
		float mountain = _parameters.MountainHeight;
		float choke = _parameters.ChokePointWidth;
		float water = _parameters.WaterLevel;

		_landFillChance = 0.25f + hills / 10f * 0.40f;
		_waterNoiseCutoff = 0.15f + water / 10f * 0.25f;
		_maximumMountainTiers = 2f + mountain / 10f * 6f;
		_primaryNoiseFrequency = 0.01f + roughness / 10f * 0.04f;
		_detailNoiseFrequency = 0.11f;
		_hillIslandThreshold = 0.62f - (hills - 1f) * 0.03f;
		_pathBrushRadius = 1 + (int)MathF.Round((choke - 1f) / 9f * 3f);

		float mapScale = Math.Clamp(MathF.Sqrt(_width * _depth / 16384f), 1f, 2f);
		float abundanceMultiplier = 0.6f + _parameters.ResourceAbundance * 0.1f;
		float effectiveTreeDensity = Math.Clamp(_parameters.TreeClumpDensity * abundanceMultiplier / 10f, 0.05f, 1.6f);
		_treeScatterRadius = Math.Clamp(6f - 4.5f * effectiveTreeDensity, 1.5f, 6f) * mapScale;

		float decorationDensity = (_parameters.DecorativePropDensity - 1f) / 9f;
		_decorationScatterRadius = (15f - decorationDensity * 10f) * mapScale;
	}

	private void RestartFrom(int stageIndex)
	{
		_stageIndex = stageIndex;
		IsComplete = false;
		HasFailed = false;
		FailureMessage = null;
		_stageProgress = 0f;
		_reportedPercent = StageStartPercents[stageIndex];

		_row = 0;
		_pass = 0;
		_passPrepared = false;
		_anchorIndex = 0;
		_pathCarver = null;
		_pathDistance = null;
		_treePlantIndex = 0;
		_decorationPlantIndex = 0;

		if (stageIndex <= (int)MapGenerationStage.CarvingPaths)
		{
			Array.Clear(_path);
			Array.Clear(_walkable);
		}

		if (stageIndex <= PropStageIndex)
		{
			_treeScatter = null;
			_placedPropsCleared = false;
			_landRandom = new SeededRandom(_seed);
			_treeRandom = new SeededRandom(unchecked(_seed ^ 0x2545f491));
		}

		if (stageIndex <= (int)MapGenerationStage.ScatteringDecorations)
		{
			_decorationScatter = null;
			_decorationRandom = new SeededRandom(unchecked(_seed ^ 0x6a09e667));
		}

		if (stageIndex <= (int)MapGenerationStage.FillingWater)
		{
			Array.Clear(_waterScanned);
			_waterPools.Clear();
			_waterScanIndex = 0;
			_waterPoolIndex = 0;
		}
	}

	private void AdvanceStage()
	{
		_stageIndex++;
		_stageProgress = 0f;
		_pass = 0;
		_row = 0;
		_passPrepared = false;
		_anchorIndex = 0;
		_pathCarver = null;
		_pathDistance = null;
		_treePlantIndex = 0;
		_decorationPlantIndex = 0;
		_waterScanIndex = 0;
		_waterPoolIndex = 0;

		if (_stageIndex >= StageWeights.Length)
		{
			IsComplete = true;
			_reportedPercent = 100f;
			return;
		}

		_reportedPercent = Math.Max(_reportedPercent, StageStartPercents[_stageIndex]);
	}

	private float ComputePercent()
	{
		if (IsComplete)
		{
			return 100f;
		}

		int stageIndex = Math.Min(_stageIndex, StageWeights.Length - 1);
		return StageStartPercents[stageIndex] + Math.Clamp(_stageProgress, 0f, 1f) * StageWeights[stageIndex];
	}

	private static float[] BuildStageStartPercents()
	{
		var starts = new float[StageWeights.Length];
		float running = 0f;
		for (int stageIndex = 0; stageIndex < StageWeights.Length; stageIndex++)
		{
			starts[stageIndex] = running;
			running += StageWeights[stageIndex];
		}

		return starts;
	}

	private bool RunStageStep(int remainingBudgetMilliseconds)
	{
		return (MapGenerationStage)_stageIndex switch
		{
			MapGenerationStage.Preparing => RunPreparing(),
			MapGenerationStage.ShapingLandMasses => RunLandmass(),
			MapGenerationStage.ClearingStartAreas => RunClearStartAreas(),
			MapGenerationStage.CarvingPaths => RunPaths(),
			MapGenerationStage.MeasuringDensity => RunDensity(),
			MapGenerationStage.RaisingMountainsAndWater => RunHeightTiers(),
			MapGenerationStage.SmoothingTiers => RunSmoothing(),
			MapGenerationStage.BuildingHeights => RunBuildHeights(),
			MapGenerationStage.PaintingMaterials => RunPaintMaterials(),
			MapGenerationStage.UploadingTerrain => RunUploadTerrain(),
			MapGenerationStage.FillingWater => RunFillWater(),
			MapGenerationStage.ApplyingPathing => RunApplyAutomaticPathing(),
			MapGenerationStage.MeasuringDistanceToPaths => RunDistanceToPaths(remainingBudgetMilliseconds),
			MapGenerationStage.ScatteringTrees => RunScatterTrees(remainingBudgetMilliseconds),
			MapGenerationStage.PlantingTrees => RunPlantTrees(),
			MapGenerationStage.ScatteringDecorations => RunScatterDecorations(remainingBudgetMilliseconds),
			MapGenerationStage.PlacingDecorations => RunPlaceDecorations(),
			MapGenerationStage.Finishing => RunFinishing(),
			_ => true,
		};
	}

	private bool RunPreparing()
	{
		for (int zIndex = 0; zIndex < 3; zIndex++)
		{
			for (int xIndex = 0; xIndex < 3; xIndex++)
			{
				int anchorIndex = zIndex * 3 + xIndex;
				int cellX = Math.Clamp((int)MathF.Round(AnchorFractions[xIndex] * (_width - 1)), 0, _width - 1);
				int cellZ = Math.Clamp((int)MathF.Round(AnchorFractions[zIndex] * (_depth - 1)), 0, _depth - 1);
				int clearRadius = anchorIndex is 0 or 8 ? 15 : anchorIndex == 4 ? 12 : 8;
				_anchors[anchorIndex] = new AnchorCell(cellX, cellZ, clearRadius);
			}
		}

		_stageProgress = 1f;
		return true;
	}

	private bool RunLandmass()
	{
		if (_row >= _depth)
		{
			if (_pass == 0)
			{
				_pass = 1;
				_row = 0;
				_passPrepared = false;
				return false;
			}

			_pass++;
			_row = 0;
			_passPrepared = false;
			if (_pass > 4)
			{
				_stageProgress = 1f;
				return true;
			}
		}

		if (_pass == 0)
		{
			for (int x = 0; x < _width; x++)
			{
				_land[x, _row] = _landRandom.NextFloat() < _landFillChance;
			}

			_stageProgress = _row / (float)_depth * 0.2f;
			_row++;
			return false;
		}

		if (!_passPrepared)
		{
			Array.Copy(_land, _landScratch, _land.Length);
			_passPrepared = true;
		}

		int z = _row;
		for (int x = 0; x < _width; x++)
		{
			int landNeighbours = 0;
			for (int neighbourZ = z - 1; neighbourZ <= z + 1; neighbourZ++)
			{
				bool rowOutside = neighbourZ < 0 || neighbourZ >= _depth;
				for (int neighbourX = x - 1; neighbourX <= x + 1; neighbourX++)
				{
					if (rowOutside || neighbourX < 0 || neighbourX >= _width || _landScratch[neighbourX, neighbourZ])
					{
						landNeighbours++;
					}
				}
			}

			_land[x, z] = landNeighbours >= 5;
		}

		_row++;
		_stageProgress = (0.2f + (_pass - 1 + _row / (float)_depth) / 4f * 0.8f);
		return false;
	}

	private bool RunClearStartAreas()
	{
		AnchorCell anchor = _anchors[_anchorIndex];
		int radiusSquared = anchor.ClearRadius * anchor.ClearRadius;
		for (int z = Math.Max(0, anchor.CellZ - anchor.ClearRadius); z <= Math.Min(_depth - 1, anchor.CellZ + anchor.ClearRadius); z++)
		{
			int deltaZ = z - anchor.CellZ;
			for (int x = Math.Max(0, anchor.CellX - anchor.ClearRadius); x <= Math.Min(_width - 1, anchor.CellX + anchor.ClearRadius); x++)
			{
				int deltaX = x - anchor.CellX;
				if (deltaX * deltaX + deltaZ * deltaZ <= radiusSquared)
				{
					_land[x, z] = false;
				}
			}
		}

		_anchorIndex++;
		_stageProgress = _anchorIndex / (float)AnchorCount;
		return _anchorIndex >= AnchorCount;
	}

	private bool RunPaths()
	{
		_pathCarver ??= new MapPathCarver(_land, _path, _walkable, _width, _depth, _anchors, _pathBrushRadius);

		bool done = _pathCarver.Step();
		_stageProgress = _pathCarver.Progress;
		return done;
	}

	private bool RunDensity()
	{
		int z = _row;
		for (int x = 0; x < _width; x++)
		{
			int landCells = 0;
			int sampledCells = 0;
			for (int neighbourZ = z - 2; neighbourZ <= z + 2; neighbourZ++)
			{
				if (neighbourZ < 0 || neighbourZ >= _depth)
				{
					continue;
				}

				for (int neighbourX = x - 2; neighbourX <= x + 2; neighbourX++)
				{
					if (neighbourX < 0 || neighbourX >= _width)
					{
						continue;
					}

					sampledCells++;
					if (_land[neighbourX, neighbourZ])
					{
						landCells++;
					}
				}
			}

			_density[x, z] = sampledCells > 0 ? landCells / (float)sampledCells : 0f;
		}

		_row++;
		_stageProgress = _row / (float)_depth;
		return _row >= _depth;
	}

	private bool RunHeightTiers()
	{
		int z = _row;
		for (int x = 0; x < _width; x++)
		{
			float coarse = _coarseNoise.Sample(x * _primaryNoiseFrequency, z * _primaryNoiseFrequency);
			float detail = _detailNoise.Sample(x * _detailNoiseFrequency, z * _detailNoiseFrequency);

			if (_path[x, z])
			{
				_tier[x, z] = 0;
				continue;
			}

			if (_land[x, z])
			{
				float rawHeight = (_density[x, z] * 0.5f + coarse * 0.35f + detail * 0.15f) * _maximumMountainTiers;
				int plateauSteps = (int)MathF.Round(rawHeight / 2f) * 2;
				int tier = 1 + plateauSteps;
				_tier[x, z] = (sbyte)Math.Clamp(tier, 1, TerrainCell.MAX_MACRO_TIER);
				continue;
			}

			if (coarse < _waterNoiseCutoff)
			{
				float depthBelowCutoff = Math.Clamp((_waterNoiseCutoff - coarse) / Math.Max(0.001f, _waterNoiseCutoff), 0f, 1f);
				int tier = -(1 + (int)(depthBelowCutoff * 3.99f));
				_tier[x, z] = (sbyte)Math.Clamp(tier, -4, -1);
				continue;
			}

			if (_parameters.HillsDensity > 2 && coarse > _hillIslandThreshold)
			{
				_tier[x, z] = (sbyte)Math.Clamp(1 + (int)(detail * 3.99f), 1, 4);
				continue;
			}

			_tier[x, z] = 0;
		}

		_row++;
		_stageProgress = _row / (float)_depth;
		return _row >= _depth;
	}

	private bool RunSmoothing()
	{
		if (_pass >= 2)
		{
			_stageProgress = 1f;
			return true;
		}

		if (_row == 0 && !_passPrepared)
		{
			Array.Copy(_tier, _tierScratch, _tier.Length);
			_passPrepared = true;
		}

		int z = _row;
		for (int x = 0; x < _width; x++)
		{
			if (!_land[x, z] || _path[x, z] || _tierScratch[x, z] <= 0)
			{
				continue;
			}

			Array.Clear(_tierCounts);
			for (int neighbourZ = z - 1; neighbourZ <= z + 1; neighbourZ++)
			{
				if (neighbourZ < 0 || neighbourZ >= _depth)
				{
					continue;
				}

				for (int neighbourX = x - 1; neighbourX <= x + 1; neighbourX++)
				{
					if (neighbourX < 0 || neighbourX >= _width || (neighbourX == x && neighbourZ == z))
					{
						continue;
					}

					int neighbourTier = _tierScratch[neighbourX, neighbourZ];
					if (neighbourTier > 0)
					{
						_tierCounts[Math.Min(_tierCounts.Length - 1, neighbourTier)]++;
					}
				}
			}

			for (int candidateTier = _tierCounts.Length - 1; candidateTier >= 1; candidateTier--)
			{
				if (_tierCounts[candidateTier] >= 4)
				{
					_tier[x, z] = (sbyte)candidateTier;
					break;
				}
			}
		}

		_row++;
		if (_row >= _depth)
		{
			_pass++;
			_row = 0;
			_passPrepared = false;
		}

		_stageProgress = (_pass + _row / (float)_depth) / 2f;
		return _pass >= 2;
	}

	private bool RunBuildHeights()
	{
		for (int z = 0; z < _depth; z++)
		{
			for (int x = 0; x < _width; x++)
			{
				if (_tier[x, z] < -4)
				{
					_tier[x, z] = -4;
				}
				else if (_tier[x, z] > TerrainCell.MAX_MACRO_TIER)
				{
					_tier[x, z] = TerrainCell.MAX_MACRO_TIER;
				}
			}
		}

		_stageProgress = 1f;
		return true;
	}

	private bool RunPaintMaterials()
	{
		int z = _row;
		int rowOffset = z * _width;
		for (int x = 0; x < _width; x++)
		{
			sbyte tier = _tier[x, z];
			int cellIndex = rowOffset + x;
			_flatTiers[cellIndex] = tier;
			_material[x, z] = MaterialForTier(tier);
			_flatMaterials[cellIndex] = _material[x, z];
		}

		_row++;
		_stageProgress = _row / (float)_depth;
		return _row >= _depth;
	}

	private int MaterialForTier(sbyte tier)
	{
		if (tier < 0)
		{
			return _palette.Water;
		}

		if (tier == 0)
		{
			return _palette.Ground;
		}

		return tier <= 2 ? _palette.Rock : _palette.Cliff;
	}

	private bool RunUploadTerrain()
	{
		bool applied = _editorApi.ApplyGeneratedTerrain(_width, _depth, _flatTiers, _flatMaterials, _palette.Cliff);
		if (!applied)
		{
			throw new InvalidOperationException("The generated terrain did not match the editor grid.");
		}

		_stageProgress = 1f;
		return true;
	}

	private bool RunFillWater()
	{
		const int PoolsPerStep = 2;
		int cellCount = _width * _depth;

		if (_waterScanIndex < cellCount)
		{
			int discovered = 0;
			while (_waterScanIndex < cellCount && discovered < PoolsPerStep)
			{
				if (!WaterPoolPlanner.TryFindNextPool(_flatTiers, _waterScanned, _width, _depth, WaterPoolPlanner.MinimumPoolCells, ref _waterScanIndex, _waterRegionCells, out WaterPoolSelection pool))
				{
					break;
				}

				_waterPools.Add(pool);
				discovered++;
			}

			_stageProgress = 0.5f * Math.Min(1f, _waterScanIndex / (float)cellCount);
			if (_waterScanIndex < cellCount)
			{
				return false;
			}
		}

		if (_waterPoolIndex < _waterPools.Count)
		{
			WaterPoolSelection pool = _waterPools[_waterPoolIndex];
			_editorApi.FillWaterPoolAtCell(pool.SeedX, pool.SeedZ, pool.SurfaceY);
			_waterPoolIndex++;
			_stageProgress = 0.5f + 0.45f * (_waterPoolIndex / (float)_waterPools.Count);
			if (_waterPoolIndex < _waterPools.Count)
			{
				return false;
			}
		}

		if (_waterPools.Count > 0)
		{
			_editorApi.RebuildTerrain();
		}

		_stageProgress = 1f;
		return true;
	}

	private bool RunApplyAutomaticPathing()
	{
		EditorOperationResult result = _editorApi.ApplyAutomaticPathing();
		if (!result.Success)
		{
			throw new InvalidOperationException(result.Error);
		}

		_stageProgress = 1f;
		return true;
	}

	private bool RunDistanceToPaths(int remainingBudgetMilliseconds)
	{
		_pathDistance ??= new PathDistanceField(_walkable, _distance, _width, _depth);

		bool done = _pathDistance.Step(remainingBudgetMilliseconds);
		_stageProgress = _pathDistance.Progress;
		return done;
	}

	private bool RunScatterTrees(int remainingBudgetMilliseconds)
	{
		if (!_placedPropsCleared)
		{
			_placedPropsCleared = true;
			_clearPlacedProps?.Invoke();
		}

		if (_treePropIds.Length == 0)
		{
			_stageProgress = 1f;
			return true;
		}

		_treeScatter ??= new PoissonScatter(_width, _depth, _treeScatterRadius, MaximumScatterPoints, unchecked(_seed ^ 0x2545f491));
		bool complete = _treeScatter.Advance(Math.Max(1, remainingBudgetMilliseconds));
		float expectedPoints = Math.Max(1f, _width * _depth / Math.Max(1f, _treeScatterRadius * _treeScatterRadius * 1.7f));
		_stageProgress = complete ? 1f : Math.Min(0.99f, _treeScatter.PointCount / expectedPoints);
		return complete;
	}

	private bool RunPlantTrees()
	{
		if (_treePropIds.Length == 0)
		{
			_stageProgress = 1f;
			return true;
		}

		IReadOnlyList<ScatterPoint> points = _treeScatter?.Points ?? Array.Empty<ScatterPoint>();
		int plantedThisStep = 0;
		while (_treePlantIndex < points.Count && plantedThisStep < 10)
		{
			ScatterPoint point = points[_treePlantIndex];
			_treePlantIndex++;
			plantedThisStep++;

			int cellX = Math.Clamp((int)point.X, 0, _width - 1);
			int cellZ = Math.Clamp((int)point.Z, 0, _depth - 1);
			sbyte tier = _tier[cellX, cellZ];
			if (tier < 0 || tier > 2 || _distance[cellX, cellZ] <= 4)
			{
				continue;
			}

			string treeId = _treePropIds[_treeRandom.NextInt(_treePropIds.Length)];
			float worldX = (point.X - _width * 0.5f) * _quadSize;
			float worldZ = (point.Z - _depth * 0.5f) * _quadSize;
			float yaw = _treeRandom.NextFloat(0f, 360f);
			float scale = _treeRandom.NextFloat(0.8f, 1.2f);
			_editorApi.PlaceProp(treeId, worldX, 0f, worldZ, yaw, scale);
		}

		_stageProgress = points.Count == 0 ? 1f : _treePlantIndex / (float)points.Count;
		return _treePlantIndex >= points.Count;
	}

	private bool RunScatterDecorations(int remainingBudgetMilliseconds)
	{
		if (!_placedPropsCleared)
		{
			_placedPropsCleared = true;
			_clearPlacedProps?.Invoke();
		}

		if (_decorationPropIds.Length == 0)
		{
			_stageProgress = 1f;
			return true;
		}

		_decorationScatter ??= new PoissonScatter(_width, _depth, _decorationScatterRadius, MaximumScatterPoints, unchecked(_seed ^ 0x6a09e667));
		bool complete = _decorationScatter.Advance(Math.Max(1, remainingBudgetMilliseconds));
		float expectedPoints = Math.Max(1f, _width * _depth / Math.Max(1f, _decorationScatterRadius * _decorationScatterRadius * 1.7f));
		_stageProgress = complete ? 1f : Math.Min(0.99f, _decorationScatter.PointCount / expectedPoints);
		return complete;
	}

	private bool RunPlaceDecorations()
	{
		if (_decorationPropIds.Length == 0)
		{
			_stageProgress = 1f;
			return true;
		}

		IReadOnlyList<ScatterPoint> points = _decorationScatter?.Points ?? Array.Empty<ScatterPoint>();
		int plantedThisStep = 0;
		while (_decorationPlantIndex < points.Count && plantedThisStep < 10)
		{
			ScatterPoint point = points[_decorationPlantIndex];
			_decorationPlantIndex++;
			plantedThisStep++;

			int cellX = Math.Clamp((int)point.X, 0, _width - 1);
			int cellZ = Math.Clamp((int)point.Z, 0, _depth - 1);
			if (_tier[cellX, cellZ] < 0 || _distance[cellX, cellZ] <= 2)
			{
				continue;
			}

			string decorationId = _decorationPropIds[_decorationRandom.NextInt(_decorationPropIds.Length)];
			float worldX = (point.X - _width * 0.5f) * _quadSize;
			float worldZ = (point.Z - _depth * 0.5f) * _quadSize;
			float yaw = _decorationRandom.NextFloat(0f, 360f);
			float scale = _decorationRandom.NextFloat(0.7f, 1.3f);
			_editorApi.PlaceProp(decorationId, worldX, 0f, worldZ, yaw, scale);
		}

		_stageProgress = points.Count == 0 ? 1f : _decorationPlantIndex / (float)points.Count;
		return _decorationPlantIndex >= points.Count;
	}

	private bool RunFinishing()
	{
		_editorApi.ResetWorkspaceFileWatchTimestamps();
		_editorApi.RefreshEditorAfterTerrainChange(true);
		_editorApi.MarkDocumentModified();
		_stageProgress = 1f;
		return true;
	}

	public readonly record struct AnchorCell(int CellX, int CellZ, int ClearRadius);

	public readonly record struct MstEdge(int From, int To);

	public readonly record struct CellPosition(int X, int Z);
}
