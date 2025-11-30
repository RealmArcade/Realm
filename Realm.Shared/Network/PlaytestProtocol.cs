using MemoryPack;

namespace Realm.Shared.Network;

[MemoryPackable]
public partial struct PlaytestVoteMessage
{
	public int Vote;
}

[MemoryPackable]
public partial struct PlaytestVoteAnswerMessage
{
	public bool Accepted;

	public string Code;

	public string Failure;
}

[MemoryPackable]
public partial struct PlaytestVoteRecordMessage
{
	public string MapKey;

	public string MapTitle;

	public string MapVersion;

	public int Vote;

	public string Code;
}
