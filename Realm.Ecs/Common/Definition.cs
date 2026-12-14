namespace Realm.Ecs.Common;

/// <summary>
///     A common base class for serializable definitions like resources or stats.
/// </summary>
public class Definition
{
	/// <summary>Creates a definition, taking the id as the display name when none is given.</summary>
	/// <param name="id">Identifier the definition is referenced by.</param>
	/// <param name="displayName">Name a player reads, or null to reuse the id.</param>
	/// <param name="description">Text shown with the definition, or null for none.</param>
	public Definition(string id, string? displayName = null, string? description = null)
	{
		Id = id;
		DisplayName = displayName ?? id;
		Description = description ?? string.Empty;
	}

	/// <summary>Identifier the definition is referenced by.</summary>
	public string Id { get; set; }
	/// <summary>Name a player reads in a list or a tooltip.</summary>
	public string DisplayName { get; set; }
	/// <summary>Text shown with the definition.</summary>
	public string Description { get; set; }
}