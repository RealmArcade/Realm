using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Meta;

/// <summary>
/// Defines visual mesh scaling factor for an entity.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public struct ModelScale
{
	/// <summary>The factor the entity's mesh is drawn at, where one is its authored size.</summary>
	public float Value;

	/// <summary>Wraps one scaling factor.</summary>
	/// <param name="value">The factor the entity's mesh is drawn at.</param>
	public ModelScale(float value)
	{
		Value = value;
	}

	/// <summary>Reads the factor as a plain number, so a scale can be used where a float is wanted.</summary>
	/// <param name="scale">The scale to read.</param>
	/// <returns>The factor the scale holds.</returns>
	public static implicit operator float(ModelScale scale) => scale.Value;
	/// <summary>Wraps a plain number as a scale, so a scale can be assigned from a float.</summary>
	/// <param name="value">The factor to wrap.</param>
	/// <returns>The scale over that factor.</returns>
	public static implicit operator ModelScale(float value) => new(value);
}
