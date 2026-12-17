namespace Realm.Ecs.Common;

/// <summary>
///     Attribute for defining a stat type's metadata.
/// </summary>
public class StatDefinitionAttribute : DefinitionAttribute
{
	/// <summary>Names a stat type a map or the engine defines.</summary>
	/// <param name="id">The id the stat is authored and referenced under.</param>
	/// <param name="displayName">The text shown for the stat, or null to show the id.</param>
	/// <param name="description">The tooltip text for the stat, or null for none.</param>
	public StatDefinitionAttribute(string id, string? displayName = null, string? description = null)
		: base(id, displayName, description)
	{
	}
}