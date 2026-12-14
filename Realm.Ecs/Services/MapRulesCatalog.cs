using System;
using System.Collections.Generic;
using Realm.Ecs.Components.Core;

namespace Realm.Ecs.Services;

/// <summary>
///     The harvesting, placement and carry rules a match runs under, as the map declared them: which definition yields
///     which resource, which buildings accept a delivery, which units may carry one, which building is a player's
///     primary, how many inventory slots a unit may fill, and how much room a placement takes. The rules belong to the
///     match, so the client reads the same answers the authority acts on instead of holding a second copy that can drift.
/// </summary>
public class MapRulesCatalog
{
	/// <summary>The slot count a match uses when its map states none, which is the number of relics a hero may hold.</summary>
	public const int DefaultInventorySlotLimit = 6;

	private const float DefaultPlacementRadius = 1.2f;

	private readonly List<(string DefinitionKey, float Radius)> _placementRadiusRules = new();
	private readonly List<string> _resourceDropoffBuildingKeys = new();
	private readonly List<string> _resourceWorkerUnitKeys = new();
	private readonly List<string> _primaryBuildingIds = new();
	private readonly Dictionary<string, string> _resourceTypeByNodeId = new(StringComparer.OrdinalIgnoreCase);
	private readonly HashSet<string> _consumableRefusingUnitTypeIds = new(StringComparer.OrdinalIgnoreCase);
	private bool _passiveResourceIncomeEnabled;
	private int _inventorySlotLimit = DefaultInventorySlotLimit;
	private bool _unitHealthBarEnabled = true;
	private bool _unitManaBarEnabled;
	private bool _unitLevelBadgeEnabled;

	/// <summary>
	///     Answers a building's build options. A building that trains a resource worker counts as a delivery point even
	///     when the map never named it as one, so this is asked before the answer is a no.
	/// </summary>
	public Func<string, string[]?>? BuildOptionsProvider { get; set; }

	/// <summary>Answers the population a unit costs, which the per-player population totals are summed from.</summary>
	public Func<string, int>? PopulationCostProvider { get; set; }

	/// <summary>Placement radius of each registered definition key, matched against a place id as a substring.</summary>
	public IReadOnlyList<(string DefinitionKey, float Radius)> PlacementRadiusRules => _placementRadiusRules;
	/// <summary>Building keys that accept a resource delivery.</summary>
	public IReadOnlyList<string> ResourceDropoffBuildingKeys => _resourceDropoffBuildingKeys;
	/// <summary>Unit keys the map registered as resource workers.</summary>
	public IReadOnlyList<string> ResourceWorkerUnitKeys => _resourceWorkerUnitKeys;
	/// <summary>Building ids that count as a player's primary building.</summary>
	public IReadOnlyList<string> PrimaryBuildingIds => _primaryBuildingIds;
	/// <summary>Resource type each resource node definition yields.</summary>
	public IReadOnlyDictionary<string, string> ResourceNodeTypes => _resourceTypeByNodeId;

	/// <summary>
	///     Whether the match pays its players resources on a timer. Nothing is paid unless a map's rules asked for it,
	///     so a map that hands out its own resources pays exactly what its own script pays.
	/// </summary>
	public bool PassiveResourceIncomeEnabled => _passiveResourceIncomeEnabled;

	/// <summary>
	///     The number of inventory slots a unit may fill. Relics and other equipment take slots the same way a gathered
	///     piece does, so a unit carrying relics has that many fewer slots left for a resource. It is six unless a map
	///     says otherwise, which is the number of relics a hero may hold.
	/// </summary>
	public int InventorySlotLimit => _inventorySlotLimit;

	/// <summary>
	///     Whether the match draws each unit's health bar, which is the top bar of its overhead plate. It is on unless
	///     a map says otherwise.
	/// </summary>
	public bool UnitHealthBarEnabled => _unitHealthBarEnabled;

	/// <summary>
	///     Whether the match draws each unit's mana bar, which sits under the health bar. It is off unless a map asks
	///     for it, because most units carry no mana worth showing.
	/// </summary>
	public bool UnitManaBarEnabled => _unitManaBarEnabled;

	/// <summary>Whether the match draws the overhead badge a script gives a unit, which sits left of the bars. It is off by default.</summary>
	public bool UnitLevelBadgeEnabled => _unitLevelBadgeEnabled;

	/// <summary>Turns on the timer that pays players, which a map asks for when it wants income without workers.</summary>
	public void EnablePassiveResourceIncome()
	{
		_passiveResourceIncomeEnabled = true;
	}

	/// <summary>
	///     States how many inventory slots a unit may fill, which is the map's rule rather than a property of the item
	///     or of the unit.
	/// </summary>
	/// <param name="slots">The number of slots every unit of the match may use, clamped to the storage the inventory holds.</param>
	public void SetInventorySlotLimit(int slots)
	{
		_inventorySlotLimit = Math.Clamp(slots, 0, InventorySlotArray.Capacity);
	}

	/// <summary>
	///     States whether units of one type may be handed a consumable, which is what a map that sells potions or elixirs
	///     reads to keep them off the units it never meant to receive one.
	/// </summary>
	/// <param name="definitionId">The unit definition identifier the rule applies to, matched exactly and case-insensitively.</param>
	/// <param name="receives">Whether units of that type accept a consumable.</param>
	public void SetUnitTypeReceivesConsumables(string definitionId, bool receives)
	{
		ArgumentException.ThrowIfNullOrEmpty(definitionId);

		if (receives) _consumableRefusingUnitTypeIds.Remove(definitionId);
		else _consumableRefusingUnitTypeIds.Add(definitionId);
	}

	/// <summary>
	///     Answers whether units of one type accept a consumable. Every type accepts one unless the map said otherwise, so
	///     a map that never states the rule plays exactly as it did before the rule existed.
	/// </summary>
	/// <param name="definitionId">The unit definition identifier to ask about.</param>
	/// <returns>Whether a unit of that type may be given a consumable.</returns>
	public bool UnitTypeReceivesConsumables(string definitionId)
	{
		if (string.IsNullOrEmpty(definitionId)) return true;

		return !_consumableRefusingUnitTypeIds.Contains(definitionId);
	}

	/// <summary>
	///     Chooses which parts of a unit's overhead plate the match draws. Any combination is a valid plate: the bars
	///     stack when both bars are on, the badge leads them when the level is on, and a map that shows the level alone
	///     gets the badge on its own.
	/// </summary>
	public void SetUnitBarVisibility(bool healthBar, bool manaBar, bool levelBadge)
	{
		_unitHealthBarEnabled = healthBar;
		_unitManaBarEnabled = manaBar;
		_unitLevelBadgeEnabled = levelBadge;
	}

	/// <summary>States the space a definition takes when it is placed, so a building can be checked for overlap.</summary>
	/// <param name="definitionKey">The part of a place id the rule matches, compared as a substring.</param>
	/// <param name="radius">The placement radius of that definition.</param>
	public void RegisterPlacementRadius(string definitionKey, float radius)
	{
		ArgumentException.ThrowIfNullOrEmpty(definitionKey);
		_placementRadiusRules.Add((definitionKey, radius));
	}

	/// <summary>Answers the placement radius of a place, falling back to the default when no rule matches it.</summary>
	/// <param name="placeId">The place being placed.</param>
	/// <param name="scale">Scale of the prop, which multiplies the radius.</param>
	public float GetPlacementRadius(string placeId, float scale)
	{
		if (string.IsNullOrEmpty(placeId)) return DefaultPlacementRadius * scale;
		foreach (var (definitionKey, radius) in _placementRadiusRules)
		{
			if (placeId.Contains(definitionKey, StringComparison.OrdinalIgnoreCase)) return radius * scale;
		}

		return DefaultPlacementRadius * scale;
	}

	/// <summary>Registers a building a worker may deliver a load to.</summary>
	/// <param name="definitionKey">The part of a building id the rule matches.</param>
	public void RegisterResourceDropoffBuilding(string definitionKey)
	{
		ArgumentException.ThrowIfNullOrEmpty(definitionKey);
		_resourceDropoffBuildingKeys.Add(definitionKey);
	}

	/// <summary>Registers a unit template the map allows to gather.</summary>
	/// <param name="unitKey">The part of a unit id the rule matches.</param>
	public void RegisterResourceWorkerUnit(string unitKey)
	{
		ArgumentException.ThrowIfNullOrEmpty(unitKey);
		_resourceWorkerUnitKeys.Add(unitKey);
	}

	/// <summary>
	///     Answers whether a unit may gather, which is a rule the map states rather than a unit template the engine knows.
	///     A ruleset that gives the job to a hero or a builder registers that template and every gather order is checked
	///     against it.
	/// </summary>
	/// <param name="definitionId">The template id of the unit asking to gather.</param>
	/// <returns>True when the definition is one the map registered as a resource worker.</returns>
	public bool IsResourceWorkerUnit(string definitionId)
	{
		if (string.IsNullOrEmpty(definitionId)) return false;

		for (int index = 0; index < _resourceWorkerUnitKeys.Count; index++)
		{
			if (definitionId.Contains(_resourceWorkerUnitKeys[index], StringComparison.OrdinalIgnoreCase)) return true;
		}

		return false;
	}

	/// <summary>
	///     Answers whether a building takes a delivery: it either matches a registered key or trains a unit the map
	///     registered as a resource worker.
	/// </summary>
	/// <param name="definitionId">The template id of the building to ask about.</param>
	/// <returns>True when a worker may hand in a load there.</returns>
	public bool IsResourceDropoffBuilding(string definitionId)
	{
		if (string.IsNullOrEmpty(definitionId)) return false;

		for (int index = 0; index < _resourceDropoffBuildingKeys.Count; index++)
		{
			if (definitionId.Contains(_resourceDropoffBuildingKeys[index], StringComparison.OrdinalIgnoreCase)) return true;
		}

		string[]? buildOptions = BuildOptionsProvider?.Invoke(definitionId);
		if (buildOptions == null) return false;

		for (int optionIndex = 0; optionIndex < buildOptions.Length; optionIndex++)
		{
			for (int workerIndex = 0; workerIndex < _resourceWorkerUnitKeys.Count; workerIndex++)
			{
				if (buildOptions[optionIndex].Contains(_resourceWorkerUnitKeys[workerIndex], StringComparison.Ordinal)) return true;
			}
		}

		return false;
	}

	/// <summary>Registers a building as the one that must survive for a player to stay in the match.</summary>
	/// <param name="definitionId">The template id of the primary building.</param>
	public void RegisterPrimaryBuilding(string definitionId)
	{
		ArgumentException.ThrowIfNullOrEmpty(definitionId);
		_primaryBuildingIds.Add(definitionId);
	}

	/// <summary>Answers whether a building id is one the map registered as a player's primary building.</summary>
	/// <param name="definitionId">The template id of the building to ask about.</param>
	/// <returns>True when losing it counts as losing the player's base.</returns>
	public bool IsPrimaryBuilding(string definitionId)
	{
		if (string.IsNullOrEmpty(definitionId)) return false;

		for (int index = 0; index < _primaryBuildingIds.Count; index++)
		{
			if (string.Equals(definitionId, _primaryBuildingIds[index], StringComparison.OrdinalIgnoreCase)) return true;
		}

		return false;
	}

	/// <summary>States which resource a node definition yields, which a gather order reads before it starts.</summary>
	/// <param name="nodeDefinitionId">The template id of the resource node.</param>
	/// <param name="resourceType">The resource the node yields.</param>
	public void RegisterResourceNodeType(string nodeDefinitionId, string resourceType)
	{
		ArgumentException.ThrowIfNullOrEmpty(nodeDefinitionId);
		ArgumentException.ThrowIfNullOrEmpty(resourceType);
		_resourceTypeByNodeId[nodeDefinitionId] = resourceType;
	}

	/// <summary>Answers which resource a node yields, or null when the map never stated it.</summary>
	/// <param name="nodeDefinitionId">The template id of the resource node.</param>
	public string? GetResourceTypeForNode(string nodeDefinitionId)
	{
		return _resourceTypeByNodeId.TryGetValue(nodeDefinitionId, out string? resourceType) ? resourceType : null;
	}

	/// <summary>
	///     Takes one rule a peer published, ignoring one this match already has. A rule that arrived by either route —
	///     a map script declaring it or a peer sending it — is the same rule, so the first arrival wins and a late
	///     duplicate never doubles a list.
	/// </summary>
	public void ApplyCatalogEntry(string channel, string key, string value, float number)
	{
		if (string.IsNullOrEmpty(key)) return;

		switch (channel)
		{
			case "placement_radius":
				if (!HasPlacementRadius(key)) _placementRadiusRules.Add((key, number));
				break;
			case "dropoff":
				if (!ContainsKey(_resourceDropoffBuildingKeys, key)) _resourceDropoffBuildingKeys.Add(key);
				break;
			case "worker":
				if (!ContainsKey(_resourceWorkerUnitKeys, key)) _resourceWorkerUnitKeys.Add(key);
				break;
			case "primary":
				if (!ContainsKey(_primaryBuildingIds, key)) _primaryBuildingIds.Add(key);
				break;
			case "resource_node_type":
				if (!_resourceTypeByNodeId.ContainsKey(key)) _resourceTypeByNodeId[key] = value;
				break;
			case "inventory_slots":
				SetInventorySlotLimit((int)number);
				break;
			case "unit_bar":
				switch (key)
				{
					case "health":
						_unitHealthBarEnabled = number != 0f;
						break;
					case "mana":
						_unitManaBarEnabled = number != 0f;
						break;
					case "level":
						_unitLevelBadgeEnabled = number != 0f;
						break;
				}

				break;
		}
	}

	private bool HasPlacementRadius(string definitionKey)
	{
		for (int index = 0; index < _placementRadiusRules.Count; index++)
		{
			if (string.Equals(_placementRadiusRules[index].DefinitionKey, definitionKey, StringComparison.OrdinalIgnoreCase)) return true;
		}

		return false;
	}

	private static bool ContainsKey(List<string> keys, string key)
	{
		for (int index = 0; index < keys.Count; index++)
		{
			if (string.Equals(keys[index], key, StringComparison.OrdinalIgnoreCase)) return true;
		}

		return false;
	}

	/// <summary>The population a definition occupies, or zero when the provider has no answer for it.</summary>
	public int GetPopulationCost(string definitionId)
	{
		if (string.IsNullOrEmpty(definitionId)) return 0;
		return PopulationCostProvider?.Invoke(definitionId) ?? 0;
	}
}
