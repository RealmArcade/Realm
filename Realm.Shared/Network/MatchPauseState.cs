using MemoryPack;

namespace Realm.Shared.Network;

[MemoryPackable]
public partial struct MatchPauseState
{
	public bool Paused;

	public int RequestedByPlayer;

	public int ResumeCountdownSeconds;
}

[MemoryPackable]
public partial struct MatchPauseAllowance
{
	public const string RefusalCooldown = "cooldown";

	public const string RefusalExhausted = "exhausted";

	public int PausesRemaining;

	public int CooldownSecondsRemaining;

	public string Rejection;
}
