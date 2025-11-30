using System.Collections.Generic;

namespace Realm.Ecs.Replication;

/// <summary>
///     Applies a set of replicated deltas to a mirror in the order the authority recorded them, which is what a receiver
///     does when it builds a unit from a record of changes that arrived before the unit existed.
/// </summary>
public static class ReplicatedPayloadReplay
{
	/// <summary>
	///     Writes every change into the mirror, refusing a component change whose payload does not match the size the codec
	///     states and reporting that refusal instead of writing it, so a malformed change cannot reach the rest of the state.
	/// </summary>
	/// <param name="mirror">The state the changes are written into.</param>
	/// <param name="componentDeltas">The component changes to apply, or null for none.</param>
	/// <param name="abilityStates">The ability changes to apply, or null for none.</param>
	/// <param name="staticTexts">The text label changes to apply, or null for none.</param>
	/// <param name="errors">The list refusals are reported to, or null to report none.</param>
	/// <param name="coldPayloads">The cold payload changes to apply first, or null for none.</param>
	public static void Replay(
		ReplicatedStateMirror mirror,
		List<ComponentDelta>? componentDeltas,
		List<AbilityStateDelta>? abilityStates,
		List<StaticTextDelta>? staticTexts,
		List<string>? errors,
		List<ColdPayloadDelta>? coldPayloads = null)
	{
		if (coldPayloads != null)
		{
			for (int i = 0; i < coldPayloads.Count; i++)
			{
				mirror.RecordColdPayload(coldPayloads[i]);
			}
		}

		if (componentDeltas != null)
		{
			for (int i = 0; i < componentDeltas.Count; i++)
			{
				var delta = componentDeltas[i];
				var codec = ReplicatedComponents.Find(delta.ComponentTypeId);
				if (codec == null)
				{
					errors?.Add($"unregistered component type {delta.ComponentTypeId}");
					continue;
				}

				if (delta.Bytes == null || (delta.Bytes.Length != 0 && delta.Bytes.Length != codec.SizeInBytes))
				{
					errors?.Add($"{codec.ComponentName} carries {delta.Bytes?.Length ?? 0} bytes, expected {codec.SizeInBytes} or a removal tombstone");
					continue;
				}

				mirror.RecordComponent(delta);
			}
		}

		if (abilityStates != null)
		{
			for (int i = 0; i < abilityStates.Count; i++)
			{
				mirror.RecordAbility(abilityStates[i]);
			}
		}

		if (staticTexts != null)
		{
			for (int i = 0; i < staticTexts.Count; i++)
			{
				var text = staticTexts[i];
				if (text.Destroyed != 0)
				{
					mirror.Texts.Remove(text.Handle);
					continue;
				}
				mirror.RecordText(text);
			}
		}
	}
}
