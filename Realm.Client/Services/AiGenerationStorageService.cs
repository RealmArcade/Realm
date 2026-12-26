using System;
using System.IO;
using Realm.Shared.Generation;

namespace Realm.Client.Services;

public record AiGenerationStorageInfo(bool Exists, long TotalSizeBytes, DateTime LastModified);

public record AiGenerationStorageDeleteResult(bool Success, string? Error);

public static class AiGenerationStorageService
{
	public static string StorageDirectory => ModelStore.ApplicationDataDirectory;

	public static AiGenerationStorageInfo InspectStorage()
	{
		string storageDirectory = StorageDirectory;
		if (!Directory.Exists(storageDirectory))
		{
			return new AiGenerationStorageInfo(false, 0, DateTime.MinValue);
		}

		long totalSizeBytes = 0;
		DateTime lastModified = DateTime.MinValue;
		try
		{
			lastModified = Directory.GetLastWriteTime(storageDirectory);
			var directoryInfo = new DirectoryInfo(storageDirectory);
			foreach (FileInfo file in directoryInfo.EnumerateFiles("*", SearchOption.AllDirectories))
			{
				totalSizeBytes += file.Length;
			}
		}
		catch
		{
		}
		return new AiGenerationStorageInfo(true, totalSizeBytes, lastModified);
	}

	public static AiGenerationStorageDeleteResult DeleteStorage()
	{
		string storageDirectory = StorageDirectory;
		if (string.IsNullOrWhiteSpace(storageDirectory) || !Path.IsPathRooted(storageDirectory))
		{
			return new AiGenerationStorageDeleteResult(false, "The AI generation storage path is invalid.");
		}

		if (!Directory.Exists(storageDirectory))
		{
			return new AiGenerationStorageDeleteResult(true, null);
		}

		try
		{
			Directory.Delete(storageDirectory, recursive: true);
			return new AiGenerationStorageDeleteResult(true, null);
		}
		catch (Exception exception)
		{
			return new AiGenerationStorageDeleteResult(false, exception.Message);
		}
	}
}
