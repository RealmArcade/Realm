using System.Collections.Generic;
using System.Numerics;

namespace Realm.Shared.Simulation;

public readonly struct ServerCommandResult
{
	public readonly bool NeedsBuildUnit;
	public readonly string? BuildUnitType;
	public readonly Vector3 BuildPosition;
	public readonly int BuildPeerOwner;
	public readonly int BuildWorkerServerEntityId;

	public readonly bool NeedsSpellEffect;
	public readonly string? SpellId;
	public readonly Vector3 SpellPosition;
	public readonly int SpellTargetEntityId;
	public readonly int SpellTargetInventorySlot;

	public readonly List<int> StopVelocityEntityIds;
	public readonly List<int> HoldVelocityEntityIds;

	public readonly List<int> RejectedServerEntityIds;
	public readonly string RejectionReason;

	public readonly bool WasAlreadyAnswered;

	public bool HasRejection => RejectedServerEntityIds.Count > 0 || !string.IsNullOrEmpty(RejectionReason);

	public ServerCommandResult(
		bool needsBuildUnit, string? buildUnitType, Vector3 buildPosition, int buildPeerOwner, int buildWorkerServerEntityId,
		bool needsSpellEffect, string? spellId, Vector3 spellPosition, int spellTargetEntityId, int spellTargetInventorySlot,
		List<int> stopVelocityEntityIds, List<int> holdVelocityEntityIds,
		List<int> rejectedServerEntityIds, string rejectionReason, bool wasAlreadyAnswered = false)
	{
		NeedsBuildUnit = needsBuildUnit;
		BuildUnitType = buildUnitType;
		BuildPosition = buildPosition;
		BuildPeerOwner = buildPeerOwner;
		BuildWorkerServerEntityId = buildWorkerServerEntityId;
		NeedsSpellEffect = needsSpellEffect;
		SpellId = spellId;
		SpellPosition = spellPosition;
		SpellTargetEntityId = spellTargetEntityId;
		SpellTargetInventorySlot = spellTargetInventorySlot;
		StopVelocityEntityIds = stopVelocityEntityIds;
		HoldVelocityEntityIds = holdVelocityEntityIds;
		RejectedServerEntityIds = rejectedServerEntityIds;
		RejectionReason = rejectionReason;
		WasAlreadyAnswered = wasAlreadyAnswered;
	}
}