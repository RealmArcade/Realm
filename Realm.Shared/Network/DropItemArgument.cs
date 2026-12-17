using System;
using System.Globalization;

namespace Realm.Shared.Network;

public static class DropItemArgument
{
	private const char Separator = '|';

	private const char RecipientFlag = '>';

	public static string Compose(string itemId, int charges, int recipientEntityId = 0)
	{
		string count = Math.Max(1, charges).ToString(CultureInfo.InvariantCulture);
		return recipientEntityId > 0
			? $"{RecipientFlag}{recipientEntityId.ToString(CultureInfo.InvariantCulture)}{Separator}{itemId}{Separator}{count}"
			: $"{itemId}{Separator}{count}";
	}

	public static void Parse(string? argument, out string itemId, out int charges, out int recipientEntityId)
	{
		itemId = argument ?? string.Empty;
		charges = 1;
		recipientEntityId = 0;
		if (itemId.Length == 0) return;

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
