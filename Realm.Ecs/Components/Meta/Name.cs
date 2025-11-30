using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Meta;

/// <summary>
/// Holds the human-readable display name string for an entity.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Name
{
	/// <summary>The registered identifier of the display name.</summary>
	public int StringId;

	/// <summary>Creates the component for a display name, registering it when it is new.</summary>
	/// <param name="value">The name the entity is shown by.</param>
	public Name(string value)
	{
		StringId = StringRegistry.GetOrAdd(value);
	}

	/// <summary>The display name, read and written through its registered identifier.</summary>
	public string Value
	{
		get => StringRegistry.Get(StringId);
		set => StringId = StringRegistry.GetOrAdd(value);
	}
}
