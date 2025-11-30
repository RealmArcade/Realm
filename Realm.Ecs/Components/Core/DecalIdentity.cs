using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Identifies the decal resource associated with an entity.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct DecalIdentity
{
	/// <summary>Registry id of the decal, so drawing reads a number instead of a string.</summary>
	public int StringId;

	/// <summary>Creates the identity from the authored decal id.</summary>
	/// <param name="decalId">The authored decal id.</param>
	public DecalIdentity(string decalId)
	{
		StringId = StringRegistry.GetOrAdd(decalId);
	}

	/// <summary>Decal id as it was authored, resolved through the string registry on each read.</summary>
	public string DecalId
	{
		get => StringRegistry.Get(StringId);
		set => StringId = StringRegistry.GetOrAdd(value);
	}
}
