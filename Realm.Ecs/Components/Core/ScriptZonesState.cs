using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Holds the spatial trigger zones a map registered, as positions into one immutable content id payload.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct ScriptZonesState
{
	/// <summary>The content id handle of the interned zone list, or 0 when the map registered none.</summary>
	public int Handle;
	/// <summary>How many zones the list holds.</summary>
	public int Count;

	/// <summary>Interns the zones a map starts with.</summary>
	/// <param name="zones">The starting zones, or null to start empty.</param>
	public ScriptZonesState(IReadOnlyList<ZoneBounds>? zones)
	{
		this = default;
		if (zones == null || zones.Count == 0) return;

		var buffer = new ZoneBounds[zones.Count];
		for (int index = 0; index < zones.Count; index++)
		{
			buffer[index] = zones[index];
		}

		Apply(buffer);
	}

	/// <summary>Adds a zone to the end of the list, reinterning the payload because it is immutable.</summary>
	/// <param name="zone">The zone to add.</param>
	public void Add(in ZoneBounds zone)
	{
		ReadOnlySpan<ZoneBounds> existing = GetZones();
		var buffer = new ZoneBounds[existing.Length + 1];
		existing.CopyTo(buffer);
		buffer[existing.Length] = zone;

		Apply(buffer);
	}

	/// <summary>Reads the zone at an index, or default bounds when the index is out of range.</summary>
	/// <param name="zoneIndex">The zone to read.</param>
	/// <returns>The bounds of that zone.</returns>
	public ZoneBounds GetZone(int zoneIndex)
	{
		if (zoneIndex < 0) return default;

		ReadOnlySpan<ZoneBounds> zones = GetZones();
		return zoneIndex < zones.Length ? zones[zoneIndex] : default;
	}

	/// <summary>The zones this state holds, read straight from the interned payload.</summary>
	/// <returns>The zones, or an empty span when the state holds none.</returns>
	public ReadOnlySpan<ZoneBounds> GetZones()
	{
		return GetZones(Handle);
	}

	/// <summary>Reads the zones behind a content id handle, so a copy of the state resolves the same list.</summary>
	/// <param name="handle">The content id handle of a zone list.</param>
	/// <returns>The zones, or an empty span when the handle holds anything else.</returns>
	public static ReadOnlySpan<ZoneBounds> GetZones(int handle)
	{
		if (handle == 0) return ReadOnlySpan<ZoneBounds>.Empty;
		if (!ContentIdStore.TryGetPayload(handle, out byte kind, out ReadOnlySpan<byte> payload)) return ReadOnlySpan<ZoneBounds>.Empty;
		if (kind != ContentIdStore.ZoneListKind) return ReadOnlySpan<ZoneBounds>.Empty;

		return MemoryMarshal.Cast<byte, ZoneBounds>(payload);
	}

	/// <summary>Drops every zone the map registered.</summary>
	public void Clear()
	{
		Handle = 0;
		Count = 0;
	}

	private void Apply(ReadOnlySpan<ZoneBounds> zones)
	{
		Handle = ContentIdStore.GetOrAddBytes(ContentIdStore.ZoneListKind, MemoryMarshal.AsBytes(zones));
		Count = Handle == 0 ? 0 : zones.Length;
	}
}
