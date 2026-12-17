using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Holds active user input targeting, command modes, and selection states.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct InputState
{
	/// <summary>The string registry id of the spell the player is aiming, or 0 when no spell is armed.</summary>
	public int SpellStringId;
	/// <summary>The string registry id of the command the player is aiming, or 0 when no command is armed.</summary>
	public int CommandStringId;
	/// <summary>The string registry id of the building the player is placing, or 0 when placement is idle.</summary>
	public int BuildingStringId;
	/// <summary>The string registry id of the item waiting to be dropped, or 0 when none is.</summary>
	public int DropItemStringId;
	/// <summary>How many charges of the pending drop the player picked, which the drop order carries.</summary>
	public int DropItemCharges;
	/// <summary>Which selection in the cycle the player is on, so repeating the select key walks the group.</summary>
	public int CycleSelectionIndex;
	/// <summary>The ping mode as a byte, because the component stays unmanaged and blittable.</summary>
	public byte ActivePingModeByte;

	/// <summary>Whether the player is placing a ping rather than a unit order.</summary>
	public bool ActivePingMode
	{
		get => ActivePingModeByte != 0;
		set => ActivePingModeByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>Builds an input state from the names of what the player is aiming.</summary>
	/// <param name="activeSpellTargeting">The spell the player is aiming, or null.</param>
	/// <param name="activeCommandTargeting">The command the player is aiming, or null.</param>
	/// <param name="activeBuildingPlacementType">The building the player is placing, or null.</param>
	/// <param name="activePingMode">Whether the player is placing a ping.</param>
	/// <param name="cycleSelectionIndex">The selection in the cycle the player is on.</param>
	public InputState(
		string? activeSpellTargeting,
		string? activeCommandTargeting,
		string? activeBuildingPlacementType,
		bool activePingMode = false,
		int cycleSelectionIndex = 0)
	{
		SpellStringId = StringRegistry.GetOrAdd(activeSpellTargeting);
		CommandStringId = StringRegistry.GetOrAdd(activeCommandTargeting);
		BuildingStringId = StringRegistry.GetOrAdd(activeBuildingPlacementType);
		DropItemStringId = 0;
		DropItemCharges = 0;
		ActivePingModeByte = activePingMode ? (byte)1 : (byte)0;
		CycleSelectionIndex = cycleSelectionIndex;
	}

	/// <summary>Builds an input state where the armed spell is already known by its registry id.</summary>
	/// <param name="spellStringId">The registry id of the armed spell, or 0 to resolve one from the name.</param>
	/// <param name="activeSpellTargeting">The spell the player is aiming, used when the id is 0.</param>
	/// <param name="activeCommandTargeting">The command the player is aiming, or null.</param>
	/// <param name="activeBuildingPlacementType">The building the player is placing, or null.</param>
	/// <param name="activePingMode">Whether the player is placing a ping.</param>
	public InputState(
		int spellStringId,
		string? activeSpellTargeting,
		string? activeCommandTargeting,
		string? activeBuildingPlacementType,
		bool activePingMode)
	{
		SpellStringId = spellStringId != 0 ? spellStringId : StringRegistry.GetOrAdd(activeSpellTargeting);
		CommandStringId = StringRegistry.GetOrAdd(activeCommandTargeting);
		BuildingStringId = StringRegistry.GetOrAdd(activeBuildingPlacementType);
		DropItemStringId = 0;
		DropItemCharges = 0;
		ActivePingModeByte = activePingMode ? (byte)1 : (byte)0;
		CycleSelectionIndex = 0;
	}

	/// <summary>The spell the player is aiming, resolved through the string registry.</summary>
	public string? ActiveSpellTargeting
	{
		get => SpellStringId != 0 ? StringRegistry.Get(SpellStringId) : null;
		set => SpellStringId = StringRegistry.GetOrAdd(value);
	}

	/// <summary>The command the player is aiming, resolved through the string registry.</summary>
	public string? ActiveCommandTargeting
	{
		get => CommandStringId != 0 ? StringRegistry.Get(CommandStringId) : null;
		set => CommandStringId = StringRegistry.GetOrAdd(value);
	}

	/// <summary>The building the player is placing, resolved through the string registry.</summary>
	public string? ActiveBuildingPlacementType
	{
		get => BuildingStringId != 0 ? StringRegistry.Get(BuildingStringId) : null;
		set => BuildingStringId = StringRegistry.GetOrAdd(value);
	}

	/// <summary>The item waiting to be dropped, resolved through the string registry.</summary>
	public string? ActiveDropItemId
	{
		get => DropItemStringId != 0 ? StringRegistry.Get(DropItemStringId) : null;
		set => DropItemStringId = StringRegistry.GetOrAdd(value);
	}
}
