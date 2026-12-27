using System;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Services;
using Realm.Client.Services.Collaboration;

namespace Realm.Client.UI;

public partial class MapEditorHUD
{
	private bool _isLaunchingPreviousVersion;

	private void EnsureInitialLastGoodScript(string workspace, bool isDebug)
	{
		string lastGoodPath = CollaborationPaths.LastGoodScriptPath(workspace, isDebug);
		if (File.Exists(lastGoodPath)) return;
		string? existingWasm = FindExistingWasmFile(workspace, isDebug);
		if (string.IsNullOrEmpty(existingWasm) || !File.Exists(existingWasm)) return;
		CopyScriptToLastGood(existingWasm, lastGoodPath);
	}

	private void StoreLastGoodScript(string workspace, bool isDebug)
	{
		string? compiledWasm = FindExistingWasmFile(workspace, isDebug);
		if (string.IsNullOrEmpty(compiledWasm) || !File.Exists(compiledWasm)) return;
		string lastGoodPath = CollaborationPaths.LastGoodScriptPath(workspace, isDebug);
		CopyScriptToLastGood(compiledWasm, lastGoodPath);
	}

	private static void CopyScriptToLastGood(string sourcePath, string lastGoodPath)
	{
		try
		{
			string? directory = Path.GetDirectoryName(lastGoodPath);
			if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
			string temporaryPath = lastGoodPath + ".tmp-" + Guid.NewGuid().ToString("N");
			try
			{
				File.Copy(sourcePath, temporaryPath, true);
				File.Move(temporaryPath, lastGoodPath, true);
			}
			finally
			{
				try
				{
					if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
				}
				catch (IOException)
				{
				}
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			GameLog.LogError($"[MapEditorHUD] The last successfully compiled map script could not be preserved: {exception.Message}");
		}
	}

	private bool HasLastGoodScript(string workspace, bool isDebug)
	{
		if (string.IsNullOrEmpty(workspace)) return false;
		return File.Exists(CollaborationPaths.LastGoodScriptPath(workspace, isDebug));
	}

	private void UpdateRunOldVersionAvailability(string workspace)
	{
		if (!GameContext.HasWasmConsole) return;
		bool available = HasLastGoodScript(workspace, isDebug: true);
		GameContext.WasmConsole.SetRunOldVersionAvailable(available);
	}

	public async Task RunPreviousVersionTestAsync()
	{
		if (_isLaunchingPreviousVersion || GameContext.Host == null) return;
		string workspace = GameContext.EditorService._editingDirectory;
		if (string.IsNullOrEmpty(workspace)) return;
		string oldScriptPath = CollaborationPaths.LastGoodScriptPath(workspace, isDebug: true);
		if (!File.Exists(oldScriptPath))
		{
			SetWasmConsoleStatus("No old compiled script is available", new Color(1.0f, 0.3f, 0.3f));
			AppendWasmConsoleLog("[WARN] No previously compiled script has been preserved for this map yet. Run a successful test compile first.");
			UpdateRunOldVersionAvailability(workspace);
			return;
		}

		_isLaunchingPreviousVersion = true;
		try
		{
			SetWasmConsoleStatus("Launching the last successfully compiled script...", UIStyle.ColorCyanGlow);
			AppendWasmConsoleLog($"[WASM] Running the last successfully compiled script without recompiling: {oldScriptPath}");
			SaveEditorStateBeforeTest();
			GameContext.Host.SaveMapToFile(Path.Combine(workspace, "terrain.json"), performReload: false);
			GameContext.Host.EditorHasUnsavedChanges = false;
			InvalidateMetadataCache();
			CanonicalizeMetadataForOpen(workspace);
			if (!ApplyMapReferencesOnSave(workspace))
			{
				SetWasmConsoleStatus("Referenced maps could not be applied", new Color(1.0f, 0.3f, 0.3f));
				UpdateRunOldVersionAvailability(workspace);
				return;
			}

			if (OperatingSystem.IsWindows())
			{
				await GameContext.VSCode.SaveAllOpenFilesAsync();
			}

			await LaunchTestModeEngine(oldScriptPath);
		}
		catch (Exception exception)
		{
			SetWasmConsoleStatus("Error launching the old version", new Color(1.0f, 0.3f, 0.3f));
			AppendWasmConsoleLog($"[RUNTIME EXCEPTION] {exception}");
			UpdateRunOldVersionAvailability(workspace);
		}
		finally
		{
			_isLaunchingPreviousVersion = false;
		}
	}
}
