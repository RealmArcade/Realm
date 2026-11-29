using System.Collections.Generic;
using Godot;

namespace Realm.Client.Services;

public struct EraseAreaResult
{
	public bool TerrainModified;
	public bool HeightsModified;
	public bool PathingModified;
	public bool WaterModified;
	public List<int> ErasedCandidateIndices;
}