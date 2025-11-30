using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Combat;

/// <summary>
///     Marks a unit as summoned with a lifespan. A zero remaining time means it lasts until killed.
///     The source entity is kept so a caster's per-template summon cap can be counted without
///     trusting ownership alone, which changes when a summon is converted or gifted.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct SummonedUnit
{
	/// <summary>The seconds the summon has left, or zero when it lasts until it is killed.</summary>
	public float Remaining;

	/// <summary>The seconds it was summoned for, which a timer shows against <see cref="Remaining" />.</summary>
	public float Duration;

	/// <summary>The entity that summoned it, kept so a per-template summon cap counts by caster rather than by owner.</summary>
	public int SourceEntityId;

	/// <summary>The player the summon currently belongs to, which changes when a summon is converted or gifted.</summary>
	public int OwnerPlayerIndex;

	/// <summary>The identifier of the summon's template in the string registry.</summary>
	public int TemplateStringId;

	/// <summary>Describes a new summon, whose whole lifespan starts at the time it is given.</summary>
	/// <param name="remaining">The seconds it lasts, or zero for a summon that lasts until killed.</param>
	/// <param name="sourceEntityId">The entity that summoned it.</param>
	/// <param name="ownerPlayerIndex">The player it belongs to.</param>
	/// <param name="templateStringId">The identifier of its template in the string registry.</param>
	public SummonedUnit(float remaining, int sourceEntityId, int ownerPlayerIndex, int templateStringId)
	{
		Remaining = remaining;
		Duration = remaining;
		SourceEntityId = sourceEntityId;
		OwnerPlayerIndex = ownerPlayerIndex;
		TemplateStringId = templateStringId;
	}
}
