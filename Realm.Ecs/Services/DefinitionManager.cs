using System.Reflection;
using Realm.Ecs.Common;

namespace Realm.Ecs.Services;

/// <summary>
///     Manages the definitions of all game elements (tags, resources, stats) by discovering them
///     from attributes on structs in specified assemblies.
/// </summary>
public class DefinitionManager
{
	private readonly Dictionary<string, (ResourceDefinition Definition, Type ComponentType)> _resources = new();
	private readonly Dictionary<string, (StatDefinition Definition, Type ComponentType)> _stats = new();
	private readonly Dictionary<string, (TagDefinition Definition, Type ComponentType)> _tags = new();

	/// <summary>
	/// Loads every definition the executing assembly declares, so the manager answers from the attributes it found rather
	/// than from a list a caller maintains.
	/// </summary>
	public DefinitionManager()
	{
		var assembly = Assembly.GetExecutingAssembly();

		LoadDefinitions<TagDefinitionAttribute, TagDefinition>(assembly, _tags);
		LoadDefinitions<ResourceDefinitionAttribute, ResourceDefinition>(assembly, _resources);
		LoadDefinitions<StatDefinitionAttribute, StatDefinition>(assembly, _stats);
	}

	private static void LoadDefinitions<TAttribute, TDefinition>(Assembly assembly,
		Dictionary<string, (TDefinition Definition, Type ComponentType)> dictionary)
		where TAttribute : DefinitionAttribute
		where TDefinition : Definition
	{
		var types = assembly.GetTypes()
			.Where(t => t.IsValueType && t.GetCustomAttribute<TAttribute>() != null);

		foreach (var type in types)
		{
			var attribute = type.GetCustomAttribute<TAttribute>();
			if (attribute != null)
			{
				TDefinition? definition = null;

				if (attribute is TagDefinitionAttribute tagAttr)
					definition =
						(TDefinition)(object)new TagDefinition(tagAttr.Id, tagAttr.DisplayName, tagAttr.Description);
				else if (attribute is ResourceDefinitionAttribute resourceAttr)
					definition = (TDefinition)(object)new ResourceDefinition(resourceAttr.Id, resourceAttr.DisplayName,
						resourceAttr.Description);
				else if (attribute is StatDefinitionAttribute statAttr)
					definition =
						(TDefinition)(object)new StatDefinition(statAttr.Id, statAttr.DisplayName,
							statAttr.Description);

				if (definition != null) dictionary[attribute.Id.ToLowerInvariant()] = (definition, type);
			}
		}
	}

	/// <summary>Reports whether a tag identifier is defined, ignoring case.</summary>
	/// <param name="tagId">The tag identifier to look for.</param>
	/// <returns>Whether a definition states the tag.</returns>
	public bool IsValidTag(string tagId)
	{
		return _tags.ContainsKey(tagId.ToLowerInvariant());
	}

	/// <summary>Finds the definition of a tag and the component type that carries it.</summary>
	/// <param name="tagId">The tag identifier to look for.</param>
	/// <returns>The definition and its component type, or null when nothing defines the tag.</returns>
	public (TagDefinition Definition, Type ComponentType)? GetTag(string tagId)
	{
		return _tags.TryGetValue(tagId.ToLowerInvariant(), out var tagInfo) ? tagInfo : null;
	}

	/// <summary>Reports whether a resource identifier is defined, ignoring case.</summary>
	/// <param name="resourceId">The resource identifier to look for.</param>
	/// <returns>Whether a definition states the resource.</returns>
	public bool IsValidResource(string resourceId)
	{
		return _resources.ContainsKey(resourceId.ToLowerInvariant());
	}

	/// <summary>Finds the definition of a resource and the component type that carries it.</summary>
	/// <param name="resourceId">The resource identifier to look for.</param>
	/// <returns>The definition and its component type, or null when nothing defines the resource.</returns>
	public (ResourceDefinition Definition, Type ComponentType)? GetResource(string resourceId)
	{
		return _resources.TryGetValue(resourceId.ToLowerInvariant(), out var resourceInfo) ? resourceInfo : null;
	}

	/// <summary>Reports whether a stat identifier is defined, ignoring case.</summary>
	/// <param name="statId">The stat identifier to look for.</param>
	/// <returns>Whether a definition states the stat.</returns>
	public bool IsValidStat(string statId)
	{
		return _stats.ContainsKey(statId.ToLowerInvariant());
	}

	/// <summary>Finds the definition of a stat and the component type that carries it.</summary>
	/// <param name="statId">The stat identifier to look for.</param>
	/// <returns>The definition and its component type, or null when nothing defines the stat.</returns>
	public (StatDefinition Definition, Type ComponentType)? GetStat(string statId)
	{
		return _stats.TryGetValue(statId.ToLowerInvariant(), out var statInfo) ? statInfo : null;
	}
}