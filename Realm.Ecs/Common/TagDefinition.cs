namespace Realm.Ecs.Common;

/// <summary>
///     Represents a Tag Definition.
/// </summary>
public class TagDefinition : Definition
{
	/// <summary>Defines one tag a map may grant to units, buildings and abilities.</summary>
	/// <param name="id">The tag's identifier, which the definitions reference.</param>
	/// <param name="displayName">The name an authoring surface shows, or null to show the identifier.</param>
	/// <param name="description">The help text an authoring surface shows, or null for none.</param>
	public TagDefinition(string id, string? displayName = null, string? description = null)
		: base(id, displayName, description)
	{
	}
}