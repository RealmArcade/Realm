using System.Runtime.InteropServices;
using System.Numerics;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Represents a request to spawn a visual effect.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct VFXRequest
{
	/// <summary>The string registry id of the effect the request spawns.</summary>
	public int StringId;
	/// <summary>Where the effect starts, in world space.</summary>
	public Vector3 Position;
	/// <summary>Where a travelling effect ends, in world space.</summary>
	public Vector3 TargetPosition;
	/// <summary>The size multiplier the effect is drawn at.</summary>
	public float Scale;
	/// <summary>How fast a travelling effect covers the distance to its target, in meters per second.</summary>
	public float Speed;
	/// <summary>The unit the effect is attached to, or -1 when it is anchored in the world.</summary>
	public int EntityId;
	/// <summary>The player whose colour the effect takes, so a viewer can tell whose effect it is.</summary>
	public int OwnerPlayerIndex;
	/// <summary>The unit that caused the effect, or -1 when nothing owns it.</summary>
	public int SourceEntityId;

	/// <summary>Whether the effect is a skill shot, kept as a byte so the component stays blittable.</summary>
	public byte IsSkillShotByte;

	/// <summary>Builds a request for one visual effect.</summary>
	/// <param name="effectTypeId">The id of the effect asset to spawn.</param>
	/// <param name="position">Where the effect starts, in world space.</param>
	/// <param name="targetPosition">Where a travelling effect ends, in world space.</param>
	/// <param name="scale">The size multiplier the effect is drawn at.</param>
	/// <param name="speed">How fast the effect travels, in meters per second.</param>
	/// <param name="entityId">The unit the effect is attached to, or -1 for a world-anchored effect.</param>
	/// <param name="ownerPlayerIndex">The player whose colour the effect takes.</param>
	/// <param name="sourceEntityId">The unit that caused the effect, or -1 for none.</param>
	/// <param name="isSkillShot">Whether the effect is drawn along its travel line.</param>
	public VFXRequest(string effectTypeId, Vector3 position, Vector3 targetPosition, float scale, float speed, int entityId = -1, int ownerPlayerIndex = 0, int sourceEntityId = -1, bool isSkillShot = false)
	{
		StringId = StringRegistry.GetOrAdd(effectTypeId);
		Position = position;
		TargetPosition = targetPosition;
		Scale = scale;
		Speed = speed;
		EntityId = entityId;
		OwnerPlayerIndex = ownerPlayerIndex;
		SourceEntityId = sourceEntityId;
		IsSkillShotByte = isSkillShot ? (byte)1 : (byte)0;
	}

	/// <summary>Whether the effect is a skill shot, which the client draws along its travel line.</summary>
	public bool IsSkillShot
	{
		get => IsSkillShotByte != 0;
		set => IsSkillShotByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>The effect's asset id, resolved through the string registry.</summary>
	public string EffectTypeId
	{
		get => StringRegistry.Get(StringId);
		set => StringId = StringRegistry.GetOrAdd(value);
	}
}
