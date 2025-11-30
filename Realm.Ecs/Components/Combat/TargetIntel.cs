using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Combat;

/// <summary>
/// Defines sight range, acquisition range, stealth detection, and target filtering intelligence for an entity.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct TargetIntel
{
	/// <summary>How far the entity sees, which decides the units it reveals in the shroud.</summary>
	public float SightRange;

	/// <summary>How far the entity looks for a target on its own, which may be shorter than its sight.</summary>
	public float AcquisitionRange;

	/// <summary>How the entity detects hidden units, by string identifier.</summary>
	public int DetectionTypeId;

	/// <summary>How hidden the entity itself is, by string identifier.</summary>
	public int StealthStateId;

	/// <summary>Which target types the entity may attack, by string identifier.</summary>
	public int TargetAllowedTypesId;

	/// <summary>
	///     Builds target intelligence in one call. Sight and acquisition range default to fifteen world units, and the three
	///     string values default to an ordinary ground and air unit that sees nothing hidden.
	/// </summary>
	/// <param name="sightRange">How far the entity sees.</param>
	/// <param name="acquisitionRange">How far the entity looks for a target on its own.</param>
	/// <param name="detectionType">How the entity detects hidden units.</param>
	/// <param name="stealthState">How hidden the entity itself is.</param>
	/// <param name="targetAllowedTypes">Which target types the entity may attack.</param>
	public TargetIntel(
		float sightRange = 15f,
		float acquisitionRange = 15f,
		string detectionType = "normal",
		string stealthState = "none",
		string targetAllowedTypes = "ground,air")
	{
		SightRange = sightRange;
		AcquisitionRange = acquisitionRange;
		DetectionTypeId = StringRegistry.GetOrAdd(detectionType);
		StealthStateId = StringRegistry.GetOrAdd(stealthState);
		TargetAllowedTypesId = StringRegistry.GetOrAdd(targetAllowedTypes);
	}

	/// <summary>How the entity detects hidden units, by name.</summary>
	public string DetectionType
	{
		get => StringRegistry.Get(DetectionTypeId);
		set => DetectionTypeId = StringRegistry.GetOrAdd(value);
	}

	/// <summary>How hidden the entity itself is, by name.</summary>
	public string StealthState
	{
		get => StringRegistry.Get(StealthStateId);
		set => StealthStateId = StringRegistry.GetOrAdd(value);
	}

	/// <summary>Which target types the entity may attack, by name.</summary>
	public string TargetAllowedTypes
	{
		get => StringRegistry.Get(TargetAllowedTypesId);
		set => TargetAllowedTypesId = StringRegistry.GetOrAdd(value);
	}
}
