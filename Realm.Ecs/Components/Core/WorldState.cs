using System.Runtime.InteropServices;
namespace Realm.Ecs.Components.Core;

/// <summary>
///     Holds global world simulation state such as elapsed game time and day-night cycle parameters.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct WorldState
{
	/// <summary>How many seconds of game time the world has simulated.</summary>
	public float GameElapsedTime;

	/// <summary>The index of the time-of-day step the cycle currently sits in.</summary>
	public int TimeOfDayIndex;

	/// <summary>How far the world has come through the current time-of-day step, in seconds.</summary>
	public float TimeOfDayTimer;

	/// <summary>Whether the day-night cycle advances, kept as a byte so the component stays blittable.</summary>
	public byte DayNightCycleEnabledByte;

	/// <summary>Creates the world state with the time and cycle it starts from.</summary>
	/// <param name="gameElapsedTime">How many seconds of game time have already run.</param>
	/// <param name="timeOfDayIndex">The time-of-day step the cycle starts in.</param>
	/// <param name="timeOfDayTimer">How far into that step the cycle starts.</param>
	/// <param name="dayNightCycleEnabled">Whether the cycle advances at all.</param>
	public WorldState(float gameElapsedTime, int timeOfDayIndex, float timeOfDayTimer, bool dayNightCycleEnabled)
	{
		GameElapsedTime = gameElapsedTime;
		TimeOfDayIndex = timeOfDayIndex;
		TimeOfDayTimer = timeOfDayTimer;
		DayNightCycleEnabledByte = dayNightCycleEnabled ? (byte)1 : (byte)0;
	}

	/// <summary>Whether the day-night cycle advances, read and written through the byte the struct stores.</summary>
	public bool DayNightCycleEnabled
	{
		get => DayNightCycleEnabledByte != 0;
		set => DayNightCycleEnabledByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>Splits the state into its values, so a reader takes them apart in one statement.</summary>
	/// <param name="gameElapsedTime">Receives how many seconds of game time have run.</param>
	/// <param name="timeOfDayIndex">Receives the time-of-day step the cycle sits in.</param>
	/// <param name="timeOfDayTimer">Receives how far the cycle has come through that step.</param>
	/// <param name="dayNightCycleEnabled">Receives whether the cycle advances.</param>
	public void Deconstruct(out float gameElapsedTime, out int timeOfDayIndex, out float timeOfDayTimer, out bool dayNightCycleEnabled)
	{
		gameElapsedTime = GameElapsedTime;
		timeOfDayIndex = TimeOfDayIndex;
		timeOfDayTimer = TimeOfDayTimer;
		dayNightCycleEnabled = DayNightCycleEnabled;
	}
}