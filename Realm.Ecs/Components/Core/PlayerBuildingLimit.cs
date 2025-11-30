namespace Realm.Ecs.Components.Core;

/// <summary>
/// Caps how many buildings a player may hold at once; a limit of zero leaves the player unlimited.
/// </summary>
public struct PlayerBuildingLimit
{
	/// <summary>The most buildings the player may hold at once, or zero when the player is unlimited.</summary>
	public int Value;

	/// <summary>States how many buildings a player may hold at once.</summary>
	/// <param name="value">The most buildings the player may hold, or zero for no limit.</param>
	public PlayerBuildingLimit(int value)
	{
		Value = value;
	}
}
