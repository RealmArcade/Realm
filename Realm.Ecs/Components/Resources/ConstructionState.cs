using System;
using System.Runtime.InteropServices;
namespace Realm.Ecs.Components.Resources;

/// <summary>
///     Tracks the construction progress of a building entity, from placement to completion.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct ConstructionState
{
	/// <summary>Seconds the building takes to finish at full progress.</summary>
	public float TotalBuildTime;

	/// <summary>Seconds of building done so far.</summary>
	public float Progress;

	/// <summary>
	///     How far the built state may reach, as a fraction of the total, which lets a damaged or upgraded building stop
	///     short of full completion.
	/// </summary>
	public float CompletionCeilingFraction;

	/// <summary>Creates the state of a building that has just been placed and has not been built yet.</summary>
	/// <param name="totalBuildTime">Seconds the building takes to finish.</param>
	public ConstructionState(float totalBuildTime)
	{
		TotalBuildTime = totalBuildTime;
		Progress = 0f;
		CompletionCeilingFraction = 1f;
	}

	/// <summary>The progress the building may reach now, which is the total scaled by its completion ceiling.</summary>
	public readonly float ProgressCeiling => TotalBuildTime * Math.Clamp(CompletionCeilingFraction, 0f, 1f);

	/// <summary>Whether the building reached full completion and may produce, attack or be used.</summary>
	public readonly bool IsComplete => CompletionCeilingFraction >= 1f && Progress >= TotalBuildTime;
}
