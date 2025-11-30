using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Identifies the prop definition archetype for an entity.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct PropIdentity
{
	/// <summary>The prop definition by string identifier, so the component stays blittable.</summary>
	public int StringId;

	/// <summary>Creates the identity from the prop definition's identifier, registering it when it is new.</summary>
	/// <param name="propId">The prop definition's identifier.</param>
	public PropIdentity(string propId)
	{
		StringId = StringRegistry.GetOrAdd(propId);
	}

	/// <summary>The prop definition by name, which reads and writes the identifier the simulation uses.</summary>
	public string PropId
	{
		get => StringRegistry.Get(StringId);
		set => StringId = StringRegistry.GetOrAdd(value);
	}
}
