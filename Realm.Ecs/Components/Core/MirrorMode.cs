namespace Realm.Ecs.Components.Core;

/// <summary>How a mirror operation reflects the copy it makes of a selection.</summary>
public enum MirrorMode
{
	/// <summary>Copy the selection as it is, without reflecting it.</summary>
	None,

	/// <summary>Reflect across the vertical axis, which swaps left and right.</summary>
	Horizontal,

	/// <summary>Reflect across the horizontal axis, which swaps near and far.</summary>
	Vertical,

	/// <summary>Reflect both ways, which puts the copy opposite the selection.</summary>
	Both,

	/// <summary>Turn the copy by half a turn instead of reflecting it, which also swaps its facing.</summary>
	Rotational
}