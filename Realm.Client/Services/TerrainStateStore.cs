using System;
using Realm.Ecs;
using Realm.Ecs.Components.Terrain;

namespace Realm.Client.Services;

public static class TerrainStateStore
{
	private const int DefaultDimension = 128;

	public static TerrainState Read()
	{
		if (GameContext.Host != null
		    && GameContext.World is { } world
		    && world.IsAlive(GameContext.Simulation.WorldEntity)
		    && world.Has<TerrainState>(GameContext.Simulation.WorldEntity))
		{
			return world.Get<TerrainState>(GameContext.Simulation.WorldEntity);
		}

		return new TerrainState(DefaultDimension, DefaultDimension, TerrainState.DefaultQuadSize, TerrainState.DefaultCellSize,
			(TerrainCell[,]?)null, null, null, null);
	}

	public static void SetQuadSize(float quadSize) =>
		WriteScalar(state => new TerrainState(state.Width, state.Depth, quadSize, state.CellSize,
			state.Cells, state.PathingCodes, state.NavMesh, state.NavMeshQuery));

	public static void SetCellSize(float cellSize) =>
		WriteScalar(state => new TerrainState(state.Width, state.Depth, state.QuadSize, cellSize,
			state.Cells, state.PathingCodes, state.NavMesh, state.NavMeshQuery));

	public static void SetWidth(int width) =>
		WriteScalar(state => new TerrainState(width, state.Depth, state.QuadSize, state.CellSize,
			state.Cells, state.PathingCodes, state.NavMesh, state.NavMeshQuery));

	public static void SetDepth(int depth) =>
		WriteScalar(state => new TerrainState(state.Width, depth, state.QuadSize, state.CellSize,
			state.Cells, state.PathingCodes, state.NavMesh, state.NavMeshQuery));

	public static void ReplaceGrid(TerrainCell[,]? cells, int[,]? pathingCodes) =>
		Write(state =>
		{
			int width = state.Width;
			int depth = state.Depth;

			if (cells != null)
			{
				width = cells.GetLength(0);
				depth = cells.GetLength(1);
			}
			else if (pathingCodes != null)
			{
				width = pathingCodes.GetLength(0);
				depth = pathingCodes.GetLength(1);
			}

			return new TerrainState(width, depth, state.QuadSize, state.CellSize,
				cells ?? state.Cells, pathingCodes ?? state.PathingCodes, state.NavMesh, state.NavMeshQuery);
		});

	public static void ReplaceGrid(int width, int depth, float quadSize, TerrainCell[,] cells, int[,] pathingCodes) =>
		Write(state => new TerrainState(width, depth, quadSize, state.CellSize,
			cells, pathingCodes, state.NavMesh, state.NavMeshQuery));

	public static void BakeNavMesh()
	{
		if (GameContext.Host == null
		    || GameContext.World is not { } world
		    || !world.IsAlive(GameContext.Simulation.WorldEntity)
		    || !world.Has<TerrainState>(GameContext.Simulation.WorldEntity))
		{
			return;
		}

		ref var state = ref world.Get<TerrainState>(GameContext.Simulation.WorldEntity);
		GameContext.Simulation.TerrainNavMeshService.BakeNavMesh(ref state);
		world.Set(GameContext.Simulation.WorldEntity, state);
	}

	private static EcsWorld World => GameContext.World
		?? throw new InvalidOperationException("Terrain state changed before a world existed.");

	private static void WriteScalar(Func<TerrainState, TerrainState> build)
	{
		ref var current = ref World.Get<TerrainState>(GameContext.Simulation.WorldEntity);
		World.Set(GameContext.Simulation.WorldEntity, build(current));
	}

	private static void Write(Func<TerrainState, TerrainState> build)
	{
		if (GameContext.Host == null
		    || GameContext.World is not { } world
		    || !world.IsAlive(GameContext.Simulation.WorldEntity)
		    || !world.Has<TerrainState>(GameContext.Simulation.WorldEntity))
		{
			return;
		}

		ref var current = ref world.Get<TerrainState>(GameContext.Simulation.WorldEntity);
		world.Set(GameContext.Simulation.WorldEntity, build(current));
	}
}
