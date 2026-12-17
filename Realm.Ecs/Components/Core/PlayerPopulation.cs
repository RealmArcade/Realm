using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Tracks current and maximum food population unit capacities for a player.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public struct PlayerPopulation
{
	/// <summary>How much population the player's units take up now.</summary>
	public int Current;

	/// <summary>The most population the player's units may take up, as its buildings and its map rules state.</summary>
	public int Max;

	/// <summary>States a player's population as the match stands.</summary>
	/// <param name="current">How much population the player's units take up now.</param>
	/// <param name="max">The most population the player's units may take up.</param>
	public PlayerPopulation(int current, int max)
	{
		Current = current;
		Max = max;
	}
}
