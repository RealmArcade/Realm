namespace Realm.Ecs.AI.Genres;

/// <summary>
///     One entry of an auto-battler shop: the unit the shop can offer and the few facts a buying decision weighs.
/// </summary>
public class AutoBattlerUnitDef
{
	/// <summary>The id the shop and the map use for this unit.</summary>
	public string Id { get; set; } = "warrior_tier1";
	/// <summary>The gold the unit costs.</summary>
	public int Cost { get; set; } = 1;
	/// <summary>The trait the unit brings to a board, which a synergy score counts.</summary>
	public string PrimaryTrait { get; set; } = "Warrior";
	/// <summary>The origin trait the unit brings, which a second synergy counts.</summary>
	public string OriginTrait { get; set; } = "Human";
	/// <summary>Whether the unit fights in the front rank, which decides where the board places it.</summary>
	public bool IsFrontline { get; set; } = true;
}