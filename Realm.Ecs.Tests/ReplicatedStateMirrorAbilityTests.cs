using NUnit.Framework;
using Realm.Ecs.Replication;

namespace Realm.Ecs.Tests
{
	[TestFixture]
	public class ReplicatedStateMirrorAbilityTests
	{
		[Test]
		public void AStatementResolvedFromASlotDropsTheSlotRecordItSupersedes()
		{
			ReplicatedStateMirror mirror = new();
			mirror.RecordAbility(new AbilityStateDelta { ServerEntityId = 7, AbilityIndex = 0, Flags = 2 });
			Assert.That(mirror.Abilities[(7, 0)], Is.EqualTo(2), "The hidden state the authority sent first has to be held.");
			mirror.RecordAbility(new AbilityStateDelta { ServerEntityId = 7, AbilityIndex = -1, AbilityId = "ability/ember", Flags = 2 });

			mirror.RecordResolvedAbilityState(7, 0, "ability/ember", 0);

			Assert.That(mirror.Abilities.ContainsKey((7, 0)), Is.False,
				"A slot record beside the state of the same ability is a second state for it, and the replay applies both.");
			Assert.That(mirror.AbilitiesById[(7, "ember")], Is.EqualTo(0));
			Assert.That(mirror.AbilitiesById.Count, Is.EqualTo(1));
		}

		[Test]
		public void OneAbilitySpeltTwoWaysIsOneEntry()
		{
			ReplicatedStateMirror mirror = new();
			mirror.RecordAbility(new AbilityStateDelta { ServerEntityId = 3, AbilityIndex = -1, AbilityId = "unit/ember", Flags = 2 });
			mirror.RecordResolvedAbilityState(3, -1, "ability/ember", 0);

			Assert.That(mirror.AbilitiesById.Count, Is.EqualTo(1),
				"A map, a template and a screen may spell one ability differently; the record may not hold it twice.");
			Assert.That(mirror.AbilitiesById[(3, "ember")], Is.EqualTo(0), "The last statement is the state the screen holds.");
		}

		[Test]
		public void AStatementThatResolvesNoAbilityIsHeldByItsSlot()
		{
			ReplicatedStateMirror mirror = new();
			mirror.RecordResolvedAbilityState(9, 2, string.Empty, 3);

			Assert.That(mirror.Abilities[(9, 2)], Is.EqualTo(3),
				"An exception the screen cannot place yet is still the only copy of it, and is retried from here.");
			Assert.That(mirror.AbilitiesById, Is.Empty);
		}
	}
}
