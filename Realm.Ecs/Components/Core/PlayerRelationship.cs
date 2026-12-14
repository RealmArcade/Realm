using System;

namespace Realm.Ecs.Components.Core;

/// <summary>The relations one player holds toward another, as flags so a query can ask for either side of a fight.</summary>
[Flags]
public enum PlayerRelationship : byte
{
	/// <summary>The players are not at war and not allied, so neither attacks the other on sight.</summary>
	Neutral = 0,

	/// <summary>The player is on the other player's side, which shares vision and refuses attacks between them.</summary>
	Ally = 1 << 0,

	/// <summary>The player is an opponent, whose units may be attacked and taken as targets.</summary>
	Enemy = 1 << 1
}
