using System.Collections.Generic;

namespace Realm.Client.Services;

public struct PasteAreaResult
{
	public bool TerrainModified;
	public bool HeightsModified;
	public bool PathingModified;
	public bool WaterModified;
	public List<EntitySpawnRequest> SpawnRequests;
}