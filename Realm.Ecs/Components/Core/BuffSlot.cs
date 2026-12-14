using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Describes one timed status effect: which effect is active, how long it has left and how long it originally lasts.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct BuffSlot
{
	/// <summary>Which effect is active, by string identifier.</summary>
	public int StatusStringId;

	/// <summary>Seconds the effect has left to run.</summary>
	public float Remaining;

	/// <summary>Seconds the effect lasts in total, which the client needs to draw how far it has run.</summary>
	public float Duration;
}
