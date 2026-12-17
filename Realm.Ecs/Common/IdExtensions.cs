using Realm.Ecs.Services;

namespace Realm.Ecs.Common;

/// <summary>
///     Provides extension methods for type-safe ID construction from the DefinitionManager.
/// </summary>
public static class IdExtensions
{
	/// <summary>
	///     Creates a type-safe TagId wrapper from a string.
	///     Performs a runtime check to ensure the ID is registered with the DefinitionManager.
	/// </summary>
	/// <param name="id">The tag name the map authored.</param>
	/// <param name="manager">The definitions the loaded map registered.</param>
	/// <returns>The tag's identifier, ready to store in a component.</returns>
	public static TagId AsTagId(this string id, DefinitionManager manager)
	{
		var tag = manager.GetTag(id);
		if (tag == null)
			throw new ArgumentException($"Tag ID '{id}' is not registered with the DefinitionManager.");
		return new TagId(tag.Value.Definition.Id);
	}

	/// <summary>
	///     Creates a type-safe ResourceId wrapper from a string.
	///     Performs a runtime check to ensure the ID is registered with the DefinitionManager.
	/// </summary>
	public static ResourceId AsResourceId(this string id, DefinitionManager manager)
	{
		var resource = manager.GetResource(id);
		if (resource == null)
			throw new ArgumentException($"Resource ID '{id}' is not registered with the DefinitionManager.");
		return new ResourceId(resource.Value.Definition.Id);
	}

	/// <summary>
	///     Creates a type-safe StatId wrapper from a string.
	///     Performs a runtime check to ensure the ID is registered with the DefinitionManager.
	/// </summary>
	public static StatId AsStatId(this string id, DefinitionManager manager)
	{
		var stat = manager.GetStat(id);
		if (stat == null)
			throw new ArgumentException($"Stat ID '{id}' is not registered with the DefinitionManager.");
		return new StatId(stat.Value.Definition.Id);
	}
}