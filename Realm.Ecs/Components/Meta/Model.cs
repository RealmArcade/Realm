using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Meta;

/// <summary>
/// Identifies the 3D visual mesh model path for an entity.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Model
{
	/// <summary>Registry id of the mesh path, so drawing reads a number instead of a string.</summary>
	public int StringId;

	/// <summary>Creates the identity from the authored mesh path.</summary>
	/// <param name="path">The authored path of the mesh the client loads.</param>
	public Model(string path)
	{
		StringId = StringRegistry.GetOrAdd(path);
	}

	/// <summary>Mesh path as it was authored, resolved through the string registry on each read.</summary>
	public string Path
	{
		get => StringRegistry.Get(StringId);
		set => StringId = StringRegistry.GetOrAdd(value);
	}
}
