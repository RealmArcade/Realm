using System;
using System.Globalization;

namespace Realm.Shared.Network;

/// <summary>Names the item a drop order puts down together with how many pieces of it leave the inventory.</summary>
public static class DropItemArgument
{
	private const char Separator = '|';

	/// <summary>
	///     Leads the argument that names the unit the pieces are handed to. Without it the argument is the older one,
	///     whose second field is a count: a count and a unit are both numbers, so the field has to say which it is.
	/// </summary>
	private const char RecipientFlag = '>';

	/// <summary>Writes the item, the pieces and the unit the pieces are handed to.</summary>
	/// <param name="itemId">The item that leaves the inventory, which carries no separator of its own.</param>
	/// <param name="charges">How many pieces of it leave.</param>
	/// <param name="recipientEntityId">The unit the pieces are handed to, or zero for the ground.</param>
	public static string Compose(string itemId, int charges, int recipientEntityId = 0)
	{
		string count = Math.Max(1, charges).ToString(CultureInfo.InvariantCulture);
		return recipientEntityId > 0
			? $"{RecipientFlag}{recipientEntityId.ToString(CultureInfo.InvariantCulture)}{Separator}{itemId}{Separator}{count}"
			: $"{itemId}{Separator}{count}";
	}

	/// <summary>
	///     Reads the item, the pieces and the unit the pieces are handed to. An argument without the recipient field is
	///     read as a drop on the ground, which is what a client that predates the field sends.
	/// </summary>
	/// <param name="argument">The command argument as the client composed it; may be null.</param>
	/// <param name="itemId">The item that leaves the inventory.</param>
	/// <param name="charges">How many pieces of it leave.</param>
	/// <param name="recipientEntityId">The unit the pieces are handed to, or zero for the ground.</param>
	public static void Parse(string? argument, out string itemId, out int charges, out int recipientEntityId)
	{
		itemId = argument ?? string.Empty;
		charges = 1;
		recipientEntityId = 0;
		if (itemId.Length == 0) return;

		// The item and the count never carry the mark, so an argument that opens with a unit is simply a different
		// argument: the three fields stay apart from the two an older client writes.
		if (itemId[0] == RecipientFlag)
		{
			int flagged = itemId.IndexOf(Separator);
			if (flagged > 0 && int.TryParse(itemId.AsSpan(1, flagged - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int recipient)) recipientEntityId = Math.Max(0, recipient);
			if (flagged >= 0) itemId = itemId.Substring(flagged + 1);
		}

		int separator = itemId.LastIndexOf(Separator);
		if (separator < 0) return;

		if (int.TryParse(itemId.AsSpan(separator + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)) charges = Math.Max(1, parsed);

		itemId = itemId.Substring(0, separator);
	}

	public static void Parse(string? argument, out string itemId, out int charges)
	{
		Parse(argument, out itemId, out charges, out _);
	}
}
