using System.Runtime.InteropServices;

namespace Realm.Ecs.Common;

/// <summary>
///     A type-safe wrapper for a Tag ID.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct TagId
{
	/// <summary>The registered identifier of the tag name.</summary>
	public int StringId { get; }

	/// <summary>Creates the identifier for a tag, registering the name when it is new.</summary>
	/// <param name="value">The tag name.</param>
	public TagId(string value)
	{
		StringId = StringRegistry.GetOrAdd(value);
	}

	/// <summary>The tag name this identifier was registered from.</summary>
	public string Value => StringRegistry.Get(StringId);
}
