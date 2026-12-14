using System;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Movement;

/// <summary>
/// Defines the movement, locomotion, and crowd footprint properties of an entity.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public struct MovementStats
{
	/// <summary>The top speed the entity steers toward, in world units per second.</summary>
	public float Speed;

	/// <summary>How quickly the entity reaches its speed, in world units per second squared.</summary>
	public float Acceleration;

	/// <summary>How fast the entity turns toward its heading, in degrees per second.</summary>
	public float TurnRate;

	/// <summary>Who wins when two units push each other apart, where a higher value pushes a lower one.</summary>
	public int PushPriority;

	/// <summary>How the entity travels, which decides the terrain and the obstacle layers it may cross.</summary>
	public MovementType Type;

	/// <summary>
	///     Builds movement stats in one call. Acceleration, turn rate and push priority default to zero, and a type that omits
	///     the movement type walks on the ground.
	/// </summary>
	/// <param name="speed">The top speed the entity steers toward.</param>
	/// <param name="acceleration">How quickly the entity reaches its speed.</param>
	/// <param name="turnRate">How fast the entity turns toward its heading.</param>
	/// <param name="pushPriority">Who wins when two units push each other apart.</param>
	/// <param name="movementType">How the entity travels.</param>
	public MovementStats(
		float speed,
		float acceleration = 0f,
		float turnRate = 0f,
		int pushPriority = 0,
		MovementType movementType = Realm.Ecs.Components.Movement.MovementType.Ground)
	{
		Speed = speed;
		Acceleration = acceleration;
		TurnRate = turnRate;
		PushPriority = pushPriority;
		Type = movementType;
	}

	/// <summary>Builds movement stats from a movement type by name, so a map file can state it as text.</summary>
	/// <param name="speed">The top speed the entity steers toward.</param>
	/// <param name="acceleration">How quickly the entity reaches its speed.</param>
	/// <param name="turnRate">How fast the entity turns toward its heading.</param>
	/// <param name="pushPriority">Who wins when two units push each other apart.</param>
	/// <param name="movementType">How the entity travels, by name.</param>
	public MovementStats(
		float speed,
		float acceleration,
		float turnRate,
		int pushPriority,
		string movementType)
		: this(speed, acceleration, turnRate, pushPriority, ParseMovementType(movementType))
	{
	}

	/// <summary>How the entity travels by name, which reads and writes the type the simulation uses.</summary>
	public string MovementType
	{
		get => Type switch
		{
			Realm.Ecs.Components.Movement.MovementType.Air => "Air",
			Realm.Ecs.Components.Movement.MovementType.Water => "Water",
			Realm.Ecs.Components.Movement.MovementType.Hover => "Hover",
			_ => "Ground"
		};
		set => Type = ParseMovementType(value);
	}

	private static MovementType ParseMovementType(string? type)
	{
		if (string.Equals(type, "Air", StringComparison.OrdinalIgnoreCase)) return Realm.Ecs.Components.Movement.MovementType.Air;
		if (string.Equals(type, "Water", StringComparison.OrdinalIgnoreCase)) return Realm.Ecs.Components.Movement.MovementType.Water;
		if (string.Equals(type, "Hover", StringComparison.OrdinalIgnoreCase)) return Realm.Ecs.Components.Movement.MovementType.Hover;
		return Realm.Ecs.Components.Movement.MovementType.Ground;
	}
}
