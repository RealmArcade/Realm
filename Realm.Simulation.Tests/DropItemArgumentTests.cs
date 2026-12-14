using NUnit.Framework;
using Realm.Shared.Network;

namespace Realm.Simulation.Tests;

/// <summary>
///     Holds the drop order's argument to what the client composes and the authority reads back. The field that names the
///     unit an item is handed to was added after the item and the pieces, so an argument written without it still reads
///     as a drop on the ground rather than as an item nobody can name.
/// </summary>
[TestFixture]
public class DropItemArgumentTests
{
	[Test]
	public void ComposeWithoutRecipientReadsAsGroundDrop()
	{
		string argument = DropItemArgument.Compose("item/sigil_archer", 3);

		DropItemArgument.Parse(argument, out string itemId, out int charges, out int recipientEntityId);

		Assert.Multiple(() =>
		{
			Assert.That(itemId, Is.EqualTo("item/sigil_archer"));
			Assert.That(charges, Is.EqualTo(3));
			Assert.That(recipientEntityId, Is.Zero);
		});
	}

	[Test]
	public void ComposeWithRecipientCarriesTheUnit()
	{
		string argument = DropItemArgument.Compose("item/coin_small", 25, 4812);

		DropItemArgument.Parse(argument, out string itemId, out int charges, out int recipientEntityId);

		Assert.Multiple(() =>
		{
			Assert.That(itemId, Is.EqualTo("item/coin_small"));
			Assert.That(charges, Is.EqualTo(25));
			Assert.That(recipientEntityId, Is.EqualTo(4812));
		});
	}

	[Test]
	public void LegacyArgumentWithoutRecipientFieldStillParses()
	{
		DropItemArgument.Parse("item/wood_middle|5", out string itemId, out int charges, out int recipientEntityId);

		Assert.Multiple(() =>
		{
			Assert.That(itemId, Is.EqualTo("item/wood_middle"));
			Assert.That(charges, Is.EqualTo(5));
			Assert.That(recipientEntityId, Is.Zero);
		});
	}

	[Test]
	public void RecipientFieldIsWrittenBeforeTheItem()
	{
		string argument = DropItemArgument.Compose("item/sigil_archer", 3, 77);

		Assert.That(argument, Is.EqualTo(">77|item/sigil_archer|3"));
	}

	[Test]
	public void UnreadableRecipientFallsBackToTheGround()
	{
		DropItemArgument.Parse(">archer|item/sigil_archer|35", out string itemId, out int charges, out int recipientEntityId);

		Assert.Multiple(() =>
		{
			Assert.That(itemId, Is.EqualTo("item/sigil_archer"));
			Assert.That(charges, Is.EqualTo(35));
			Assert.That(recipientEntityId, Is.Zero);
		});
	}

	[Test]
	public void ItemKeepsItsOwnSeparators()
	{
		DropItemArgument.Parse(DropItemArgument.Compose("pack/sigils|archer", 2, 991), out string itemId, out int charges, out int recipientEntityId);

		Assert.Multiple(() =>
		{
			Assert.That(itemId, Is.EqualTo("pack/sigils|archer"));
			Assert.That(charges, Is.EqualTo(2));
			Assert.That(recipientEntityId, Is.EqualTo(991));
		});
	}

	[Test]
	public void ChargesAreAtLeastOne()
	{
		DropItemArgument.Parse(DropItemArgument.Compose("item/coin_small", 0, 7), out string itemId, out int charges, out int recipientEntityId);

		Assert.Multiple(() =>
		{
			Assert.That(itemId, Is.EqualTo("item/coin_small"));
			Assert.That(charges, Is.EqualTo(1));
			Assert.That(recipientEntityId, Is.EqualTo(7));
		});
	}

	[Test]
	public void EmptyArgumentNamesNoItem()
	{
		DropItemArgument.Parse(null, out string itemId, out int charges, out int recipientEntityId);

		Assert.Multiple(() =>
		{
			Assert.That(itemId, Is.Empty);
			Assert.That(charges, Is.EqualTo(1));
			Assert.That(recipientEntityId, Is.Zero);
		});
	}
}
