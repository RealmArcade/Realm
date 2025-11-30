using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Pre-calculated matrix storing pairwise relationship states between all players.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct PlayerRelationshipMatrix
{
	public const int MaxPlayers = 25;
	public const int TotalEntries = MaxPlayers * MaxPlayers;

	/// <summary>
	///     The relationship held for every ordered pair of players, one byte each and symmetric, so a lookup is one index
	///     into this array instead of a comparison of teams.
	/// </summary>
	public fixed byte Relationships[TotalEntries];

	/// <summary>Reads the relationship between two players.</summary>
	/// <param name="playerIndex1">The first player's index.</param>
	/// <param name="playerIndex2">The second player's index.</param>
	/// <returns>The relationship held for the pair, or neutral when either index is outside the matrix.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public PlayerRelationship GetRelationship(int playerIndex1, int playerIndex2)
	{
		if ((uint)playerIndex1 >= MaxPlayers || (uint)playerIndex2 >= MaxPlayers)
		{
			return PlayerRelationship.Neutral;
		}

		return (PlayerRelationship)Relationships[playerIndex1 * MaxPlayers + playerIndex2];
	}

	/// <summary>
	///     Writes the relationship between two players in both directions, because the matrix is symmetric: a pair that is
	///     hostile one way is hostile the other way.
	/// </summary>
	/// <param name="playerIndex1">The first player's index.</param>
	/// <param name="playerIndex2">The second player's index.</param>
	/// <param name="relationship">The relationship to hold for the pair.</param>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void SetRelationship(int playerIndex1, int playerIndex2, PlayerRelationship relationship)
	{
		if ((uint)playerIndex1 >= MaxPlayers || (uint)playerIndex2 >= MaxPlayers)
		{
			return;
		}

		byte relationshipByte = (byte)relationship;
		Relationships[playerIndex1 * MaxPlayers + playerIndex2] = relationshipByte;
		Relationships[playerIndex2 * MaxPlayers + playerIndex1] = relationshipByte;
	}

	/// <summary>Reports whether two players treat each other as enemies.</summary>
	/// <param name="playerIndex1">The first player's index.</param>
	/// <param name="playerIndex2">The second player's index.</param>
	/// <returns>Whether the pair is hostile, and false for a player against itself or an index outside the matrix.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public bool AreEnemies(int playerIndex1, int playerIndex2)
	{
		if (playerIndex1 == playerIndex2)
		{
			return false;
		}

		if ((uint)playerIndex1 >= MaxPlayers || (uint)playerIndex2 >= MaxPlayers)
		{
			return false;
		}

		return (Relationships[playerIndex1 * MaxPlayers + playerIndex2] & (byte)PlayerRelationship.Enemy) != 0;
	}

	/// <summary>Reports whether two players treat each other as allies.</summary>
	/// <param name="playerIndex1">The first player's index.</param>
	/// <param name="playerIndex2">The second player's index.</param>
	/// <returns>Whether the pair is allied, which a player always is with itself.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public bool AreAllied(int playerIndex1, int playerIndex2)
	{
		if (playerIndex1 == playerIndex2)
		{
			return true;
		}

		if ((uint)playerIndex1 >= MaxPlayers || (uint)playerIndex2 >= MaxPlayers)
		{
			return false;
		}

		return (Relationships[playerIndex1 * MaxPlayers + playerIndex2] & (byte)PlayerRelationship.Ally) != 0;
	}
}
