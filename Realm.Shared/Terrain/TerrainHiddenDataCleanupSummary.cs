namespace Realm.Shared.Terrain;

public readonly record struct TerrainHiddenDataCleanupSummary(
	int WaterCellsReset,
	int GroundSplatNodesReset,
	int GroundSplatSlotsReset,
	int CliffSplatNodesReset,
	int CliffSplatSlotsReset,
	int UnusedChannelsReset,
	int CanonicalValuesReset)
{
	public int TotalResets =>
		WaterCellsReset +
		GroundSplatNodesReset +
		GroundSplatSlotsReset +
		CliffSplatNodesReset +
		CliffSplatSlotsReset +
		UnusedChannelsReset +
		CanonicalValuesReset;

	public bool HasChanges => TotalResets > 0;
}
