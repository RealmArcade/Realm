namespace Realm.Shared.Abilities;

/// <summary>
/// Names the tooltip values that state what an ability costs, so the authority that publishes a price and the client
/// that paints it read the same key.
/// </summary>
public static class AbilityCostKeys
{
	public const string Gold = "CostGold";

	public const string Wood = "CostWood";

	public const string Stone = "CostStone";

	/// <summary>
	/// Names the price of one ability on one unit. The ability id belongs in the key because one unit may price its
	/// abilities differently, and a price stated for one of them must not paint the cards of the others.
	/// </summary>
	/// <param name="abilityId">The ability the price belongs to.</param>
	/// <param name="cost">One of <see cref="Gold"/>, <see cref="Wood"/> or <see cref="Stone"/>.</param>
	/// <returns>The tooltip key that unit's card reads for that ability.</returns>
	public static string ForAbility(string abilityId, string cost) => cost + ":" + abilityId;
}
