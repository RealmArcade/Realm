using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Stores the simulation state for all script players, one slot per player index the map API can address.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct ScriptPlayersState
{
	public const int SlotCount = PlayerSlotArray.SlotCount;

	/// <summary>The player slots, one per player index the map API can address.</summary>
	public PlayerSlotArray Slots;

	/// <summary>
	///     Fills the slots from the players a lobby listed, one for one, and leaves every slot the list does not reach at
	///     its default so an index the map addresses but the lobby did not fill reads as an empty slot.
	/// </summary>
	/// <param name="players">The players the lobby listed, or null for a state of empty slots.</param>
	public ScriptPlayersState(IReadOnlyList<ScriptPlayer>? players)
	{
		this = default;
		if (players == null) return;

		int copyCount = players.Count < SlotCount ? players.Count : SlotCount;
		for (int index = 0; index < copyCount; index++)
		{
			Slots[index] = players[index];
		}
	}

	/// <summary>Reports whether a player index names a slot this state holds.</summary>
	/// <param name="playerIndex">The player index to check.</param>
	/// <returns>Whether the index is inside the slot array.</returns>
	public bool IsValidSlot(int playerIndex)
	{
		return playerIndex >= 0 && playerIndex < SlotCount;
	}

	/// <summary>Reads one player slot, and reads an empty slot for an index outside the array.</summary>
	/// <param name="playerIndex">The player index to read.</param>
	/// <returns>The slot the index holds, or a default slot when the index is not addressable.</returns>
	public ScriptPlayer Get(int playerIndex)
	{
		return IsValidSlot(playerIndex) ? Slots[playerIndex] : default;
	}

	/// <summary>Writes a whole player slot, and ignores an index outside the array.</summary>
	/// <param name="playerIndex">The player index to write.</param>
	/// <param name="player">The slot contents to write.</param>
	public void Set(int playerIndex, in ScriptPlayer player)
	{
		if (!IsValidSlot(playerIndex)) return;

		Slots[playerIndex] = player;
	}

	/// <summary>Sets one player's display name, so the slot holds what the map last named it.</summary>
	/// <param name="playerIndex">The player index to write.</param>
	/// <param name="name">The name to store, or null to clear it.</param>
	public void SetName(int playerIndex, string? name)
	{
		if (!IsValidSlot(playerIndex)) return;

		Slots[playerIndex].Name = name ?? string.Empty;
	}

	/// <summary>Sets whether a slot takes part in the match.</summary>
	/// <param name="playerIndex">The player index to write.</param>
	/// <param name="active">Whether the slot takes part.</param>
	public void SetActive(int playerIndex, bool active)
	{
		if (!IsValidSlot(playerIndex)) return;

		Slots[playerIndex].Active = active;
	}

	/// <summary>Sets whether a bot plays a slot rather than a person.</summary>
	/// <param name="playerIndex">The player index to write.</param>
	/// <param name="isComputer">Whether a bot plays the slot.</param>
	public void SetComputerControlled(int playerIndex, bool isComputer)
	{
		if (!IsValidSlot(playerIndex)) return;

		Slots[playerIndex].IsComputer = isComputer;
	}

	/// <summary>Sets a player's team together with the name shown for that team.</summary>
	/// <param name="playerIndex">The player index to write.</param>
	/// <param name="team">The team number the player belongs to.</param>
	/// <param name="teamNameStringId">The identifier of the team's display name in the string registry.</param>
	public void SetTeam(int playerIndex, int team, int teamNameStringId)
	{
		if (!IsValidSlot(playerIndex)) return;

		Slots[playerIndex].Team = team;
		Slots[playerIndex].TeamNameStringId = teamNameStringId;
	}

	/// <summary>Sets the gold a player holds.</summary>
	/// <param name="playerIndex">The player index to write.</param>
	/// <param name="gold">The amount of gold.</param>
	public void SetGold(int playerIndex, float gold)
	{
		if (!IsValidSlot(playerIndex)) return;

		Slots[playerIndex].Gold = gold;
	}

	/// <summary>Sets the wood a player holds.</summary>
	/// <param name="playerIndex">The player index to write.</param>
	/// <param name="wood">The amount of wood.</param>
	public void SetWood(int playerIndex, float wood)
	{
		if (!IsValidSlot(playerIndex)) return;

		Slots[playerIndex].Wood = wood;
	}

	/// <summary>Sets the stone a player holds.</summary>
	/// <param name="playerIndex">The player index to write.</param>
	/// <param name="stone">The amount of stone.</param>
	public void SetStone(int playerIndex, float stone)
	{
		if (!IsValidSlot(playerIndex)) return;

		Slots[playerIndex].Stone = stone;
	}

	/// <summary>Sets how many kills a player has scored.</summary>
	/// <param name="playerIndex">The player index to write.</param>
	/// <param name="kills">The kill count.</param>
	public void SetKills(int playerIndex, int kills)
	{
		if (!IsValidSlot(playerIndex)) return;

		Slots[playerIndex].KillCount = kills;
	}

	/// <summary>
	///     Sets the player's final standing, clamped to the byte the slot stores so a placement a map reports out of range
	///     cannot wrap around into another value.
	/// </summary>
	/// <param name="playerIndex">The player index to write.</param>
	/// <param name="placement">The standing to store, where zero means none.</param>
	public void SetPlacement(int playerIndex, int placement)
	{
		if (!IsValidSlot(playerIndex)) return;

		Slots[playerIndex].Placement = placement <= 0 ? (byte)0 : (placement >= byte.MaxValue ? byte.MaxValue : (byte)placement);
	}

	/// <summary>Sets the faction a player commands.</summary>
	/// <param name="playerIndex">The player index to write.</param>
	/// <param name="faction">The faction to store, or null to clear it.</param>
	public void SetFaction(int playerIndex, string? faction)
	{
		if (!IsValidSlot(playerIndex)) return;

		Slots[playerIndex].Faction = faction ?? string.Empty;
	}

}
