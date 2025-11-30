using System;
using System.Runtime.InteropServices;
using Realm.Ecs.Common;

namespace Realm.Ecs.Components.Resources;

/// <summary>
///     Marks a node whose health is its remaining resource, states which item a piece of it is, and states how many
///     pieces one point of post-mitigation damage is worth.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Harvestable
{
	/// <summary>The content id of the resource this node yields, which is what a worker's assignment names.</summary>
	public int ResourceTypeStringId;

	/// <summary>The content id of the item one piece of the node becomes when it is carried away.</summary>
	public int ItemStringId;

	/// <summary>How many pieces one point of post-mitigation damage takes off the node, which is its yield rate.</summary>
	public float YieldPerDamage;

	/// <summary>States what a node yields and how fast damage takes it away.</summary>
	/// <param name="resourceType">The resource the node yields.</param>
	/// <param name="itemId">The item one piece of the node becomes.</param>
	/// <param name="yieldPerDamage">How many pieces one point of damage takes off; a value of zero or less becomes one.</param>
	public Harvestable(string resourceType, string itemId, float yieldPerDamage = 1f)
	{
		ResourceTypeStringId = StringRegistry.GetOrAdd(resourceType);
		ItemStringId = StringRegistry.GetOrAdd(itemId);
		YieldPerDamage = yieldPerDamage > 0f ? yieldPerDamage : 1f;
	}

	/// <summary>The resource the node yields, read and written by name while the component stores an id.</summary>
	public string ResourceType
	{
		get => StringRegistry.Get(ResourceTypeStringId);
		set => ResourceTypeStringId = StringRegistry.GetOrAdd(value);
	}

	/// <summary>The item one piece of the node becomes, read and written by name while the component stores an id.</summary>
	public string ItemId
	{
		get => StringRegistry.Get(ItemStringId);
		set => ItemStringId = StringRegistry.GetOrAdd(value);
	}
}
