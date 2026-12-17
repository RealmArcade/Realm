namespace Realm.Ecs.Common;

/// <summary>
///     Base attribute for defining metadata for various game elements (tags, resources, stats).
///     This allows game elements to be defined directly in code with associated display information.
/// </summary>
[AttributeUsage(AttributeTargets.Struct)]
public abstract class DefinitionAttribute : Attribute
{
	/// <summary>Declares the identity and the text a code-defined game element is known by.</summary>
	/// <param name="id">Identifier the element is referenced by.</param>
	/// <param name="displayName">Name a player reads, or null to reuse the id.</param>
	/// <param name="description">Text shown with the element, or null for none.</param>
	public DefinitionAttribute(string id, string? displayName = null, string? description = null)
	{
		Id = id;
		DisplayName = displayName ?? id;
		Description = description ?? string.Empty;
	}

	/// <summary>Identifier the element is referenced by.</summary>
	public string Id { get; }
	/// <summary>Name a player reads in a list or a tooltip.</summary>
	public string DisplayName { get; set; }
	/// <summary>Text shown with the element.</summary>
	public string Description { get; set; }
}