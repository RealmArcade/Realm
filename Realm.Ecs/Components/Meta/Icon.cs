using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Meta;

/// <summary>
/// Identifies the UI icon resource path for an entity.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Icon
{
	/// <summary>The identifier of the icon's resource path in the string registry.</summary>
	public int StringId;

	/// <summary>Names the icon an entity is drawn with.</summary>
	/// <param name="path">The resource path of the icon.</param>
	public Icon(string path)
	{
		StringId = StringRegistry.GetOrAdd(path);
	}

	/// <summary>The icon's resource path as the string registry resolves it from <see cref="StringId" />.</summary>
	public string Path
	{
		get => StringRegistry.Get(StringId);
		set => StringId = StringRegistry.GetOrAdd(value);
	}
}
