using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Holds the canonical definition identifier string for an entity template.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct DefinitionId
{
	/// <summary>The registered identifier of the definition name.</summary>
	public int StringId;

	/// <summary>Creates the component for a definition, registering its name when it is new.</summary>
	/// <param name="value">The definition the entity was built from.</param>
	public DefinitionId(string value)
	{
		StringId = StringRegistry.GetOrAdd(value);
	}

	/// <summary>The definition name, read and written through its registered identifier.</summary>
	public string Value
	{
		get => StringRegistry.Get(StringId);
		set => StringId = StringRegistry.GetOrAdd(value);
	}
}
