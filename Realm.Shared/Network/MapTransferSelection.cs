using System;
using System.Collections.Generic;

namespace Realm.Shared.Network;

public static class MapTransferSelection
{
	public static List<string> Held(IEnumerable<string> assetKeys, IEnumerable<string> missingAssetKeys)
	{
		var missing = new HashSet<string>(missingAssetKeys ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
		var held = new List<string>();
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		if (assetKeys == null) return held;

		foreach (string assetKey in assetKeys)
		{
			if (string.IsNullOrEmpty(assetKey)) continue;
			if (missing.Contains(assetKey)) continue;
			if (!seen.Add(assetKey)) continue;

			held.Add(assetKey);
		}

		return held;
	}
}
