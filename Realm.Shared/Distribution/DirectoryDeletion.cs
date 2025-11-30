using System;
using System.IO;

namespace Realm.Shared.Distribution;

public static class DirectoryDeletion
{
	public static bool TryDelete(string directoryPath, out string errorMessage)
	{
		errorMessage = string.Empty;
		if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath)) return true;

		if (TryDeleteOnce(directoryPath, out errorMessage)) return true;

		ClearReadOnlyAttributes(directoryPath);
		if (TryDeleteOnce(directoryPath, out errorMessage)) return true;

		return false;
	}

	private static bool TryDeleteOnce(string directoryPath, out string errorMessage)
	{
		errorMessage = string.Empty;

		try
		{
			Directory.Delete(directoryPath, true);
			return true;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			errorMessage = exception.Message;
			return false;
		}
	}

	private static void ClearReadOnlyAttributes(string directoryPath)
	{
		try
		{
			foreach (string filePath in Directory.EnumerateFiles(directoryPath, "*", SearchOption.AllDirectories))
			{
				FileAttributes attributes = File.GetAttributes(filePath);
				if ((attributes & FileAttributes.ReadOnly) == 0) continue;

				File.SetAttributes(filePath, attributes & ~FileAttributes.ReadOnly);
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
		}
	}
}
