using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Client.Services;
using Realm.Client.UI;
using Realm.Ecs.Components.Core;
using Realm.Shared.Maps;
using Realm.Shared.Services;

namespace Realm.Client.Testing;

public partial class MultiplayerSimulationHarness : Node
{
	private async Task<int> RunScreenshotAsync()
	{
		var report = new StringBuilder();
		bool passed = true;

		void Check(string name, bool condition, string detail = "")
		{
			if (!condition) passed = false;
			string line = $"{(condition ? "PASS" : "FAIL")} {name}{(string.IsNullOrEmpty(detail) ? string.Empty : $": {detail}")}";
			report.AppendLine(line);
			GameLog.LogToConsole($"[SCREENSHOT] {line}");
		}

		void Note(string text)
		{
			report.AppendLine(text);
			GameLog.LogToConsole($"[SCREENSHOT] {text}");
		}

		string? mapDirectory = GameHost.ResolveMapDirectory(_mapFolder);
		Check("map resolved", !string.IsNullOrEmpty(mapDirectory), mapDirectory ?? _mapFolder);
		if (string.IsNullOrEmpty(mapDirectory)) return FinishScreenshot(report, passed, "not captured");
		Directory.CreateDirectory(_outputDirectory);

		if (!string.IsNullOrWhiteSpace(_importWorldShader))
		{
			ScreenShaderImportResult import = GameContext.MapScreenShaderImportService.ImportScreenShader(mapDirectory, _importWorldShader, ScreenShaderSlot.World);
			Check("world shader imported", import.Success, import.Success ? import.RelativePath : import.ErrorMessage);
		}

		if (!string.IsNullOrWhiteSpace(_importHudShader))
		{
			ScreenShaderImportResult import = GameContext.MapScreenShaderImportService.ImportScreenShader(mapDirectory, _importHudShader, ScreenShaderSlot.Hud);
			Check("hud shader imported", import.Success, import.Success ? import.RelativePath : import.ErrorMessage);
		}

		string metadataPath = Path.Combine(mapDirectory, "metadata.json");
		MapMetadata metadata = MapFileService.LoadMetadata(metadataPath);
		string worldShader = metadata.MapProperties?.WorldShader ?? string.Empty;
		string hudShader = metadata.MapProperties?.HudShader ?? string.Empty;
		Note($"map metadata WorldShader='{worldShader}' HudShader='{hudShader}'");
		Check("map has a world screen shader", !string.IsNullOrWhiteSpace(worldShader));
		Check("map has a hud screen shader", !string.IsNullOrWhiteSpace(hudShader));

		LobbyManager lobby = GameContext.Lobby ?? throw new InvalidOperationException("LobbyManager autoload is unavailable.");
		GameContext.SessionState.IsTestMode = true;
		lobby.IsSinglePlayer = true;
		lobby.IsHost = true;
		lobby.IsGameStarted = true;
		lobby.ActiveMapName = _mapFolder;

		ClientNetworkChannel channel = GetNodeOrNull<ClientNetworkChannel>("/root/RealmNetwork") ?? throw new InvalidOperationException("This build has no channel to an authority.");
		GameContext.ServerSession?.Dispose();
		var session = new ClientServerSession(channel);
		MatchRosterSeat[] roster =
		{
			new(1, 0, HostPlayerName, 1, "Team 1", false, Faction: "Vale"),
			new(2, 0, "Pixel Opponent", 2, "Team 2", true, Faction: "Sable")
		};
		var start = new ServerMatchStart(mapDirectory, "Pixel Art Screenshot", HarnessMatchSeed, Path.Combine(_outputDirectory, "listen_server"), _outputDirectory, LocalizationManager.GetCurrentLanguageCode(), Cheats: true, Roster: roster, AuthorityRecordDirectory: _outputDirectory);
		MatchStartResult started = await session.TryStartAsync(start, _port);
		Check("authority started", started.Started, started.Started ? $"port {session.Port}" : started.Failure);
		if (!started.Started) return FinishScreenshot(report, passed, "not captured");
		GameContext.AttachServerSession(session);
		_session = session;

		PackedScene scene = GD.Load<PackedScene>("res://GameHost.tscn");
		Node gameHost = scene.Instantiate();
		gameHost.Name = "Main";
		GetTree().Root.AddChild(gameHost);

		bool ready = await WaitUntilAsync(() =>
		{
			GameHost? host = GameContext.Host;
			return host != null && GameContext.World != null && host.AllUnits.Count > 0;
		}, 60f);
		Check("replicated world ready", ready);

		GameContext.UserInterface?.TransitionTo(GameScreen.InGameHUD);
		await ToSignal(GetTree().CreateTimer(2.0f), SceneTreeTimer.SignalName.Timeout);

		GameHost? currentHost = GameContext.Host;
		Check("game host present", currentHost != null);
		if (currentHost == null) return FinishScreenshot(report, passed, "not captured");

		if (_disableScreenShaders)
		{
			GameContext.ScreenShaderService.Clear();
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			Check("world screen shader layer removed", currentHost.GetNodeOrNull<CanvasLayer>(ScreenShaderService.WorldLayerName) == null);
			Check("hud screen shader layer removed", currentHost.GetNodeOrNull<CanvasLayer>(ScreenShaderService.HudLayerName) == null);
		}
		else
		{
			Check("world screen shader layer created", currentHost.GetNodeOrNull<CanvasLayer>(ScreenShaderService.WorldLayerName) != null);
			Check("hud screen shader layer created", currentHost.GetNodeOrNull<CanvasLayer>(ScreenShaderService.HudLayerName) != null);
		}
		Note($"applied shaders world='{GameContext.ScreenShaderService.AppliedWorldShaderPath}' hud='{GameContext.ScreenShaderService.AppliedHudShaderPath}'");

		if (GameContext.InputService.TryGetCameraState(out CameraState cameraState))
		{
			cameraState.EnableEdgePanning = false;
			GameContext.World.Set(GameContext.Simulation.WorldEntity, cameraState);
		}

		Unit3D? focusUnit = null;
		foreach (Unit3D unit in currentHost.AllUnits)
		{
			if (!GodotObject.IsInstanceValid(unit)) continue;
			if (unit.Player != 1 || unit.IsBuilding) continue;
			focusUnit = unit;
			break;
		}

		CameraControl? camera = currentHost.MainCamera ?? currentHost.GetViewport().GetCamera3D() as CameraControl;
		if (focusUnit != null && camera != null)
		{
			camera.FocusOnPosition(focusUnit.GlobalPosition);
			Note($"camera focused on {focusUnit.TemplateID} at {focusUnit.GlobalPosition}");
		}
		else
		{
			Note("no player 1 unit to focus on; using the default camera");
		}

		await ToSignal(GetTree().CreateTimer(_shotDelaySeconds), SceneTreeTimer.SignalName.Timeout);

		if (DisplayServer.GetName() == "headless")
		{
			Check("screenshot captured", false, "headless display has no viewport texture");
			return FinishScreenshot(report, passed, "not captured");
		}

		Image image = GetViewport().GetTexture().GetImage();
		string screenshotPath = Path.Combine(_outputDirectory, _shotFileName);
		Error saveError = image.SavePng(screenshotPath);
		Check("screenshot captured", saveError == Error.Ok && File.Exists(screenshotPath), $"{screenshotPath} size={image.GetWidth()}x{image.GetHeight()} error={saveError}");
		Note($"screenshot={screenshotPath} size={image.GetWidth()}x{image.GetHeight()}");
		return FinishScreenshot(report, passed, screenshotPath);
	}

	private int FinishScreenshot(StringBuilder report, bool passed, string screenshotPath)
	{
		report.AppendLine($"screenshot={screenshotPath}");
		report.AppendLine($"result={(passed ? "PASS" : "FAIL")}");
		string reportPath = Path.Combine(_outputDirectory, "screenshot_report.txt");
		File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(false));
		GameLog.LogToConsole($"[SCREENSHOT] result={(passed ? "PASS" : "FAIL")} report={reportPath}");
		return passed ? 0 : 1;
	}
}
