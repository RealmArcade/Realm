namespace Realm.Ecs.Components.Core;

/// <summary>How an editor reflects what it pastes, so a brush or a layout can be mirrored into place.</summary>
public enum PasteReflection
{
	/// <summary>Paste the copy as it was copied.</summary>
	None,

	/// <summary>Reflect the pasted copy across the vertical axis, which swaps left and right.</summary>
	Horizontal,

	/// <summary>Reflect the pasted copy across the horizontal axis, which swaps near and far.</summary>
	Vertical
}