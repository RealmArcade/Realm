using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Represents the configuration and runtime properties of a player slot.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public struct ScriptPlayer
{
	public float Gold;
	public float Wood;
	public float Stone;
	public byte ActiveByte;
	public byte IsComputerByte;
	public byte Placement;
	public byte BotDifficultyByte;
	public int Team;
	public int NameStringId;
	public int KillCount;
	public int TeamNameStringId;
	public int FactionStringId;

	public int TeamIndex
	{
		get => Team;
		set => Team = value;
	}

	public string TeamName
	{
		get => StringRegistry.Get(TeamNameStringId);
		set => TeamNameStringId = StringRegistry.GetOrAdd(value);
	}

	public bool Active
	{
		get => ActiveByte != 0;
		set => ActiveByte = value ? (byte)1 : (byte)0;
	}

	public bool IsComputer
	{
		get => IsComputerByte != 0;
		set => IsComputerByte = value ? (byte)1 : (byte)0;
	}

	public LobbyBotDifficulty BotDifficulty
	{
		get => (LobbyBotDifficulty)BotDifficultyByte;
		set => BotDifficultyByte = (byte)value;
	}

	public string Name
	{
		get => StringRegistry.Get(NameStringId);
		set => NameStringId = StringRegistry.GetOrAdd(value);
	}

	public string Faction
	{
		get => StringRegistry.Get(FactionStringId);
		set => FactionStringId = StringRegistry.GetOrAdd(value);
	}
}
