using System.Runtime.InteropServices;

namespace Realm.Ecs.Common;

/// <summary>
/// A type-safe unmanaged identifier wrapper for a resource category.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public readonly record struct ResourceId
{
	/// <summary>The registered identifier of the resource category name.</summary>
	public int StringId { get; }

	/// <summary>Creates the identifier for a resource category, registering the name when it is new.</summary>
	/// <param name="value">The category name, such as the text a definition declares.</param>
	public ResourceId(string value)
	{
		StringId = StringRegistry.GetOrAdd(value);
	}

	/// <summary>The resource category name this identifier was registered from.</summary>
	public string Value => StringRegistry.Get(StringId);

	/// <summary>Lets a resource category name stand where its identifier is expected.</summary>
	/// <param name="value">The category name.</param>
	/// <returns>The identifier the name is registered under.</returns>
	public static implicit operator ResourceId(string value) => new(value);

	/// <summary>Lets a resource identifier stand where its category name is expected.</summary>
	/// <param name="id">The identifier.</param>
	/// <returns>The category name the identifier was registered from.</returns>
	public static implicit operator string(ResourceId id) => id.Value;
}
