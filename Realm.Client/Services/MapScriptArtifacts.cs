using System;
using System.IO;
using System.Text;
using Realm.Shared.Services;

namespace Realm.Client.Services;

public static class MapScriptArtifacts
{
	private static readonly byte[] DebugInformationSectionNameBytes = Encoding.ASCII.GetBytes(".debug_info");

	public static string? FindCompiledScript(string workspace, bool isDebug = false)
	{
		return FindCompiledScriptInBin(Path.Combine(workspace, "bin"), isDebug);
	}

	public static string? FindCompiledScriptInBin(string binDirectory, bool isDebug = false)
	{
		string scriptDirectory = Path.Combine(binDirectory, MapFileService.ScriptOutputDirectoryName);
		if (!Directory.Exists(scriptDirectory)) return null;

		foreach (string candidate in Directory.GetFiles(scriptDirectory, "*.wasm", SearchOption.TopDirectoryOnly))
		{
			if (MapFileService.IsDebugScriptFileName(Path.GetFileName(candidate)) != isDebug) continue;

			return candidate;
		}

		return null;
	}

	public static bool ContainsDebugInformation(string wasmPath)
	{
		if (string.IsNullOrEmpty(wasmPath) || !File.Exists(wasmPath)) return false;

		try
		{
			byte[] artifactBytes = File.ReadAllBytes(wasmPath);
			return artifactBytes.AsSpan().IndexOf(DebugInformationSectionNameBytes) >= 0;
		}
		catch (IOException)
		{
			return false;
		}
	}

	public static void EnsureSingleScriptOutput(string workspace)
	{
		string binDirectory = Path.Combine(workspace, "bin");
		if (!Directory.Exists(binDirectory)) return;

		string scriptDirectory = MapFileService.ResolveScriptOutputDirectory(workspace);

		try
		{
			string? relocated = FindNewestLegacyScript(binDirectory);
			if (relocated != null)
			{
				string publishedName = MapFileService.ScriptFileNameForFlavor(Path.GetFileName(relocated), ContainsDebugInformation(relocated));
				string destination = Path.Combine(scriptDirectory, publishedName);
				if (!File.Exists(destination))
				{
					Directory.CreateDirectory(scriptDirectory);
					File.Copy(relocated, destination, true);
					GameLog.LogToConsole($"[MapScriptArtifacts] Moved the compiled script '{relocated}' into '{destination}'.");
				}
			}

			foreach (string legacyConfigurationFolder in Directory.GetDirectories(binDirectory, "*", SearchOption.TopDirectoryOnly))
			{
				if (string.Equals(Path.GetFileName(legacyConfigurationFolder), MapFileService.ScriptOutputDirectoryName, StringComparison.OrdinalIgnoreCase)) continue;
				if (!IsBuildConfigurationFolder(Path.GetFileName(legacyConfigurationFolder))) continue;

				Directory.Delete(legacyConfigurationFolder, true);
			}

			RepairArtifactNames(scriptDirectory);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[MapScriptArtifacts] Could not single out the script output folder of '{workspace}': {exception.Message}");
		}
	}

	private static void RepairArtifactNames(string scriptDirectory)
	{
		if (!Directory.Exists(scriptDirectory)) return;

		foreach (string artifact in Directory.GetFiles(scriptDirectory, "*.wasm", SearchOption.TopDirectoryOnly))
		{
			string fileName = Path.GetFileName(artifact);
			if (MapFileService.IsDebugScriptFileName(fileName) || !ContainsDebugInformation(artifact)) continue;

			string debugName = MapFileService.ScriptFileNameForFlavor(fileName, true);
			try
			{
				File.Move(artifact, Path.Combine(scriptDirectory, debugName), true);
				GameLog.LogToConsole($"[MapScriptArtifacts] Renamed '{fileName}' to '{debugName}', because the script it holds was built with debug information in it.");
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				GameLog.LogError($"[MapScriptArtifacts] Could not rename the playtest build '{artifact}', so a match may run it as the optimized one: {exception.Message}");
			}
		}

		string retiredMarker = Path.Combine(scriptDirectory, MapFileService.RetiredBuildFlavorFileName);
		if (!File.Exists(retiredMarker)) return;

		try
		{
			File.Delete(retiredMarker);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			GameLog.LogError($"[MapScriptArtifacts] Could not remove the retired build marker '{retiredMarker}': {exception.Message}");
		}
	}

	private static string? FindNewestLegacyScript(string binDirectory)
	{
		string? newest = null;

		foreach (string configurationFolder in Directory.GetDirectories(binDirectory, "*", SearchOption.TopDirectoryOnly))
		{
			if (!IsBuildConfigurationFolder(Path.GetFileName(configurationFolder))) continue;

			foreach (string candidate in Directory.GetFiles(configurationFolder, "*.wasm", SearchOption.AllDirectories))
			{
				string normalized = candidate.Replace('\\', '/');
				if (!normalized.Contains("/publish/", StringComparison.OrdinalIgnoreCase)) continue;

				if (newest == null || File.GetLastWriteTimeUtc(candidate) > File.GetLastWriteTimeUtc(newest)) newest = candidate;
			}
		}

		return newest;
	}

	private static bool IsBuildConfigurationFolder(string directoryName)
	{
		return string.Equals(directoryName, MapFileService.DebugBuildFlavor, StringComparison.OrdinalIgnoreCase) ||
		       string.Equals(directoryName, MapFileService.ReleaseBuildFlavor, StringComparison.OrdinalIgnoreCase);
	}
}
