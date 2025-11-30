using System.Runtime.InteropServices;
namespace Realm.Ecs.Components.Core;

/// <summary>
///     Stores the authored horizontal radius of a placeable's selection circle, which decides the size of its selection
///     ring and the area a click picks it within. A value at or below the minimum falls back to the collision radius.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public record struct SelectionRadius(float Value);
