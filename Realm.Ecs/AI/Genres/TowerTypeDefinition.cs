namespace Realm.Ecs.AI.Genres;

/// <summary>
/// One tower a tower-defense genre offers, as the map states it: what it costs, how it hits, and what it upgrades into.
/// The bot uses it to price a purchase before it decides to build.
/// </summary>
public class TowerTypeDefinition
{
	/// <summary>The identifier the map names this tower by.</summary>
	public string Id { get; set; } = "arrow_tower";

	/// <summary>What one tower costs to build, in the map's gold.</summary>
	public int Cost { get; set; } = 100;

	/// <summary>The damage one hit deals.</summary>
	public float Damage { get; set; } = 25f;

	/// <summary>How far the tower reaches, in world units.</summary>
	public float Range { get; set; } = 15f;

	/// <summary>How many hits the tower lands per second.</summary>
	public float AttackSpeed { get; set; } = 1.0f;

	/// <summary>The damage type it deals, which decides what mitigation answers it.</summary>
	public string DamageType { get; set; } = "Physical";

	/// <summary>Whether the tower slows what it hits.</summary>
	public bool HasSlow { get; set; } = false;

	/// <summary>The identifier of the tower this one upgrades into, or null when it is the last step.</summary>
	public string? NextUpgradeId { get; set; }

	/// <summary>What the upgrade costs, which the bot prices before it saves for it.</summary>
	public int UpgradeCost { get; set; } = 150;
}