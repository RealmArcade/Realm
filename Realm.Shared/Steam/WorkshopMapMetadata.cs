using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Realm.Shared.Steam;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
public class WorkshopMapMetadata
{
	private static readonly JsonSerializerOptions SerializerOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		WriteIndented = false,
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
	};

	public string MapName { get; set; } = string.Empty;

	public string Version { get; set; } = string.Empty;

	public string GameBuildNumber { get; set; } = string.Empty;

	public string ContentHash { get; set; } = string.Empty;

	public ulong AuthorSteamId { get; set; }

	public ulong[] Dependencies { get; set; } = Array.Empty<ulong>();

	public bool IsAssetPack { get; set; }

	public string ToJson()
	{
		return JsonSerializer.Serialize(this, SerializerOptions);
	}

	public static WorkshopMapMetadata FromJson(string? json)
	{
		if (string.IsNullOrWhiteSpace(json)) return new WorkshopMapMetadata();

		try
		{
			return JsonSerializer.Deserialize<WorkshopMapMetadata>(json, SerializerOptions) ?? new WorkshopMapMetadata();
		}
		catch (JsonException)
		{
			return new WorkshopMapMetadata();
		}
	}
}
