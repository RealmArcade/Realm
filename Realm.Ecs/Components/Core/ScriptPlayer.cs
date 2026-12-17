using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Represents the configuration and runtime properties of a player slot.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public struct ScriptPlayer
{
	/// <summary>The gold the player holds, as the map script last set it.</summary>
	public float Gold;

	/// <summary>The wood the player holds, as the map script last set it.</summary>
	public float Wood;

	/// <summary>The stone the player holds, as the map script last set it.</summary>
	public float Stone;

	/// <summary>Whether the slot takes part in the match, stored as a byte so the component stays blittable.</summary>
	public byte ActiveByte;

	/// <summary>Whether a bot plays the slot, stored as a byte so the component stays blittable.</summary>
	public byte IsComputerByte;

	/// <summary>The final standing the player reached, or zero while the match is undecided.</summary>
	public byte Placement;

	/// <summary>The difficulty a bot plays the slot at, stored as a byte so the component stays blittable.</summary>
	public byte BotDifficultyByte;

	/// <summary>The team number the player belongs to.</summary>
	public int Team;

	/// <summary>The identifier of the player's display name in the string registry.</summary>
	public int NameStringId;

	/// <summary>How many kills the player has scored.</summary>
	public int KillCount;

	/// <summary>The identifier of the team's display name in the string registry.</summary>
	public int TeamNameStringId;

	/// <summary>The identifier of the faction the player commands in the string registry.</summary>
	public int FactionStringId;

	/// <summary>The team number the player belongs to, under the name the map API uses for it.</summary>
	public int TeamIndex
	{
		get => Team;
		set => Team = value;
	}

	/// <summary>The team's display name as the string registry resolves it from <see cref="TeamNameStringId" />.</summary>
	public string TeamName
	{
		get => StringRegistry.Get(TeamNameStringId);
		set => TeamNameStringId = StringRegistry.GetOrAdd(value);
	}

	/// <summary>Whether the slot takes part in the match.</summary>
	public bool Active
	{
		get => ActiveByte != 0;
		set => ActiveByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>Whether a bot plays the slot rather than a person.</summary>
	public bool IsComputer
	{
		get => IsComputerByte != 0;
		set => IsComputerByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>The difficulty a bot plays the slot at.</summary>
	public LobbyBotDifficulty BotDifficulty
	{
		get => (LobbyBotDifficulty)BotDifficultyByte;
		set => BotDifficultyByte = (byte)value;
	}

	/// <summary>The player's display name as the string registry resolves it from <see cref="NameStringId" />.</summary>
	public string Name
	{
		get => StringRegistry.Get(NameStringId);
		set => NameStringId = StringRegistry.GetOrAdd(value);
	}

	/// <summary>The faction the player commands as the string registry resolves it from <see cref="FactionStringId" />.</summary>
	public string Faction
	{
		get => StringRegistry.Get(FactionStringId);
		set => FactionStringId = StringRegistry.GetOrAdd(value);
	}
}
