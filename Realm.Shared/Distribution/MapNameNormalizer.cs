using System.Text;

namespace Realm.Shared.Distribution;

public static class MapNameNormalizer
{
	public static bool IsValidMapName(string? mapName)
	{
		if (string.IsNullOrWhiteSpace(mapName)) return false;

		foreach (char character in mapName)
		{
			if (character < ' ' || character > '~') return false;
		}

		return true;
	}

	public static string FilterAsciiMapName(string? mapName)
	{
		if (string.IsNullOrEmpty(mapName)) return string.Empty;

		var builder = new StringBuilder(mapName.Length);
		foreach (char character in mapName)
		{
			if (character >= ' ' && character <= '~') builder.Append(character);
		}

		return builder.ToString();
	}

	public static string Normalize(string? mapName)
	{
		if (string.IsNullOrWhiteSpace(mapName)) return string.Empty;

		var builder = new StringBuilder(mapName.Length);
		foreach (char character in mapName)
		{
			char lowered = character >= 'A' && character <= 'Z' ? (char)(character + ('a' - 'A')) : character;
			char canonical = lowered switch
			{
				'0' => 'o',
				'1' => 'l',
				'i' => 'l',
				'2' => 'z',
				'5' => 's',
				_ => lowered
			};

			if ((canonical >= 'a' && canonical <= 'z') || (canonical >= '0' && canonical <= '9'))
			{
				builder.Append(canonical);
			}
		}

		return builder.ToString().Replace("rn", "m");
	}
}
