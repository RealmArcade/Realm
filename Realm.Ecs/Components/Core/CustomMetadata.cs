using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Holds a dictionary of arbitrary custom metadata for an entity.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct CustomMetadata
{
	/// <summary>The handle the metadata dictionary is held under in the world's payload store.</summary>
	public int Handle;

	/// <summary>Stores a metadata dictionary and keeps the handle the component names it by.</summary>
	/// <param name="value">The metadata to store.</param>
	public CustomMetadata(Dictionary<string, object> value)
	{
		Handle = ColdPayloadRegistry<Dictionary<string, object>>.Register(value);
	}

	/// <summary>The metadata dictionary the handle resolves to, written into the store when it is set.</summary>
	public Dictionary<string, object> Value
	{
		get => ColdPayloadRegistry<Dictionary<string, object>>.Get(Handle)!;
		set => Handle = ColdPayloadRegistry<Dictionary<string, object>>.Register(value);
	}
}
