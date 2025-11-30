using System;
using Godot;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Ecs;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Meta;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Stats;
using Realm.Shared;
using Vector3 = System.Numerics.Vector3;

namespace Realm.Client.Services;

public sealed class PresentationTransform
{
	private const float StationaryVelocitySquared = 0.01f;

	public bool TryGetInterpolatedTransform(Entity entity, float fraction, out Vector3 position, out float rotationY)
	{
		position = Vector3.Zero;
		rotationY = 0f;

		if (GameContext.World == null || !SimulationService.World.IsAlive(entity)) return false;

		if (SimulationService.World.Has<Position>(entity))
		{
			Vector3 curPos = SimulationService.World.Get<Position>(entity).Value;
			Vector3 prevPos = SimulationService.World.Has<PreviousPosition>(entity) ? SimulationService.World.Get<PreviousPosition>(entity).Value : curPos;
			position = Vector3.Lerp(prevPos, curPos, fraction);
		}

		if (SimulationService.World.Has<RotationY>(entity))
		{
			float curRot = SimulationService.World.Get<RotationY>(entity).Value;
			float prevRot = SimulationService.World.Has<PreviousRotationY>(entity) ? SimulationService.World.Get<PreviousRotationY>(entity).Value : curRot;
			rotationY = Mathf.LerpAngle(prevRot, curRot, fraction);
		}

		return true;
	}

	public (Vector3 Position, float RotationY) GetInterpolatedTransform(Entity entity, float fraction)
	{
		TryGetInterpolatedTransform(entity, fraction, out var pos, out var rotY);
		return (pos, rotY);
	}

	public void PresentationQueryAction(Entity entity, ref LatestDescription target)
	{
		if (!SimulationService.World.Has<Position>(entity)) return;

		if (MultiplayerSyncDiagnostics.IsRecording) MultiplayerSyncDiagnostics.RecordPresentationStep(entity.Id, GameContext.NetworkService?.LastAppliedSnapshotSequenceForDiagnostics ?? -1);

		int localPlayerIndex = GameContext.Host?.LocalPlayerIndex ?? -1;
		bool localOrderBelievedHeld = SimulationService.World.Has<MoveTo>(entity)
		                              && SimulationService.World.Has<UnitOwnerPlayer>(entity)
		                              && SimulationService.World.Get<UnitOwnerPlayer>(entity).PlayerIndex == localPlayerIndex;
		if (!GameContext.SnapshotTimeline.TrySample(entity.Id, localOrderBelievedHeld, out Vector3 sampledPosition, out float sampledRotationY, out Vector3 sampledVelocity)) return;

		Vector3 currentPos = SimulationService.World.Get<Position>(entity).Value;

		if (MultiplayerSyncDiagnostics.IsRecording && (sampledPosition - currentPos).LengthSquared() > 4f)
		{
			MultiplayerSyncDiagnostics.RecordPresentationStepDetail(entity.Id, currentPos, sampledPosition, 1f, sampledPosition);
		}

		PositionWriteTrace.MarkPresentation(entity, 1f, currentPos, sampledPosition, sampledPosition, target.Position);
		SimulationService.World.Set(entity, new Position(sampledPosition));
		SimulationService.World.SetOrAdd(entity, new Velocity(sampledVelocity));

		target.RotationY = sampledRotationY;
	}
}
