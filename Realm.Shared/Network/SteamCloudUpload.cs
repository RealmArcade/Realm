using System;
using System.Collections.Generic;
using MemoryPack;

namespace Realm.Shared.Network;

[MemoryPackable]
public partial struct SteamCloudUpload
{
	public int RequestId;

	public bool CloudAvailable;

	public SteamCloudUploadFile[] Files;
}

[MemoryPackable]
public partial struct SteamCloudUploadFile
{
	public string Name;
	public string Content;
}

public static class SteamCloudLimits
{
	public const int MaximumFileNameCharacters = 64;

	public const int MaximumFileContentCharacters = 32768;

	public const int MaximumFilesPerPlayer = 64;

	public const int MaximumUploadCharacters = 131072;

	private static readonly char[] InvalidNameCharacters = ['/', '\\', ':', '*', '?', '"', '<', '>', '|', '\0'];

	public static bool IsAcceptableFileName(string? fileName)
	{
		if (string.IsNullOrWhiteSpace(fileName)) return false;
		if (fileName.Length > MaximumFileNameCharacters) return false;
		if (fileName.IndexOfAny(InvalidNameCharacters) >= 0) return false;
		if (fileName.Contains("..", StringComparison.Ordinal)) return false;

		return fileName.Trim().Length == fileName.Length;
	}

	public static bool IsAcceptableContent(string? content)
	{
		return content != null && content.Length <= MaximumFileContentCharacters;
	}

	public static int MeasureUpload(IReadOnlyList<SteamCloudUploadFile>? files)
	{
		if (files == null) return 0;

		int total = 0;
		for (int index = 0; index < files.Count; index++)
		{
			string? content = files[index].Content;
			if (content != null) total += content.Length;
		}

		return total;
	}

	public static bool IsAcceptableUpload(IReadOnlyList<SteamCloudUploadFile>? files)
	{
		if (files == null) return true;
		if (files.Count > MaximumFilesPerPlayer) return false;

		return MeasureUpload(files) <= MaximumUploadCharacters;
	}
}
