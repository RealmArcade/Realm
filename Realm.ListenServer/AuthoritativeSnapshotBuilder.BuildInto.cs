using System.Numerics;
using Realm.Ecs;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Combat;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Meta;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Replication;
using Realm.Ecs.Services;
using Realm.Shared.Network;

namespace Realm.ListenServer;

public partial class AuthoritativeSnapshotBuilder
	{
	public void BuildInto(ref WorldSnapshot snapshot, int peerId, int sequence, PlayerEntity viewer, bool forceBaseline, List<AbilityStateDelta> preparedAbilityDeltas, bool restateStatements = false)
	{
		SnapshotPeerState state = _peerStates.Get(peerId);
		bool isBaseline = forceBaseline || state.LastBaselineSequence < 0;
		if (isBaseline)
		{
			state.LastBaselineSequence = sequence;
			state.ResetForDescription();
		}
		else if (restateStatements)
		{
			ForgetOnceOnlyStatements(state);
		}

		bool statesEverything = isBaseline || restateStatements;

		CollectDescribedUnits(viewer.Value, sequence);
		_describedUnitStates.Clear();

		snapshot.ResetForDescription(sequence, isBaseline, isBaseline ? sequence : state.LastBaselineSequence);
		if (isBaseline) snapshot.UnitComponentPresence = new List<UnitComponentPresence>(_describedUnits.Count);

		for (int index = 0; index < _describedUnits.Count; index++)
		{
			(Entity unitEntity, Vector3 unitPosition) = _describedUnits[index];

			UnitSnapshot described;
			if (!_descriptions.TryGetUnitRecord(sequence, unitEntity.Id, out described))
			{
				described = DescribeUnit(unitEntity, unitPosition);
				_descriptions.SetUnitRecord(sequence, unitEntity.Id, in described);
			}

			if (!state.SentUnits.TryGetValue(unitEntity.Id, out UnitDescriptionState? held))
			{
				held = new UnitDescriptionState(UnitCodecs.Length);

				if (state.UnseenUnitComponents.Remove(unitEntity.Id, out ulong toldBeforeLeavingSight)) held.ToldCodecMask = toldBeforeLeavingSight;

				state.SentUnits[unitEntity.Id] = held;
			}

			_describedUnitStates.Add(held);

			bool sameUnitAsSent = IsSameUnitAsSent(in described, in held.SentRecord);

			if (!isBaseline && !sameUnitAsSent) held.ForgetToldPayloadBytes();

			if (!statesEverything && MatchesIn(in described, in held.SentRecord)) continue;

			held.SentRecord = described;

			if (!statesEverything && sameUnitAsSent && held.ToldDefinition != null && string.Equals(held.ToldDefinition, described.UnitId, StringComparison.Ordinal))
			{
				described.UnitId = string.Empty;
			}
			else
			{
				held.ToldDefinition = described.UnitId;
			}

			snapshot.Units.Add(described);
		}

		if (statesEverything) AppendRuleEntries(snapshot.Catalog);
		AppendTextEntries(state, snapshot.Catalog, statesEverything);
		AppendLoot(state, ref snapshot, statesEverything);
		AppendContentPayloads(state, snapshot, statesEverything);
		if (preparedAbilityDeltas.Count > 0) snapshot.AbilityStates.AddRange(preparedAbilityDeltas);

		AppendComponentDeltas(state, snapshot, sequence, isBaseline);
		ForgetUntrackedUnitComponents(state, ref snapshot, isBaseline);
	}

	private static void ForgetOnceOnlyStatements(SnapshotPeerState state)
	{
		state.StringTableCursor = 0;
		state.SentContentIds.Clear();
		foreach (UnitDescriptionState held in state.SentUnits.Values) held.ToldDefinition = null;
	}

	private static bool IsSameUnitAsSent(in UnitSnapshot described, in UnitSnapshot sent)
	{
		if (sent.IsDead || string.IsNullOrEmpty(sent.UnitId)) return false;
		if (!string.Equals(described.UnitId, sent.UnitId, StringComparison.Ordinal)) return false;
		if (described.OwnerPlayerIndex != sent.OwnerPlayerIndex) return false;
		return described.IsBuilding == sent.IsBuilding;
	}

	private static bool MatchesIn(in UnitSnapshot described, in UnitSnapshot sent)
	{
		if (described.EntityId != sent.EntityId) return false;
		if (described.OwnerPlayerEntityId != sent.OwnerPlayerEntityId) return false;
		if (described.OwnerPlayerIndex != sent.OwnerPlayerIndex) return false;
		if (described.RotationY != sent.RotationY) return false;
		if (described.CurrentHp != sent.CurrentHp) return false;
		if (described.MaxHp != sent.MaxHp) return false;
		if (described.IsDead != sent.IsDead) return false;
		if (described.IsBuilding != sent.IsBuilding) return false;
		if (described.Position.X != sent.Position.X || described.Position.Y != sent.Position.Y || described.Position.Z != sent.Position.Z) return false;

		return string.Equals(described.UnitId, sent.UnitId, StringComparison.Ordinal);
	}
}
