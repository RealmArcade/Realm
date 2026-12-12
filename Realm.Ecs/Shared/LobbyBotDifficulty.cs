namespace Realm.Ecs;

/// <summary>
///     How accurately a lobby's computer seat follows the trained bot profile it plays. The lobby's host picks one per
///     computer seat, and the authority turns it into the handicap that seat plays with.
/// </summary>
public enum LobbyBotDifficulty : byte
{
	/// <summary>A seat a person holds, which the lobby states no bot difficulty for.</summary>
	None = 0,

	/// <summary>The seat plays loosely, with most of its decisions thrown away for a random choice.</summary>
	Easy = 1,

	/// <summary>The seat plays with some of its decisions thrown away for a random choice.</summary>
	Medium = 2,

	/// <summary>The seat plays the trained profile exactly as it was trained.</summary>
	Hard = 3
}
