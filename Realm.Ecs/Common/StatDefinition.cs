namespace Realm.Ecs.Common;

/// <summary>
///     Represents a Stat Definition.
/// </summary>
public class StatDefinition : Definition
{
	/// <summary>Creates the definition a stat is stated by.</summary>
	/// <param name="id">The identifier a definition refers to the stat by.</param>
	/// <param name="displayName">The name the stat is shown by, or null for the identifier.</param>
	/// <param name="description">The text that explains the stat, or null for none.</param>
	public StatDefinition(string id, string? displayName = null, string? description = null)
		: base(id, displayName, description)
	{
	}
}