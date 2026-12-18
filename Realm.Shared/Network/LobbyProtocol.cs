using System.Globalization;
using System.Text;
using MemoryPack;
using Realm.Ecs;

namespace Realm.Shared.Network;

public enum LobbyCommandKind : byte
{
	SetReady = 1,

	UpdateSeat = 2,

	AddComputer = 3,

	Kick = 4,

	StartCountdown = 5,

	CancelCountdown = 6,

	SetSpectatorDelay = 7,

	ReportMapReady = 8,

	Chat = 9,

	Leave = 10,

	ReportHostStability = 11,

	RequestChatHistory = 13,

	ReportLoadReady = 14,

	ReportMapProgress = 15,

	SetComputerDifficulty = 16,

	SetLobbySetting = 17,

	SetTeamsTogether = 18,

	SetSlotOpen = 19,

	SetShroudMode = 20,


	PresentJoinCode = 23,

	SetJoinCode = 24,

	SetPlaytestVoteRequest = 25
}

public static class LobbyBotDifficultyRules
{
	public const LobbyBotDifficulty Default = LobbyBotDifficulty.Hard;

	public const float EasyMistakeChance = 0.25f;
	public const float MediumMistakeChance = 0.10f;
	public const float HardMistakeChance = 0.0f;

	public static LobbyBotDifficulty Clamp(int value)
	{
		if (value <= (int)LobbyBotDifficulty.Easy) return LobbyBotDifficulty.Easy;
		if (value >= (int)LobbyBotDifficulty.Hard) return LobbyBotDifficulty.Hard;
		return (LobbyBotDifficulty)value;
	}

	public static float MistakeChance(LobbyBotDifficulty difficulty)
	{
		return difficulty switch
		{
			LobbyBotDifficulty.Easy => EasyMistakeChance,
			LobbyBotDifficulty.Medium => MediumMistakeChance,
			_ => HardMistakeChance
		};
	}
}

public enum MapTransferRequestKind : byte
{
	Manifest = 1,
	Chunk = 2,

	Held = 3
}

public enum MapTransferReplyKind : byte
{
	Manifest = 1,
	Chunk = 2,
	Refused = 3,

	Held = 4
}

[MemoryPackable]
public partial struct LobbySeat
{
	public int PeerId;

	public int Slot;

	public string Name;
	public string Faction;

	public string TeamName;

	public int Team;

	public uint ColorRgba;

	public bool IsHost;

	public bool IsComputer;

	public bool IsReady;

	public bool IsMapReady;

	public bool IsLoadReady;

	public bool IsDisconnected;

	public int LatencyMilliseconds;

	public int JitterMilliseconds;

	public float PacketLossPercent;

	public int MapDownloadPercent;

	public int Difficulty;

	public ulong SteamId;
}

[MemoryPackable]
public partial struct LobbyStateMessage
{
	public LobbySeat[] Seats;
	public string MapName;
	public string MapVersion;

	public int SlotCount;

	public bool[] OpenSlots;

	public string[] Factions;
	public int TeamCount;
	public bool SpectatorDelay;
	public string HostStability;
	public bool CountdownActive;
	public int CountdownRemainingSeconds;

	public LobbyMatchSettingMessage[] Settings;

	public long Revision;

	public bool TeamsTogether;

	public int ShroudMode;

	public bool JoinCodeRequired;

	public bool PlaytestVoteRequested;

	public uint[] ColorOverlays;

	public uint[] MinimapPlayerColors;

	public uint[] MinimapTeamColors;

	public int[] ProxyOwners;
}

[MemoryPackable]
public partial struct LobbyMatchSettingMessage
{
	public int SettingId;

	public string Label;

	public string Tooltip;

	public int Control;

	public int Value;

	public int Minimum;

	public int Maximum;

	public string[] Options;
}

[MemoryPackable]
public partial struct LobbyCommand
{
	public LobbyCommandKind Kind;

	public int TargetPeerId;

	public string Name;
	public string Faction;
	public string TeamName;
	public uint ColorRgba;
	public string Text;
	public bool Flag;

	public bool AcknowledgeStartWarning;

	public int Progress;

	public int SettingId;

	public int SettingValue;

	public int Slot;
}

[MemoryPackable]
public partial struct LobbyJoinCodeAnswerMessage
{
	public bool Accepted;
}

[MemoryPackable]
public partial struct LobbyChatMessage
{
	public int SenderPeerId;

	public ulong SenderSteamId;

	public string SenderName;
	public string Message;
	public long TimestampUtcTicks;
}

[MemoryPackable]
public partial struct LobbyMatchStartedMessage
{
	public string MapName;
	public int Seed;
}

[MemoryPackable]
public partial struct LobbyKickedMessage
{
	public string Reason;
}

[MemoryPackable]
public partial struct LobbyStartWarningMessage
{
	public string Message;
}

[MemoryPackable]
public partial struct MapTransferRequest
{
	public MapTransferRequestKind Kind;
	public string TransferId;
	public string MapName;

	public int ChunkIndex;

	public int PacketIndex;

	public string[] HeldHashes;

	public int PacketWindow;
}

[MemoryPackable]
public partial struct MapTransferReply
{
	public MapTransferReplyKind Kind;
	public string TransferId;
	public string MapName;

	public byte[] ManifestBytes;
	public byte[] ManifestSignatureBytes;

	public string Refusal;

	public int ChunkIndex;

	public int TotalChunks;

	public int PacketIndex;

	public int PacketCount;

	public long TotalBytes;

	public byte[] Bundle;
}

public static class LobbyLimits
{
	public const int MaximumPlayerNameLength = LobbyPlayerNameRules.MaximumUtf8Bytes;
	public const int MaximumFactionLength = 48;
	public const int MaximumTeamNameLength = 48;
	public const int MaximumChatMessageLength = 400;

	public const int MaximumStartWarningLength = 300;

	public const int MaximumJoinCodeLength = 32;

	public const int MaximumSeats = Realm.Ecs.EcsSharedMemory.MAX_PLAYERS - 1;

	public const int CountdownSeconds = 5;

	public const int DefaultTeamCount = MaximumSeats;

	public const string SpectatorTeamName = "Spectator";

	public const string RandomFactionName = "@random";

	public static bool IsRandomFaction(string? factionName) => string.Equals(factionName, RandomFactionName, StringComparison.Ordinal);

	public const int MaximumMapBundleBytes = MaximumPiecesPerRequest * MapTransferPackets.PieceBytes;

	public const int MaximumMapTransferFrameBytes = 512 * 1024;

	public const int MaximumHeldHashesPerAnnouncement = 512;

	public const int MaximumPiecesPerRequest = 8;

	public const int MaximumMapTransferBytesInFlight = MaximumPiecesPerRequest * MapTransferPackets.PieceBytes;

	public const int ConnectionSendRateMinimumBytesPerSecond = 256 * 1024;

	public const int ConnectionSendRateMaximumBytesPerSecond = 8 * 1024 * 1024;

	public const int ConnectionReceiveBufferBytes = MaximumMapTransferBytesInFlight + MapTransferPackets.PieceBytes;

	public const string KickedRejection = "server_rejected_kicked";

	public static string Sanitize(string? value, int maximumLength)
	{
		if (string.IsNullOrEmpty(value)) return string.Empty;

		var builder = new System.Text.StringBuilder(value.Length);
		foreach (Rune rune in value.EnumerateRunes())
		{
			UnicodeCategory category = Rune.GetUnicodeCategory(rune);
			if (category is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate) continue;
			builder.Append(rune.ToString());
		}

		return LobbyPlayerNameRules.TruncateAtGraphemeBoundary(builder.ToString().Trim(), maximumLength);
	}

	public static string SanitizeDisplayName(string? value)
	{
		return LobbyPlayerNameRules.AdmitForLobby(value, MaximumPlayerNameLength);
	}

	public static bool IsAcceptableTeamName(string? teamName)
	{
		if (string.IsNullOrWhiteSpace(teamName)) return false;
		if (string.Equals(teamName, SpectatorTeamName, StringComparison.Ordinal)) return true;
		if (!teamName.StartsWith("Team ", StringComparison.Ordinal)) return false;
		return int.TryParse(teamName.AsSpan(5), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int team) && team > 0 && team <= MaximumSeats;
	}
}
