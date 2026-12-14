using System;
using System.Collections.Generic;
using System.Numerics;
using Realm.Ecs;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Meta;
using Realm.Ecs.Components.Tags;
using Realm.Shared.Maps;
using Realm.Shared.Metadata;

namespace Realm.ListenServer;

public class NeutralRespawnService
{
	private readonly LoadedMap _map;
	private readonly ServerGameAPI _api;
	private readonly ServerLog _log;
	private readonly List<NeutralPlacement> _placements = new();

	public NeutralRespawnService(LoadedMap map, ServerGameAPI api, ServerLog log)
	{
		_map = map;
		_api = api;
		_log = log;
	}

	public int PlacementCount => _placements.Count;

	public void Start()
	{
		_placements.Clear();

		ReadOnlySpan<UnitId> unowned = _api.GetUnitsOwnedByPlayer(0);
		for (int index = 0; index < unowned.Length; index++)
		{
			UnitId unit = unowned[index];
			if (!IsAlive(unit)) continue;

			Entity entity = new(unit.Value);
			if (!_map.World.TryGet<DefinitionId>(entity, out DefinitionId definition)) continue;

			UnitMetadata? metadata = _map.Catalog.FindUnitOrBuilding(definition.Value);
			if (metadata == null || metadata.RespawnSeconds <= 0f) continue;

			Vector3 position = _map.World.TryGet<Position>(entity, out Position placed) ? placed.Value : Vector3.Zero;

			_placements.Add(new NeutralPlacement
			{
				TemplateId = definition.Value,
				Position = position,
				RespawnSeconds = metadata.RespawnSeconds,
				Living = unit,
				RespawnTimer = 0f
			});
		}
	}

	public void Step(float deltaSeconds)
	{
		if (deltaSeconds <= 0f) return;

		for (int index = 0; index < _placements.Count; index++)
		{
			NeutralPlacement placement = _placements[index];
			if (IsAlive(placement.Living)) continue;
			if (placement.RespawnSeconds <= 0f) continue;
			if (placement.RespawnTimer <= 0f) continue;

			placement.RespawnTimer -= deltaSeconds;
			if (placement.RespawnTimer > 0f) continue;

			placement.RespawnTimer = 0f;
			placement.Living = Spawn(placement);
		}
	}

	public void OnPlacementDestroyed(UnitId victim)
	{
		int index = IndexOfLiving(victim);
		if (index < 0) return;

		NeutralPlacement placement = _placements[index];
		placement.Living = UnitId.Invalid;
		if (placement.RespawnSeconds > 0f) placement.RespawnTimer = placement.RespawnSeconds;
	}

	private UnitId Spawn(NeutralPlacement placement)
	{
		UnitId unit = _api.SpawnUnitForPlayer(
			placement.TemplateId,
			new Vector2(placement.Position.X, placement.Position.Z),
			0,
			executeSpawnShader: true,
			bypassPopulation: true);

		if (!unit.IsValid)
		{
			_log.Write($"The board places the neutral unit '{placement.TemplateId}' at {placement.Position.X}, {placement.Position.Z} but it could not be spawned.");
		}

		return unit;
	}

	private int IndexOfLiving(UnitId victim)
	{
		for (int index = 0; index < _placements.Count; index++)
		{
			NeutralPlacement placement = _placements[index];
			if (placement.Living.IsValid && placement.Living.Value == victim.Value) return index;
		}

		return -1;
	}

	private bool IsAlive(UnitId unit)
	{
		if (!unit.IsValid) return false;

		Entity entity = new(unit.Value);
		if (!_map.World.IsAlive(entity)) return false;

		return !_map.World.Has<Dead>(entity);
	}

	private class NeutralPlacement
	{
		public string TemplateId = string.Empty;
		public Vector3 Position;
		public float RespawnSeconds;
		public UnitId Living;
		public float RespawnTimer;
	}
}
