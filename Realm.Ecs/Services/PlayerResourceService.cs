using Realm.Ecs.Common;

namespace Realm.Ecs.Services;

/// <summary>
///     Demonstrates how player-specific resource data is used with archetype definition data.
/// </summary>
public class PlayerResourceService
{
	/// <summary>The most of one resource a player may hold.</summary>
	public float ResourceCap { get; set; } = ResourceConstants.ResourceCap;
	/// <summary>The resource id of gold, so a conversion needs no string lookup.</summary>
	public ResourceId GoldResourceId { get; set; }
	/// <summary>The resource id of wood, so a conversion needs no string lookup.</summary>
	public ResourceId WoodResourceId { get; set; }
	/// <summary>The resource id of stone, so a conversion needs no string lookup.</summary>
	public ResourceId StoneResourceId { get; set; }

}