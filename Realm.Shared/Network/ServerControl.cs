using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Realm.Shared.Network;

public static class ServerControlProtocol
{
	public const string CommandLinePrefix = "REALM_CONTROL ";

	public const string ReplyLinePrefix = "REALM_CONTROL_REPLY ";

	public const string ResidentReadyLine = "REALM_RESIDENT_AUTHORITY_READY";

	public const string LogFlag = "--log";

	public const string DataFlag = "--data";

	public const string ParentProcessIdFlag = "--parent-pid";

	public const string SteamAppIdFlag = "--steam-app-id";

	public const string Usage = $"{LogFlag} <log file> [{DataFlag} <folder a map's saved data belongs in>] [{ParentProcessIdFlag} <process id of the screen that started the authority>] [{SteamAppIdFlag} <Steam application the screen is running as>]";

	public static readonly JsonSerializerOptions Format = new()
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		Converters = { new JsonStringEnumConverter() }
	};
}

public enum ServerControlKind
{
	StartMatch,

	Pause,

	Report
}

public enum ServerAuthorityState
{
	Idle,
	Running,
	Paused
}

public record ServerControlCommand
{
	public int RequestId { get; init; }

	public ServerControlKind Kind { get; init; } = ServerControlKind.Report;

	public string MapFolderPath { get; init; } = string.Empty;

	public int Port { get; init; }

	public int Seed { get; init; }

	public string Token { get; init; } = string.Empty;

	public bool Cheats { get; init; }

	public bool WasmDebug { get; init; }

	public string MapWorkspacePath { get; init; } = string.Empty;

	public string MapScriptPath { get; init; } = string.Empty;

	public string RosterPath { get; init; } = string.Empty;

	public string AuthorityRecordFolderPath { get; init; } = string.Empty;

	public bool Lobby { get; init; }

	public bool LoopbackOnly { get; init; }

	public string AdminToken { get; init; } = string.Empty;

	public string MapName { get; init; } = string.Empty;

	public int MaxPlayers { get; init; }

	public ulong SteamLobbyId { get; init; }

	public string JoinCode { get; init; } = string.Empty;

	public string ToLine() => ServerControlProtocol.CommandLinePrefix + JsonSerializer.Serialize(this, ServerControlProtocol.Format);

	public static bool TryParseLine(string? line, out ServerControlCommand? command)
	{
		command = null;
		if (line == null || !line.StartsWith(ServerControlProtocol.CommandLinePrefix, StringComparison.Ordinal)) return false;

		string payload = line[ServerControlProtocol.CommandLinePrefix.Length..];
		command = JsonSerializer.Deserialize<ServerControlCommand>(payload, ServerControlProtocol.Format);
		return command != null;
	}
}

public record ServerControlReply
{
	public int RequestId { get; init; }

	public bool Accepted { get; init; }

	public ServerAuthorityState State { get; init; }

	public string Failure { get; init; } = string.Empty;

	public int Port { get; init; }

	public string MapHash { get; init; } = string.Empty;

	public string WireTableHash { get; init; } = string.Empty;

	public string ToLine() => ServerControlProtocol.ReplyLinePrefix + JsonSerializer.Serialize(this, ServerControlProtocol.Format);

	public static bool TryParseLine(string? line, out ServerControlReply? reply)
	{
		reply = null;
		if (line == null || !line.StartsWith(ServerControlProtocol.ReplyLinePrefix, StringComparison.Ordinal)) return false;

		string payload = line[ServerControlProtocol.ReplyLinePrefix.Length..];
		reply = JsonSerializer.Deserialize<ServerControlReply>(payload, ServerControlProtocol.Format);
		return reply != null;
	}
}
