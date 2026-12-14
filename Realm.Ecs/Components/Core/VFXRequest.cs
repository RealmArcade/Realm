using System.Runtime.InteropServices;
using System.Numerics;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Represents a request to spawn a visual effect.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct VFXRequest
{
	public int StringId;
	public Vector3 Position;
	public Vector3 TargetPosition;
	public float Scale;
	public float Speed;
	public int EntityId;
	public int OwnerPlayerIndex;
	public int SourceEntityId;

	public byte IsSkillShotByte;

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

	public bool IsSkillShot
	{
		get => IsSkillShotByte != 0;
		set => IsSkillShotByte = value ? (byte)1 : (byte)0;
	}

	public string EffectTypeId
	{
		get => StringRegistry.Get(StringId);
		set => StringId = StringRegistry.GetOrAdd(value);
	}
}
