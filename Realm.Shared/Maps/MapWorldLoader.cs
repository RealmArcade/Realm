using System.Collections.Generic;
using System.Numerics;
using Realm.Ecs;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Meta;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Components.Terrain;
using Realm.Ecs.Services;
using Realm.Shared.Metadata;
using Realm.Shared.Services;
using Realm.Shared.Simulation;
using Realm.Shared.Terrain;

namespace Realm.Shared.Maps;

public class LoadedMap : IDisposable
{
	public LoadedMap(SimulationContext simulation, DefinitionCatalog catalog, MapSaveData saveData)
	{
		Simulation = simulation;
		Catalog = catalog;
		SaveData = saveData;
	}

	public SimulationContext Simulation { get; }

	public EcsWorld World => Simulation.World;

	public DefinitionCatalog Catalog { get; }

	public MapSaveData SaveData { get; }

	public Entity WorldEntity { get; set; } = Entity.Null;

	public Entity[] PlayerEntities { get; } = new Entity[EcsWorld.MAX_PLAYERS];

	public MapMetadata Metadata => Catalog.Metadata;

	public int Width { get; set; }

	public int Depth { get; set; }

	public int PlayerCount { get; set; }

	public int UnitCount { get; set; }

	public int PropCount { get; set; }

	public bool HasNavMesh { get; set; }

	public List<string> Warnings { get; } = new();

	public PlayerEntity GetPlayerEntity(int playerSlot) => MatchRoster.ResolvePlayer(PlayerEntities, playerSlot);

	public void Dispose() => Simulation.Dispose();
}

public static class MapWorldLoader
{
	private const int MinimumGridSize = 32;
	private const int MaximumGridSize = 512;
	private const int GridSizeMultiple = 32;
	private const float DefaultGridSize = 128f;

	private const float PlacedLootGroundOffset = 0.1f;

	public static LoadedMap Load(string mapFolderPath, IReadOnlyList<MatchRosterSeat>? roster = null)
	{
		LoadedMap loaded = LoadShell(mapFolderPath);
		MapStringTable.Install(loaded.Metadata.Strings);
		try
		{
			Seat(loaded, roster);
			return loaded;
		}
		catch
		{
			loaded.Dispose();
			throw;
		}
	}

	public static LoadedMap LoadShell(string mapFolderPath)
	{
		string folder = Path.GetFullPath(mapFolderPath);
		if (!Directory.Exists(folder))
		{
			throw new DirectoryNotFoundException($"The map folder '{folder}' does not exist.");
		}

		MapMetadata metadata = MapFileService.LoadMetadata(folder);
		MapSaveData saveData = MapFileService.LoadTerrain(folder);
		DefinitionCatalog catalog = DefinitionCatalog.Build(metadata);

		var simulation = new SimulationContext();
		var loaded = new LoadedMap(simulation, catalog, saveData);

		try
		{
			MapCombatTuning.Apply(simulation, metadata, loaded.Warnings);
			catalog.BindTo(simulation.MapRules);
			ApplyMapRules(simulation.MapRules, metadata.MapProperties);

			DetermineGridSize(metadata, saveData, out int width, out int depth);
			loaded.Width = width;
			loaded.Depth = depth;

			Entity worldEntity = simulation.World.Create();
			loaded.WorldEntity = worldEntity;
			simulation.WorldEntity = worldEntity;

			ReservePlayerEntities(loaded);

			TerrainState terrain = BuildTerrain(folder, width, depth);
			simulation.TerrainNavMeshService.BakeNavMesh(ref terrain);
			loaded.HasNavMesh = terrain.NavMesh != null;
			simulation.World.Add(worldEntity, terrain);

			SpawnPlacedProps(loaded);
			SpawnPlacedItems(loaded);
			return loaded;
		}
		catch
		{
			loaded.Dispose();
			throw;
		}
	}

	public static void Seat(LoadedMap loaded, IReadOnlyList<MatchRosterSeat>? roster = null)
	{
		if (loaded.PlayerCount > 0) return;

		SpawnPlayers(loaded, roster);
		SpawnPlacedUnits(loaded);
	}

	/// <summary>
	///     States the rules a match runs under from the declarations the map itself carries, so both processes hold the
	///     same answers without either holding a second copy that can drift.
	/// </summary>
	/// <param name="rules">The rules catalog of this process's match.</param>
	/// <param name="properties">The map's own properties, or null when the map states none.</param>
	public static void ApplyMapRules(MapRulesCatalog rules, MapInfoMetadata? properties)
	{
		rules.SetUnitBarVisibility(
			properties?.ShowUnitHealthBar ?? true,
			properties?.ShowUnitManaBar ?? false,
			properties?.ShowUnitLevel ?? false);

		rules.SetInventorySlotLimit(properties?.InventorySlots ?? MapRulesCatalog.DefaultInventorySlotLimit);
	}

	public static void DetermineGridSize(MapMetadata? metadata, MapSaveData? saveData, out int width, out int depth)
	{
		float declaredWidth = metadata?.MapProperties?.MapWidth ?? 0f;
		float declaredDepth = metadata?.MapProperties?.MapHeight ?? 0f;

		if (declaredWidth <= 0f) declaredWidth = saveData?.Width > 0 ? saveData.Width : DefaultGridSize;
		if (declaredDepth <= 0f) declaredDepth = saveData?.Depth > 0 ? saveData.Depth : DefaultGridSize;

		width = Math.Clamp((int)Math.Round(declaredWidth / GridSizeMultiple) * GridSizeMultiple, MinimumGridSize, MaximumGridSize);
		depth = Math.Clamp((int)Math.Round(declaredDepth / GridSizeMultiple) * GridSizeMultiple, MinimumGridSize, MaximumGridSize);
	}

	private static TerrainState BuildTerrain(string folder, int width, int depth)
	{
		var state = new TerrainState(
			width,
			depth,
			TerrainState.DefaultQuadSize,
			TerrainState.DefaultCellSize,
			new TerrainCell[width, depth],
			new int[width, depth],
			null,
			null);

		ReadHeights(folder, ref state, width, depth);
		ReadWater(folder, ref state);
		ReadPathing(folder, ref state, width, depth);
		return state;
	}

	private static void ReadHeights(string folder, ref TerrainState state, int width, int depth)
	{
		float[]? heights = MapTerrainFiles.TryReadHeights(folder, out int imageWidth, out int imageHeight);
		if (heights == null) return;

		if (imageWidth != width || imageHeight != depth)
		{
			throw new InvalidDataException(
				$"'{MapTerrainFiles.HeightsFileName}' describes a {imageWidth}x{imageHeight} grid but the map declares {width}x{depth}. The height image and the map size have to agree.");
		}

		state.Cells = MapTerrainFiles.CellsFromHeights(heights, width, depth);
	}

	private static void ReadWater(string folder, ref TerrainState state)
	{
		float[]? water = MapTerrainFiles.TryReadWater(folder, out int imageWidth, out int imageHeight);
		if (water == null || state.Cells == null) return;

		if (imageWidth != state.Cells.GetLength(0) || imageHeight != state.Cells.GetLength(1))
		{
			throw new InvalidDataException(
				$"'{MapTerrainFiles.WaterFileName}' describes a {imageWidth}x{imageHeight} grid but the height image describes {state.Cells.GetLength(0)}x{state.Cells.GetLength(1)}. The two images have to agree.");
		}

		MapTerrainFiles.ApplyWater(water, imageWidth, imageHeight, state.Cells);
	}

	private static void ReadPathing(string folder, ref TerrainState state, int width, int depth)
	{
		int[,]? pathingCodes = state.PathingCodes;
		if (pathingCodes == null) return;

		byte[]? pathing = MapTerrainFiles.TryReadPathing(folder, out int imageWidth, out int imageHeight);
		if (pathing == null)
		{
			int defaultCode = TerrainPathing.DefaultPathingCodeByWaterType(WaterType.None);
			for (int z = 0; z < depth; z++)
			{
				for (int x = 0; x < width; x++)
				{
					pathingCodes[x, z] = defaultCode;
				}
			}

			return;
		}

		MapTerrainFiles.ApplyPathing(pathing, imageWidth, imageHeight, pathingCodes, width, depth);
	}

	private static void SpawnPlayers(LoadedMap loaded, IReadOnlyList<MatchRosterSeat>? roster)
	{
		EcsWorld world = loaded.World;
		SimulationContext simulation = loaded.Simulation;

		if (simulation.PlayerResourceService.GoldResourceId == default)
		{
			simulation.PlayerResourceService.GoldResourceId = "gold".AsResourceId(simulation.DefinitionManager);
			simulation.PlayerResourceService.WoodResourceId = "wood".AsResourceId(simulation.DefinitionManager);
			simulation.PlayerResourceService.StoneResourceId = "stone".AsResourceId(simulation.DefinitionManager);
		}

		ScriptPlayer[] players = MatchRoster.CreateDefaultPlayers();
		MatchRoster.SeatPlayers(players, roster);
		var mappingState = new NetworkMappingState(new Dictionary<int, Entity>(), new Dictionary<int, int>(), new Dictionary<int, Entity>());

		for (int index = 0; index < EcsWorld.MAX_PLAYERS; index++)
		{
			Entity playerEntity = loaded.PlayerEntities[index];
			world.Add(playerEntity, new Player());
			world.Add(playerEntity, new UnitOwnerPlayer(index));
			world.Add(playerEntity, new Name(players[index].Name));
			world.Add(playerEntity, new PlayerResources(new Dictionary<ResourceId, int>
			{
				{ simulation.PlayerResourceService.GoldResourceId, (int)players[index].Gold },
				{ simulation.PlayerResourceService.WoodResourceId, (int)players[index].Wood },
				{ simulation.PlayerResourceService.StoneResourceId, (int)players[index].Stone }
			}));
			world.Add(playerEntity, new PlayerPopulation(0, 0));
			world.Add(playerEntity, new SpellCooldowns(null));
			world.Add(playerEntity, new PlayerUpgrades(false, false, false));
			world.Add(playerEntity, new PlayerTeam(players[index].Team, players[index].TeamNameStringId));
			world.GetBuffer<ScriptPlayer>().Set(index, in players[index]);

			loaded.PlayerEntities[index] = playerEntity;
			mappingState.PlayerEntities![index] = playerEntity;
		}

		loaded.PlayerCount = loaded.PlayerEntities.Length;
		world.SetOrAdd(loaded.WorldEntity, new ScriptPlayersState(players));
		world.SetOrAdd(loaded.WorldEntity, BuildTeamRelationshipMatrix(players));
		world.SetOrAdd(loaded.WorldEntity, mappingState);
	}

	/// <summary>
	///     Answers who starts out as whose ally from the seats the match was given. A team is a side, so two seated players
	///     sharing a non-zero team are allied and the rest are enemies, which is the same reading a lobby's team selector
	///     is making. The result is written as the world's relationship table rather than left to the fallback, because a
	///     table that exists is the one combat and every screen ask, and an empty one would overrule the teams with
	///     "nobody is anything to anybody". Every pair is decided, so the answer a screen draws from the table is the same
	///     answer the authority fights by, and a slot that belongs to no team, such as the neutral slot, is nobody's ally.
	/// </summary>
	/// <param name="players">The seated player slots, with their teams already applied.</param>
	private static PlayerRelationshipMatrix BuildTeamRelationshipMatrix(ScriptPlayer[] players)
	{
		var relationships = new PlayerRelationshipMatrix();

		for (int playerIndex = 0; playerIndex < players.Length; playerIndex++)
		{
			for (int otherPlayerIndex = playerIndex + 1; otherPlayerIndex < players.Length; otherPlayerIndex++)
			{
				int team = players[playerIndex].Team;
				int otherTeam = players[otherPlayerIndex].Team;

				relationships.SetRelationship(
					playerIndex,
					otherPlayerIndex,
					team != 0 && team == otherTeam ? PlayerRelationship.Ally : PlayerRelationship.Enemy);
			}
		}

		return relationships;
	}

	/// <summary>
	///     Creates the player entities before the map places anything. A player slot is read through its entity id everywhere
	///     the shared memory indexes a player, so the seats have to hold the first entity ids after the world entity: a board
	///     that places a thousand props first would otherwise put every player beyond the arrays that describe them.
	/// </summary>
	/// <param name="loaded">The map that is being loaded.</param>
	private static void ReservePlayerEntities(LoadedMap loaded)
	{
		EcsWorld world = loaded.World;

		for (int index = 0; index < EcsWorld.MAX_PLAYERS; index++)
		{
			loaded.PlayerEntities[index] = world.Create();
		}
	}

	private static void SpawnPlacedUnits(LoadedMap loaded)
	{
		EcsWorld world = loaded.World;
		MapSaveData saveData = loaded.SaveData;

		if (saveData.Units == null) return;

		for (int index = 0; index < saveData.Units.Count; index++)
		{
			UnitSaveData unit = saveData.Units[index];
			Entity entity = UnitEntityFactory.CreateFromMetadata(
				world,
				loaded.Catalog,
				unit.TemplateId,
				new Vector3(unit.PosX, unit.PosY, unit.PosZ),
				unit.RotationY,
				unit.Scale,
				loaded.GetPlayerEntity(unit.Player),
				bypassPopulation: false,
				level: unit.Level);

			if (entity == Entity.Null)
			{
				loaded.Warnings.Add($"The map places '{unit.TemplateId}' but declares no such unit or building template.");
				continue;
			}

			world.SetOrAdd(entity, new UnitOwnerPlayer(unit.Player));
			loaded.UnitCount++;
		}
	}

	private static void SpawnPlacedProps(LoadedMap loaded)
	{
		EcsWorld world = loaded.World;
		MapSaveData saveData = loaded.SaveData;

		if (saveData.Props == null) return;

		for (int index = 0; index < saveData.Props.Count; index++)
		{
			PropSaveData prop = saveData.Props[index];
			PropEntityFactory.Create(
				world,
				loaded.Catalog,
				prop.TemplateId,
				cleanId: null,
				new Vector3(prop.PosX, prop.PosY, prop.PosZ),
				prop.RotationY,
				prop.Scale,
				collisionRadius: 0f,
				level: prop.Level);
			loaded.PropCount++;
		}
	}

	private static void SpawnPlacedItems(LoadedMap loaded)
	{
		EcsWorld world = loaded.World;
		MapSaveData saveData = loaded.SaveData;

		if (saveData.Items == null) return;

		SimulationContext simulation = loaded.Simulation;
		bool hasTerrain = loaded.WorldEntity != Entity.Null && world.IsAlive(loaded.WorldEntity) && world.Has<TerrainState>(loaded.WorldEntity);
		TerrainState terrain = hasTerrain ? world.Get<TerrainState>(loaded.WorldEntity) : default;

		for (int index = 0; index < saveData.Items.Count; index++)
		{
			ItemSaveData item = saveData.Items[index];
			if (loaded.Catalog.FindItem(item.TemplateId) == null)
			{
				loaded.Warnings.Add($"The map places '{item.TemplateId}' but declares no such item template.");
				continue;
			}

			var position = new Vector3(item.PosX, item.PosY, item.PosZ);
			if (hasTerrain)
			{
				simulation.TerrainNavMeshService.GetHeightAndNormal(terrain, position.X, position.Z, out float groundHeight, out _);
				position = new Vector3(position.X, groundHeight + PlacedLootGroundOffset, position.Z);
			}

			Entity entity = world.Create(new Position(position), new GroundLoot(0, item.TemplateId, 1, 0f, GroundLootService.DefaultPickupRadius, false, -1));
			ref GroundLoot placed = ref world.Get<GroundLoot>(entity);
			placed.UniqueId = entity.Id;
		}
	}
}

