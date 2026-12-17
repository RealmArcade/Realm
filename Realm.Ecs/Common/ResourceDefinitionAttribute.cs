namespace Realm.Ecs.Common;

/// <summary>
///     Attribute for defining a resource type's metadata.
/// </summary>
public class ResourceDefinitionAttribute : DefinitionAttribute
{
	/// <summary>Declares the identity and the text of a resource a map or the engine defines in code.</summary>
	/// <param name="id">Identifier the resource is referenced by.</param>
	/// <param name="displayName">Name a player reads, or null to reuse the id.</param>
	/// <param name="description">Text shown with the resource, or null for none.</param>
	public ResourceDefinitionAttribute(string id, string? displayName = null, string? description = null)
		: base(id, displayName, description)
	{
	}
}
