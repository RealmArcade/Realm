using System.Runtime.InteropServices;
namespace Realm.Ecs.Components.Combat;

/// <summary>
///     Defines which target types an entity's attacks can affect.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct CombatTargeting
{
	/// <summary>The byte behind <see cref="CanTargetAir" />, so the struct stays blittable.</summary>
	public byte CanTargetAirByte;

	/// <summary>The byte behind <see cref="CanTargetGround" />, so the struct stays blittable.</summary>
	public byte CanTargetGroundByte;

	/// <summary>States which kinds of target the entity's attacks may hit.</summary>
	/// <param name="canTargetAir">Whether the attacks reach flying units.</param>
	/// <param name="canTargetGround">Whether the attacks reach units that walk.</param>
	public CombatTargeting(bool canTargetAir, bool canTargetGround)
	{
		CanTargetAirByte = canTargetAir ? (byte)1 : (byte)0;
		CanTargetGroundByte = canTargetGround ? (byte)1 : (byte)0;
	}

	/// <summary>Whether the entity's attacks reach flying units.</summary>
	public bool CanTargetAir
	{
		get => CanTargetAirByte != 0;
		set => CanTargetAirByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>Whether the entity's attacks reach units that walk.</summary>
	public bool CanTargetGround
	{
		get => CanTargetGroundByte != 0;
		set => CanTargetGroundByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>Takes the two flags apart, so a caller can read them as a pair.</summary>
	/// <param name="canTargetAir">Receives whether the attacks reach flying units.</param>
	/// <param name="canTargetGround">Receives whether the attacks reach units that walk.</param>
	public void Deconstruct(out bool canTargetAir, out bool canTargetGround)
	{
		canTargetAir = CanTargetAir;
		canTargetGround = CanTargetGround;
	}
}