namespace Realm.Ecs.Common;

/// <summary>
///     Represents a Resource Definition.
/// </summary>
public class ResourceDefinition : Definition
{
	/// <summary>Declares a resource a map can define, such as a currency its economy pays out.</summary>
	/// <param name="id">The identifier the resource is referred to by.</param>
	/// <param name="displayName">The name a player reads, or null to show the identifier.</param>
	/// <param name="description">The text a player reads about it, or null for none.</param>
	public ResourceDefinition(string id, string? displayName = null, string? description = null)
		: base(id, displayName, description)
	{
	}
}
