namespace Realm.Ecs.Common;

/// <summary>
///     Attribute for defining a tag component's metadata.
/// </summary>
public class TagDefinitionAttribute : DefinitionAttribute
{
	/// <summary>Declares the metadata of the tag a component type carries.</summary>
	/// <param name="id">The identifier the tag is referred to by.</param>
	/// <param name="displayName">The name a player or an editor reads, or null to show the identifier.</param>
	/// <param name="description">The text that explains the tag, or null for none.</param>
	public TagDefinitionAttribute(string id, string? displayName = null, string? description = null)
		: base(id, displayName, description)
	{
	}
}