using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Associates an entity with a team index and team name identifier.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct PlayerTeam
{
	/// <summary>The team number the entity belongs to.</summary>
	public int TeamIndex;

	/// <summary>The identifier of the team's display name in the string registry.</summary>
	public int TeamNameStringId;

	/// <summary>Places an entity on a team.</summary>
	/// <param name="teamIndex">The team number the entity belongs to.</param>
	/// <param name="teamNameStringId">The identifier of the team's display name, or zero for an unnamed team.</param>
	public PlayerTeam(int teamIndex, int teamNameStringId = 0)
	{
		TeamIndex = teamIndex;
		TeamNameStringId = teamNameStringId;
	}

	/// <summary>The team's display name as the string registry resolves it from <see cref="TeamNameStringId" />.</summary>
	public string TeamName
	{
		get => StringRegistry.Get(TeamNameStringId);
		set => TeamNameStringId = StringRegistry.GetOrAdd(value);
	}
}
