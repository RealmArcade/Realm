using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Realm.Ecs;
using Realm.Ecs.Replication;
using DotRecast.Detour;
using Godot;
using Realm.Client.Network;
using Realm.Client.ReplaySystem;
using Realm.Client.Services;
using Realm.Client.UI;
using Realm.Client.UI.MapEditor;
using Realm.Client.Utils;
using Realm.Client.VFX;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Combat;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Meta;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Stats;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Components.Terrain;
using Realm.Ecs.Services;
using Realm.Shared.Network;
using Realm.Shared.Services;
using Realm.Shared.Textures;
using Environment = Godot.Environment;
using FileAccess = System.IO.FileAccess;
using Realm.Shared.Abilities;

namespace Realm.Client.Core;
public partial class GameHost
{
	public void StopRecording()
	{
		GameContext.ReplayService?.StopRecording();
	}

	public override void _ExitTree()
	{
		LogGameStabilitySummary();

		StopRecording();

		if (_joinedSession != null && ReferenceEquals(GameContext.ServerSession, _joinedSession))
		{
			GameContext.ServerSession?.Stop();
			GameContext.DetachServerSession();
		}

		_pendingUnitViewRemovals.Clear();

		if (GodotObject.IsInstanceValid(_cinematicOverlay)) _cinematicOverlay!.ClearContent();
		_cinematicOverlay = null;

		if (!GameContext.GlobalScope.IsDisposed)
		{
			GameContext.MapAutosaveService.FlushPendingWrites(TimeSpan.FromSeconds(2));
			GameContext.MapHistoryService.WaitForQueue(TimeSpan.FromSeconds(2));
		}

		GameContext.Dispose();
		GameContext.UnregisterHost(this);
	}

	private void LogGameStabilitySummary()
	{
		if ((Multiplayer.MultiplayerPeer == null || Multiplayer.IsServer()) && GameContext.PerformanceTrackingService.TrackerTickDurations != null && GameContext.PerformanceTrackingService.TrackerTickDurations.Count >= 30)
		{
			HostStabilityTracker.AddGameSummary(new GameStabilitySummary
			{
				AvgTickMs = HostStabilityTracker.CalculateAverage(GameContext.PerformanceTrackingService.TrackerTickDurations),
				MedianTickMs = HostStabilityTracker.CalculateMedian(GameContext.PerformanceTrackingService.TrackerTickDurations),
				MaxTickMs = HostStabilityTracker.CalculateMax(GameContext.PerformanceTrackingService.TrackerTickDurations),
				AvgApiMs = HostStabilityTracker.CalculateAverage(GameContext.PerformanceTrackingService.TrackerApiDurations),
				MedianApiMs = HostStabilityTracker.CalculateMedian(GameContext.PerformanceTrackingService.TrackerApiDurations),
				MaxApiMs = HostStabilityTracker.CalculateMax(GameContext.PerformanceTrackingService.TrackerApiDurations)
			});
		}
	}

	private void CreateGround()
	{
		if (!GameContext.SessionState.IsMapEditorMode)
		{
			string? activeMapName = GameContext.Lobby?.ActiveMapName;
			if (!string.IsNullOrEmpty(activeMapName))
			{
				string? resolvedDirectory = ResolveMapDirectory(activeMapName);
				if (!string.IsNullOrEmpty(resolvedDirectory) && GameContext.MapStorageService != null)
					GameContext.MapStorageService.CurrentMapDirectory = resolvedDirectory;
			}
		}

		ClearExistingGround();

		if (GameContext.SessionState.IsMapEditorMode || GameContext.SaveLoadService.IsLoadingMap)
		{
			CreateEditableGround();
			return;
		}

		if (!ShouldCreateRuntimeGround()) return;

		string? rawMapName = GameContext.Lobby?.ActiveMapName;
		if (string.IsNullOrEmpty(rawMapName)) return;

		string terrainPath = ResolveTerrainPath(rawMapName);

		CreateRuntimeGround(terrainPath);
	}

	private void ClearExistingGround()
	{
		var toRemove = new List<Node>();
		foreach (var child in GetChildren())
		{
			if (child.Name.ToString().StartsWith("Ground")) toRemove.Add(child);
		}

		foreach (var child in toRemove)
		{
			RemoveChild(child);
			child.QueueFree();
		}

		GroundTerrain = null;
	}

	private void CreateEditableGround()
	{
		var terrainNode = new EditableTerrain();
		terrainNode.Name = "Ground";
		AddChild(terrainNode);
		GroundTerrain = terrainNode;
	}

	private bool ShouldCreateRuntimeGround()
	{
		return GameContext.Lobby != null && (GameContext.Lobby.IsGameStarted || IsBuildingMatchWorld);
	}

	private string ResolveTerrainPath(string rawMapName)
	{
		string? resolvedDir = ResolveMapDirectory(rawMapName);
		if (!string.IsNullOrEmpty(resolvedDir))
			return Path.Combine(resolvedDir, "terrain.json");

		string normalizedRawMapName = rawMapName.Replace('\\', '/');
		string explicitPath = TryGetExplicitTerrainPath(normalizedRawMapName);
		if (!string.IsNullOrEmpty(explicitPath)) return explicitPath;

		return FallbackTerrainPath(rawMapName);
	}

	private string TryGetExplicitTerrainPath(string normalizedRawMapName)
	{
		if (!normalizedRawMapName.StartsWith("user://") && !normalizedRawMapName.StartsWith("res://") && !Path.IsPathRooted(normalizedRawMapName))
			return string.Empty;

		string checkDir = normalizedRawMapName;
		if (normalizedRawMapName.StartsWith("user://") || normalizedRawMapName.StartsWith("res://"))
			checkDir = ProjectSettings.GlobalizePath(normalizedRawMapName);

		return Directory.Exists(checkDir) ? Path.Combine(checkDir, "terrain.json") : string.Empty;
	}

	private string FallbackTerrainPath(string rawMapName)
	{
		string normalizedMapName = rawMapName.ToLower().Trim();
		string mapDir = $"res://Maps/{normalizedMapName}";
		if (Directory.Exists(ProjectSettings.GlobalizePath(mapDir)))
			return $"res://Maps/{normalizedMapName}/terrain.json";

		string userDir = ProjectSettings.GlobalizePath($"user://maps/{normalizedMapName}");
		if (Directory.Exists(userDir))
			return $"user://maps/{normalizedMapName}/terrain.json";

		return $"res://Maps/{normalizedMapName}/terrain.json";
	}

	private void CreateRuntimeGround(string terrainPath)
	{
		var activeTerrainNode = new RuntimeTerrain();
		activeTerrainNode.Name = "Ground";
		AddChild(activeTerrainNode);
		GroundTerrain = activeTerrainNode;

		string targetPath = terrainPath.StartsWith("user://") || terrainPath.StartsWith("res://")
			? ProjectSettings.GlobalizePath(terrainPath)
			: terrainPath;

		if (!File.Exists(targetPath)) return;

		if (IsBuildingMatchWorld || _worldBuildRunning) return;

		LoadMapFromFile(terrainPath, true, false);
	}

	public void SetSkyboxTexture(string path)
	{
		var worldEnv = GetNodeOrNull<WorldEnvironment>("WorldEnvironment");
		if (worldEnv == null || worldEnv.Environment == null) return;

		path ??= string.Empty;
		EditorSkyboxPath = path;

		var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://Assets/shaders/map_panorama.gdshader") };
		Texture2D? skyTexture = string.IsNullOrEmpty(path) ? null : LoadSkyboxTexture(GetSkyboxFullPath(path));

		if (skyTexture != null)
		{
			material.SetShaderParameter("panorama", skyTexture);
			material.SetShaderParameter("use_panorama", true);
		}
		else
		{
			if (!string.IsNullOrEmpty(path)) GD.PushWarning($"[Skybox] '{path}' could not be loaded, drawing the gradient sky instead.");
			material.SetShaderParameter("use_panorama", false);
		}

		GameContext.EnvironmentService?.ApplyCurrentSkyParameters(material);

		worldEnv.Environment.Sky = new Sky { SkyMaterial = material, RadianceSize = Sky.RadianceSizeEnum.Size64, ProcessMode = Sky.ProcessModeEnum.Incremental };
		worldEnv.Environment.BackgroundMode = Environment.BGMode.Sky;
	}

	private string GetSkyboxFullPath(string path)
	{
		if (path.StartsWith("res://") || File.Exists(path)) return path;

		string? mapDirectory = GameContext.MapStorageService.CurrentMapDirectory;
		if (!string.IsNullOrEmpty(mapDirectory))
		{
			string mapSky = Path.Combine(mapDirectory, path);
			if (File.Exists(mapSky)) return mapSky;
		}

		string wsPath = MapWorkspaceService.GetActiveWorkspacePath();
		string fullPath = Path.Combine(wsPath, path.Replace('/', Path.DirectorySeparatorChar));
		if (File.Exists(fullPath)) return fullPath;

		fullPath = Path.Combine(wsPath, "Assets", "skyboxes", Path.GetFileName(path));
		if (File.Exists(fullPath)) return fullPath;

		string rtexName = Path.GetFileNameWithoutExtension(path) + ".rtex";
		string rtexCandidate = Path.Combine(wsPath, "Assets", "skyboxes", rtexName);
		if (File.Exists(rtexCandidate)) return rtexCandidate;

		return path;
	}

	private Texture2D? LoadSkyboxTexture(string fullPath)
	{
		if (fullPath.StartsWith("res://"))
		{
			return ResourceLoader.Exists(fullPath) ? GD.Load<Texture2D>(fullPath) : null;
		}

		if (!File.Exists(fullPath)) return null;

		if (fullPath.EndsWith(".rtex", StringComparison.OrdinalIgnoreCase))
		{
			byte[]? webpBytes = RtexFile.GetLayer(File.ReadAllBytes(fullPath), 0);
			if (webpBytes != null && webpBytes.Length > 0)
			{
				var img = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
				if (img.LoadWebpFromBuffer(webpBytes) != Error.Ok) img.LoadPngFromBuffer(webpBytes);
				return ImageTexture.CreateFromImage(img);
			}

			return null;
		}

		var standardImg = Image.LoadFromFile(fullPath);
		return standardImg != null ? ImageTexture.CreateFromImage(standardImg) : null;
	}

	public void SetupSkybox()
	{
		SetSkyboxTexture(EditorSkyboxPath);
	}

	private LootItem3D? FindLootItemInParentChain(Node? node)
	{
		while (node != null)
		{
			if (node is LootItem3D loot)
			{
				return loot;
			}

			node = node.GetParent();
		}

		return null;
	}

	private Prop3D? FindProp3DInParentChain(Node? node)
	{
		while (node != null)
		{
			if (node is Prop3D prop)
			{
				return prop;
			}

			node = node.GetParent();
		}

		return null;
	}

	private void RemoveIfHas<T>(Entity entity) where T : unmanaged
	{
		if (World.Has<T>(entity)) World.Remove<T>(entity);
	}

	public void ClearUnitOrders(Entity entity)
	{
		UnitOrderService.ClearOrders(World, entity);
	}

	private void StopGatheringMovement(Entity entity)
	{
		if (World.IsAlive(entity))
		{
			if (World.Has<MoveTo>(entity)) World.Remove<MoveTo>(entity);
		}
	}

	private Prop3D? FindNearbyResourceNode(Vector3 pos, string type, float radius)
	{
		Prop3D? closest = null;
		float closestDist = radius;
		foreach (var prop in AllProps)
		{
			if (GodotObject.IsInstanceValid(prop))
			{
				string? pType = prop.PropId switch
				{
					"goldmine" => "gold",
					"tree" => "wood",
					"rock" => "stone",
					_ => null
				};

				if (pType == type)
				{
					float d = pos.DistanceTo(prop.GlobalPosition);
					if (d < closestDist)
					{
						closestDist = d;
						closest = prop;
					}
				}
			}
		}

		return closest;
	}

	private const float ResourceNodeClickReach = 20f;

	private const float LootClickReach = 40f;

	public bool TryFindResourceNodeAt(Vector3 worldPosition, out Entity nodeEntity)
	{
		Entity found = Entity.Null;
		var clickPosition = new System.Numerics.Vector3(worldPosition.X, worldPosition.Y, worldPosition.Z);
		float closestDistance = ResourceNodeClickReach;

		var query = QueryCache.AllPropIdentityAndPositionQuery;
		World.Query(in query, (Entity entity, ref Position position, ref PropIdentity identity) =>
		{
			if (GetPropResourceType(identity.PropId) == null) return;

			float distance = System.Numerics.Vector3.Distance(position.Value, clickPosition);
			if (distance >= closestDistance) return;

			closestDistance = distance;
			found = entity;
		});

		nodeEntity = found;
		return nodeEntity != Entity.Null;
	}

	public bool TryFindLootItemAt(Vector3 worldPosition, out LootItem3D? lootItem)
	{
		LootItem3D? closest = null;
		float closestDistance = LootClickReach;

		foreach (LootItem3D candidate in AllLootItems)
		{
			if (candidate == null || !GodotObject.IsInstanceValid(candidate) || !candidate.Visible) continue;

			Vector3 candidatePosition = candidate.GlobalPosition;
			float distance = new Vector2(candidatePosition.X - worldPosition.X, candidatePosition.Z - worldPosition.Z).Length();
			if (distance >= closestDistance) continue;

			closestDistance = distance;
			closest = candidate;
		}

		lootItem = closest;
		return lootItem != null;
	}

	public bool TryIssuePickupCommandAt(Vector3 worldPosition, bool isQueued = false)
	{
		if (GameContext.PerspectiveFilter.IsSpectating) return false;
		if (!TryFindLootItemAt(worldPosition, out LootItem3D? lootItem) || lootItem == null) return false;

		IssuePickupCommand(lootItem, isQueued);
		return true;
	}

	public void IssuePickupCommand(LootItem3D lootItem, bool isQueued = false)
	{
		if (GameContext.PerspectiveFilter.IsSpectating) return;
		if (lootItem == null || !GodotObject.IsInstanceValid(lootItem)) return;
		if (SelectedUnits.Count == 0 || lootItem.Entity == Entity.Null || !World.IsAlive(lootItem.Entity)) return;

		int localPlayerIndex = GameContext.PerspectiveFilter.ControlledPlayerIndex;
		if (localPlayerIndex <= 0) return;

		var targetIds = new List<int>();
		foreach (Unit3D unit in SelectedUnits)
		{
			if (unit.IsBuilding || unit.Player != localPlayerIndex || !CanCommandUnit(unit)) continue;
			targetIds.Add(GetServerEntityId(unit.Entity));
		}

		if (targetIds.Count == 0) return;

		Vector3 lootPosition = lootItem.GlobalPosition;
		SpawnTargetIndicator(lootPosition, new Color(0.85f, 0.75f, 0.25f));
		GameContext.InGameHud?.ShowFeedbackText(TranslationServer.Translate("Picking up"), new Color(0.85f, 0.75f, 0.25f));

		int lootServerEntityId = lootItem.UniqueId > 0 ? lootItem.UniqueId : GetServerEntityId(lootItem.Entity);
		SubmitOrderCommand(isQueued ? "pickup_queued" : "pickup", targetIds, lootPosition, lootServerEntityId, string.Empty);
	}

	public void IssueDropItemCommand(Vector3 position, string itemId, int charges, Unit3D? recipient = null)
	{
		if (GameContext.PerspectiveFilter.IsSpectating) return;
		if (string.IsNullOrWhiteSpace(itemId)) return;

		Unit3D? focusedUnit = GetFocusedSelectedUnit();
		if (focusedUnit == null || !GodotObject.IsInstanceValid(focusedUnit)) return;
		if (focusedUnit.IsBuilding) return;
		if (!GameContext.PerspectiveFilter.CanControl(focusedUnit.Player)) return;
		if (!CanCommandUnit(focusedUnit)) return;

		int serverEntityId = GetServerEntityId(focusedUnit.Entity);
		if (serverEntityId <= 0) return;

		int recipientEntityId = 0;
		string itemName = itemId;
		if (recipient != null)
		{
			if (recipient.Entity == focusedUnit.Entity)
			{
				GameContext.InGameHud?.ShowFeedbackText(TranslationServer.Translate("A unit cannot hand an item to itself, click the ground to put it down"), new Color(0.9f, 0.4f, 0.1f));
				return;
			}

			recipientEntityId = GetServerEntityId(recipient.Entity);
		}

		var targetIds = new List<int> { serverEntityId };
		SpawnTargetIndicator(position, new Color(0.85f, 0.75f, 0.25f));
		SubmitOrderCommand("drop_item", targetIds, position, 0, DropItemArgument.Compose(itemId, charges, recipientEntityId));

		if (recipient != null && GameContext.InGameHud != null)
		{
			if (ItemRegistry.TryGetValue(itemId, out var itemMeta) && !string.IsNullOrEmpty(itemMeta.Name)) itemName = MapText.TranslateName(itemMeta.Name);
			string recipientName = MapText.TranslateName(UnitRegistry.TryGetValue(recipient.UnitId, out var unitMeta) && !string.IsNullOrEmpty(unitMeta.Name) ? unitMeta.Name : recipient.UnitId);
			GameContext.InGameHud.ShowFeedbackText(string.Format(TranslationServer.Translate("Handing {0} to {1}"), itemName, recipientName), new Color(0.85f, 0.75f, 0.25f));
		}
	}

	public bool TryIssueGatherCommandAt(Vector3 worldPosition, bool isQueued = false)
	{
		if (GameContext.PerspectiveFilter.IsSpectating) return false;
		if (!TryFindResourceNodeAt(worldPosition, out Entity nodeEntity)) return false;
		if (!HasSelectedResourceWorker()) return false;

		IssueGatherCommand(nodeEntity, isQueued);
		return true;
	}

	private bool HasSelectedResourceWorker()
	{
		foreach (Unit3D unit in SelectedUnits)
		{
			if (unit.IsBuilding || !GameContext.PerspectiveFilter.CanControl(unit.Player) || !CanCommandUnit(unit)) continue;
			if (GameContext.RegistryService.IsResourceWorkerUnit(unit.UnitId)) return true;
		}

		return false;
	}

	public void IssueGatherCommand(Entity propEntity, bool isQueued = false)
	{
		if (GameContext.PerspectiveFilter.IsSpectating) return;
		if (SelectedUnits.Count == 0 || propEntity == Entity.Null || !World.IsAlive(propEntity)) return;

		string propId = World.Has<PropIdentity>(propEntity) ? World.Get<PropIdentity>(propEntity).PropId : "";
		string? resType = GetPropResourceType(propId);
		if (resType == null) return;

		Vector3 propPos = Vector3.Zero;
		if (World.Has<Position>(propEntity))
		{
			var p = World.Get<Position>(propEntity).Value;
			propPos = new Vector3(p.X, p.Y, p.Z);
		}

		SpawnTargetIndicator(propPos, new Color(0.9f, 0.8f, 0.1f));
		GameContext.InGameHud?.ShowFeedbackText($"Gathering {resType.ToUpper()} from {propId}", new Color(0.9f, 0.8f, 0.1f));

		SubmitGatherOrderCommand(propEntity, propPos, isQueued);
	}

	private string? GetPropResourceType(string propId)
	{
		return GameContext.RegistryService.GetResourceTypeForNode(propId);
	}

	private void SubmitGatherOrderCommand(Entity propEntity, Vector3 propPos, bool isQueued)
	{
		int localPlayerIndex = GameContext.PerspectiveFilter.ControlledPlayerIndex;
		if (localPlayerIndex <= 0) return;
		var targetIds = new List<int>();
		foreach (var unit in SelectedUnits)
		{
			if (unit.IsBuilding || unit.Player != localPlayerIndex || !CanCommandUnit(unit)) continue;
			if (!GameContext.RegistryService.IsResourceWorkerUnit(unit.UnitId)) continue;
			targetIds.Add(GetServerEntityId(unit.Entity));
		}

		SubmitOrderCommand(isQueued ? "gather_queued" : "gather", targetIds, propPos, GetServerEntityId(propEntity), string.Empty);
	}

	public void IssueGatherCommand(Prop3D prop, bool isQueued = false)
	{
		if (prop != null && GodotObject.IsInstanceValid(prop))
		{
			IssueGatherCommand(prop.Entity, isQueued);
		}
	}

	private bool HasSelectedRepairerFor(Unit3D building)
	{
		if (building == null || !GodotObject.IsInstanceValid(building) || !building.IsBuilding) return false;
		if (building.Entity == Entity.Null || !World.IsAlive(building.Entity)) return false;
		if (!IsBuildingWorkAvailable(building.Entity)) return false;

		foreach (Unit3D unit in SelectedUnits)
		{
			if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.IsBuilding || !CanCommandUnit(unit)) continue;
			if (!World.TryGet(unit.Entity, out RepairWorker repairWorker) || repairWorker.HealthPercentPerSecond <= 0f) continue;
			if (GameContext.PerspectiveFilter.IsHostileToObserved(building.Player)) continue;

			return true;
		}

		return false;
	}

	private bool IsBuildingWorkAvailable(Entity buildingEntity)
	{
		if (World.Has<UnderConstruction>(buildingEntity)) return World.Has<ConstructionState>(buildingEntity);
		if (!World.Has<RepairableBuilding>(buildingEntity)) return false;

		return World.TryGet(buildingEntity, out Health health) && health.Current < health.Max;
	}

	public void IssueRepairCommand(Unit3D building, bool isQueued = false)
	{
		if (GameContext.PerspectiveFilter.IsSpectating) return;
		if (SelectedUnits.Count == 0 || building == null || !GodotObject.IsInstanceValid(building)) return;
		if (!World.IsAlive(building.Entity)) return;

		int localPlayerIndex = GameContext.PerspectiveFilter.ControlledPlayerIndex;
		if (localPlayerIndex <= 0) return;

		var targetIds = new List<int>();
		foreach (Unit3D unit in SelectedUnits)
		{
			if (unit.IsBuilding || unit.Player != localPlayerIndex || !CanCommandUnit(unit)) continue;
			if (!World.TryGet(unit.Entity, out RepairWorker repairWorker) || repairWorker.HealthPercentPerSecond <= 0f) continue;
			targetIds.Add(GetServerEntityId(unit.Entity));
		}

		if (targetIds.Count == 0) return;

		var waypoint = World.TryGet(building.Entity, out Position position) ? position.Value : System.Numerics.Vector3.Zero;
		Vector3 buildingPosition = new(waypoint.X, waypoint.Y, waypoint.Z);
		SpawnTargetIndicator(buildingPosition, new Color(0.45f, 0.85f, 0.95f));

		bool raising = World.Has<UnderConstruction>(building.Entity);
		string feedback = raising ? TranslationServer.Translate("Raising the site") : TranslationServer.Translate("Repairing");
		GameContext.InGameHud?.ShowFeedbackText(feedback, new Color(0.45f, 0.85f, 0.95f));

		SubmitOrderCommand(isQueued ? "repair_queued" : "repair", targetIds, buildingPosition, GetServerEntityId(building.Entity), string.Empty);
	}
}
