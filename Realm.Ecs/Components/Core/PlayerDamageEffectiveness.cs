using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
///     The multiplier a player's damage carries against each other player, which is how a rule states that one side of a
///     contest is currently less effective than another without changing the units themselves.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct PlayerDamageEffectiveness
{
	public const float FullEffectiveness = 1f;

	/// <summary>Holds one multiplier per player slot, indexed by the player the damage is aimed at.</summary>
	[InlineArray(EcsWorld.MAX_PLAYERS)]
	public struct EffectivenessAgainstPlayers
	{
		private float _firstAgainst;
	}

	/// <summary>The multiplier this player's damage carries against each other player, indexed by player slot.</summary>
	public EffectivenessAgainstPlayers AgainstPlayers;

	/// <summary>Builds a table where every player takes full damage, which a rule that imposes no handicap starts from.</summary>
	/// <returns>The table at full effectiveness against everyone.</returns>
	public static PlayerDamageEffectiveness AtFullEffectiveness()
	{
		var table = new PlayerDamageEffectiveness();
		table.Fill(FullEffectiveness);
		return table;
	}

	/// <summary>Sets the same multiplier against every player, so a rule can change a whole side of a contest at once.</summary>
	/// <param name="multiplier">The multiplier to store for every player.</param>
	public void Fill(float multiplier)
	{
		for (int playerIndex = 0; playerIndex < EcsWorld.MAX_PLAYERS; playerIndex++)
		{
			AgainstPlayers[playerIndex] = multiplier;
		}
	}

	/// <summary>
	///     Reads the multiplier against one player. A slot outside the roster, or one that holds a value no rule could set,
	///     answers full effectiveness, so a broken table never makes a unit harmless.
	/// </summary>
	/// <param name="playerIndex">The player the damage is aimed at.</param>
	/// <returns>The multiplier to apply, or one when it cannot be read.</returns>
	public float GetAgainst(int playerIndex)
	{
		if (playerIndex < 0 || playerIndex >= EcsWorld.MAX_PLAYERS) return FullEffectiveness;

		float multiplier = AgainstPlayers[playerIndex];
		return float.IsFinite(multiplier) && multiplier >= 0f ? multiplier : FullEffectiveness;
	}

	/// <summary>Sets the multiplier against one player, refusing a slot outside the roster and clamping a value below zero.</summary>
	/// <param name="playerIndex">The player the damage is aimed at.</param>
	/// <param name="multiplier">The multiplier to apply, where one is full damage and zero is none.</param>
	public void SetAgainst(int playerIndex, float multiplier)
	{
		if (playerIndex < 0 || playerIndex >= EcsWorld.MAX_PLAYERS) return;

		AgainstPlayers[playerIndex] = float.IsFinite(multiplier) ? MathF.Max(0f, multiplier) : FullEffectiveness;
	}
}
