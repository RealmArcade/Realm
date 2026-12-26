using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Realm.Client.Network;
using Realm.Client.ReplaySystem;
using Realm.Shared;
using static Godot.Control;
using static Godot.CanvasItem;
using Realm.Client.Utils;
using Realm.Client.Services;
using Realm.MapGeneration;

namespace Realm.Client.UI;

[GlobalClass]
public partial class ReplayListPanel : Control
{
	public override void _EnterTree()
	{
		Realm.Client.Services.GameContext.EnsureServices();
	}

	private VBoxContainer _listContainer = null!;
	private Button _backBtn = null!;
	private Button _importBtn = null!;
	private Button _deleteAllBtn = null!;
	private Label _titleLabel = null!;
	private Label _noReplaysLabel = null!;

	public override void _Ready()
	{
		InitializeNodes();
		ConnectSignals();
		ApplyStyles();
		SetupBackgrounds();

		Resized += UpdatePanelSize;
		UpdatePanelSize();

		PopulateReplaysList();
	}

	private void InitializeNodes()
	{
		_listContainer = GetNodeOrNull<VBoxContainer>("CenterContainer/MainFrame/ContentMargin/VBox/ListFrame/ScrollContainer/ListContainer")
		                 ?? GetNode<VBoxContainer>("CenterContainer/MainFrame/VBox/ListFrame/ScrollContainer/ListContainer");
		_backBtn = GetNodeOrNull<Button>("BackButton")
		           ?? GetNodeOrNull<Button>("CenterContainer/MainFrame/ContentMargin/VBox/Header/BackButton")
		           ?? GetNode<Button>("CenterContainer/MainFrame/VBox/Header/BackButton");
		_importBtn = GetNodeOrNull<Button>("CenterContainer/MainFrame/ContentMargin/VBox/Header/ImportButton")
		             ?? GetNode<Button>("CenterContainer/MainFrame/VBox/Header/ImportButton");
		_deleteAllBtn = GetNodeOrNull<Button>("CenterContainer/MainFrame/ContentMargin/VBox/Header/DeleteAllButton")
		                ?? GetNode<Button>("CenterContainer/MainFrame/VBox/Header/DeleteAllButton");
		_titleLabel = GetNodeOrNull<Label>("CenterContainer/MainFrame/TitleLabel")
		              ?? GetNodeOrNull<Label>("CenterContainer/MainFrame/ContentMargin/VBox/Header/TitleLabel")
		              ?? GetNode<Label>("CenterContainer/MainFrame/VBox/Header/TitleLabel");
		_noReplaysLabel = GetNodeOrNull<Label>("CenterContainer/MainFrame/ContentMargin/VBox/NoReplaysLabel")
		                  ?? GetNode<Label>("CenterContainer/MainFrame/VBox/NoReplaysLabel");
	}

	private void ConnectSignals()
	{
		_importBtn.Pressed += OnImportPressed;
		_importBtn.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();
		_deleteAllBtn.Pressed += OnDeleteAllPressed;
		_deleteAllBtn.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();
	}

	private void ApplyStyles()
	{
		UIStyle.ApplyTitle(_titleLabel, TranslationServer.Translate("REPLAYS"), 28);
		UIStyle.ApplyBackButton(_backBtn, OnBackPressed);

		UIStyle.ApplyButtonText(_importBtn, TranslationServer.Translate("IMPORT"), 14);
		UIStyle.ApplyButtonStyleBoxes(_importBtn);
		_importBtn.AddThemeConstantOverride("icon_max_width", 0);

		UIStyle.ApplyButtonText(_deleteAllBtn, TranslationServer.Translate("DELETE ALL"), 14);
		UIStyle.ApplyButtonStyleBoxes(_deleteAllBtn);
		_deleteAllBtn.AddThemeConstantOverride("icon_max_width", 0);
		_deleteAllBtn.AddThemeColorOverride("font_color", new Color(0.9f, 0.4f, 0.4f));
		_deleteAllBtn.AddThemeColorOverride("font_hover_color", new Color(1.0f, 0.5f, 0.5f));
		_deleteAllBtn.AddThemeColorOverride("font_pressed_color", new Color(0.9f, 0.3f, 0.3f));
	}

	private void SetupBackgrounds()
	{
		var bgTexture = GetNodeOrNull<TextureRect>("BackgroundTexture");
		if (bgTexture != null)
		{
			bgTexture.Texture = TrimmedTextureLoader.LoadTrimmedTexture("res://Assets/UI/replays_bg.webp");
			bgTexture.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
			bgTexture.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;
		}
		else
		{
			var bgPanel = GetNodeOrNull<Panel>("Background");
			bgPanel?.AddThemeStyleboxOverride("panel", UIStyle.CreateBgGradient());
		}

		var panelTexture = GetNodeOrNull<TextureRect>("CenterContainer/MainFrame/PanelTexture");
		if (panelTexture != null)
		{
			panelTexture.Texture = TrimmedTextureLoader.LoadTrimmedTexture("res://Assets/UI/replays_panel.webp");
			panelTexture.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
			panelTexture.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
			panelTexture.TextureFilter = TextureFilterEnum.LinearWithMipmaps;
		}

		var listFrame = GetNodeOrNull<PanelContainer>("CenterContainer/MainFrame/ContentMargin/VBox/ListFrame")
		                ?? GetNodeOrNull<PanelContainer>("CenterContainer/MainFrame/VBox/ListFrame");
		listFrame?.AddThemeStyleboxOverride("panel", UIStyle.CreateBackdropPanel());
	}

	private void UpdatePanelSize()
	{
		Vector2 viewportSize = GetViewportRect().Size;
		float targetAspect = 1.66f;
		float width = Mathf.Clamp(viewportSize.X * 0.82f, 900f, 1500f);
		float height = width / targetAspect;

		if (height > viewportSize.Y * 0.85f)
		{
			height = viewportSize.Y * 0.85f;
			width = height * targetAspect;
		}

		Control mainFrame = GetNodeOrNull<Control>("CenterContainer/MainFrame");
		if (mainFrame != null)
		{
			mainFrame.CustomMinimumSize = new Vector2(width, height);
		}
	}

	private void OnBackPressed()
	{
		GameContext.UserInterface?.TransitionTo(GameScreen.MainMenu);
	}

	private void PopulateReplaysList()
	{
		ClearListContainer();

		List<string> sortedFiles = GameContext.ReplayStorageService.GetReplayFiles();
		var listFrame = GetNodeOrNull<PanelContainer>("CenterContainer/MainFrame/ContentMargin/VBox/ListFrame")
		                ?? GetNodeOrNull<PanelContainer>("CenterContainer/MainFrame/VBox/ListFrame");

		if (sortedFiles.Count == 0)
		{
			SetNoReplaysState(listFrame);
			return;
		}

		SetHasReplaysState(listFrame);

		int addedCount = ProcessAndAddReplayFiles(sortedFiles);

		if (addedCount == 0)
		{
			SetNoReplaysState(listFrame);
		}
	}

	private void ClearListContainer()
	{
		foreach (Node child in _listContainer.GetChildren())
		{
			_listContainer.RemoveChild(child);
			child.QueueFree();
		}
	}

	private void EnsureDirectoryExists(string dirPath)
	{
		if (!Directory.Exists(dirPath))
		{
			Directory.CreateDirectory(dirPath);
		}
	}

	private void SetNoReplaysState(PanelContainer listFrame)
	{
		_noReplaysLabel.Visible = true;
		_deleteAllBtn.Visible = false;
		if (listFrame != null) listFrame.Visible = false;
	}

	private void SetHasReplaysState(PanelContainer listFrame)
	{
		_noReplaysLabel.Visible = false;
		_deleteAllBtn.Visible = true;
		if (listFrame != null) listFrame.Visible = true;
	}

	private int ProcessAndAddReplayFiles(List<string> sortedFiles)
	{
		int addedCount = 0;
		foreach (var filePath in sortedFiles)
		{
			if (TryProcessReplayFile(filePath))
			{
				addedCount++;
			}
		}

		return addedCount;
	}

	private bool TryProcessReplayFile(string filePath)
	{
		try
		{
			if (ReplayStorageService.IsEditorReplayPath(filePath))
			{
				return TryProcessEditorReplayFile(filePath);
			}

			int totalTicks;
			var header = ReplayPlaybackManager.ReadReplayHeader(filePath, out totalTicks);
			if (header == null)
			{
				return false;
			}

			string playersStr = "";
			if (header.Players != null)
			{
				var names = new List<string>();
				foreach (var p in header.Players) names.Add(p.Name);
				playersStr = string.Join(" vs ", names);
			}

			var row = CreateReplayRow(filePath, header.MapName ?? "UNKNOWN", header.Timestamp, totalTicks, playersStr);
			_listContainer.AddChild(row);
			return true;
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[ReplayListPanel] Error processing replay file '{filePath}': {ex}");
			return false;
		}
	}

	private bool TryProcessEditorReplayFile(string filePath)
	{
		TerrainTutorialReplay replay = TerrainTutorialReplayStore.Load(filePath);
		bool hasInputEvents = replay.ReplayKind == "map_editor";
		double durationSeconds = 0.0;
		foreach (TerrainTutorialEvent replayEvent in replay.Events)
		{
			if (replayEvent.Input != null || replayEvent.Kind == "input")
			{
				hasInputEvents = true;
			}

			if (replayEvent.Time > durationSeconds)
			{
				durationSeconds = replayEvent.Time;
			}
		}

		if (!hasInputEvents)
		{
			return false;
		}

		long timestamp = replay.Timestamp > 0
			? replay.Timestamp
			: new DateTimeOffset(File.GetLastWriteTimeUtc(filePath)).ToUnixTimeSeconds();
		string mapName = string.IsNullOrWhiteSpace(replay.MapName) ? Path.GetFileNameWithoutExtension(filePath) : replay.MapName;
		var row = CreateReplayRow(filePath, mapName, timestamp, (int)Math.Ceiling(durationSeconds * 30.0), TranslationServer.Translate("Map Editor"));
		_listContainer.AddChild(row);
		return true;
	}

	private PanelContainer CreateReplayRow(string path, string headerMapName, long timestamp, int totalTicks, string playersStr)
	{
		var panel = new PanelContainer();
		panel.Name = "Panel_PanelContainer";
		panel.CustomMinimumSize = new Vector2(0, 70);
		panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;

		var style = UIStyle.CreateCardPlate(new Color(0.15f, 0.15f, 0.15f, 0.6f), UIStyle.ColorBronze, 1, 4, 15, 15, 10, 10);
		panel.AddThemeStyleboxOverride("panel", style);

		var hBox = new HBoxContainer();
		hBox.Name = "HBox_HBoxContainer";
		hBox.AddThemeConstantOverride("separation", 20);
		panel.AddChild(hBox);

		var infoVBox = UIStyle.CreateInfoColumn();
		hBox.AddChild(infoVBox);

		var mapLabel = new Label();
		mapLabel.Name = "MapLabel_Label";
		string mapName = (headerMapName ?? "UNKNOWN").ToUpper();
		mapLabel.Text = mapName;
		mapLabel.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		mapLabel.AddThemeFontSizeOverride("font_size", 16);
		mapLabel.VerticalAlignment = VerticalAlignment.Center;
		infoVBox.AddChild(mapLabel);

		var metaLabel = new Label();
		metaLabel.Name = "MetaLabel_Label";
		int totalSec = totalTicks / 30;
		string durationStr = string.Format("{0:D2}:{1:D2}", totalSec / 60, totalSec % 60);
		var dt = DateTimeOffset.FromUnixTimeSeconds(timestamp).LocalDateTime;

		metaLabel.Text = $"{dt:yyyy-MM-dd HH:mm}  |  {durationStr}  |  {playersStr}";
		metaLabel.AddThemeColorOverride("font_color", new Color(0.7f, 0.7f, 0.7f));
		metaLabel.AddThemeFontSizeOverride("font_size", 12);
		metaLabel.VerticalAlignment = VerticalAlignment.Center;
		infoVBox.AddChild(metaLabel);

		var preserveChk = new CheckBox();
		preserveChk.Name = "PreserveChk_CheckBox";
		preserveChk.CustomMinimumSize = new Vector2(110, 40);
		preserveChk.SizeFlagsVertical = SizeFlags.ShrinkCenter;
		preserveChk.Text = TranslationServer.Translate("PRESERVE");
		preserveChk.ButtonPressed = GameContext.ReplayStorageService.IsReplayPreserved(path);
		preserveChk.AddThemeFontSizeOverride("font_size", 12);
		preserveChk.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		preserveChk.AddThemeColorOverride("font_hover_color", UIStyle.ColorGold);
		preserveChk.AddThemeColorOverride("font_pressed_color", UIStyle.ColorGold);
		preserveChk.Toggled += pressed =>
		{
			if (!GameContext.ReplayStorageService.SetReplayPreserved(path, pressed))
			{
				preserveChk.SetPressedNoSignal(!pressed);
			}
		};
		preserveChk.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();
		hBox.AddChild(preserveChk);

		var playBtn = new Button();
		playBtn.Name = "PlayBtn_Button";
		playBtn.CustomMinimumSize = new Vector2(100, 40);
		playBtn.SizeFlagsVertical = SizeFlags.ShrinkCenter;
		UIStyle.ApplyButtonText(playBtn, TranslationServer.Translate("WATCH"), 13);
		UIStyle.ApplyButtonStyleBoxes(playBtn);
		playBtn.AddThemeConstantOverride("icon_max_width", 0);

		playBtn.Pressed += () => OnPlayReplayPressed(path);
		playBtn.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();
		hBox.AddChild(playBtn);

		var exportBtn = new Button();
		exportBtn.Name = "ExportBtn_Button";
		exportBtn.CustomMinimumSize = new Vector2(100, 40);
		exportBtn.SizeFlagsVertical = SizeFlags.ShrinkCenter;
		UIStyle.ApplyButtonText(exportBtn, TranslationServer.Translate("EXPORT"), 13);
		UIStyle.ApplyButtonStyleBoxes(exportBtn);
		exportBtn.AddThemeConstantOverride("icon_max_width", 0);

		exportBtn.Pressed += () => OnExportReplayPressed(path);
		exportBtn.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();
		hBox.AddChild(exportBtn);

		var deleteBtn = new Button();
		deleteBtn.Name = "DeleteBtn_Button";
		deleteBtn.CustomMinimumSize = new Vector2(100, 40);
		deleteBtn.SizeFlagsVertical = SizeFlags.ShrinkCenter;
		UIStyle.ApplyButtonText(deleteBtn, TranslationServer.Translate("DELETE"), 13);
		UIStyle.ApplyButtonStyleBoxes(deleteBtn);
		deleteBtn.AddThemeConstantOverride("icon_max_width", 0);
		deleteBtn.AddThemeColorOverride("font_color", new Color(0.9f, 0.4f, 0.4f));
		deleteBtn.AddThemeColorOverride("font_hover_color", new Color(1.0f, 0.5f, 0.5f));
		deleteBtn.AddThemeColorOverride("font_pressed_color", new Color(0.9f, 0.3f, 0.3f));

		deleteBtn.Pressed += () => OnDeleteReplayPressed(path);
		deleteBtn.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();
		hBox.AddChild(deleteBtn);

		return panel;
	}

	private void ShowUnreadableReplayNotice(string replayVersion, string currentVersion)
	{
		string message = $"{string.Format(Tr("Replay Version: {0}"), replayVersion)}\n{string.Format(Tr("Current Version: {0}"), currentVersion)}\n\n{Tr("This replay was recorded on an earlier version of Realm and this build cannot read it.")}";

		GameContext.UserInterface?.ShowPopupMessage(Tr("REPLAY NOT PLAYABLE"), message);
	}

	private void OnPlayReplayPressed(string path)
	{
		GameContext.UserInterface?.PlayClickSound();

		if (ReplayStorageService.IsEditorReplayPath(path))
		{
			StartEditorReplay(path);
			return;
		}

		int totalTicks;
		var header = ReplayPlaybackManager.ReadReplayHeader(path, out totalTicks);
		if (header != null && !string.IsNullOrEmpty(header.GameVersion) && header.GameVersion != RealmVersion.GameBinaryVersion)
		{
			ShowUnreadableReplayNotice(header.GameVersion, RealmVersion.GameBinaryVersion);
			return;
		}

		bool ok = GameContext.ReplayPlayback.LoadReplay(path);
		if (ok)
		{
			if (GameContext.Lobby != null)
			{
				if (GameContext.ReplayPlayback.Header != null)
				{
					GameContext.Lobby.ActiveMapName = GameContext.ReplayPlayback.Header.MapName ?? "melee";
				}

				GameContext.Lobby.IsGameStarted = true;
			}

			GetTree().ChangeSceneToFile("res://GameHost.tscn");
		}
		else
		{
			GameLog.LogError($"Failed to load replay: {path}");
		}
	}

	private void StartEditorReplay(string path)
	{
		TerrainTutorialReplay replay;
		try
		{
			replay = TerrainTutorialReplayStore.Load(path);
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[ReplayListPanel] Error loading editor replay '{path}': {ex}");
			return;
		}

		string snapshotDirectory = GameContext.ReplayStorageService.ResolveSnapshotDirectory(path, replay.StartMapFolder);
		if (!Directory.Exists(snapshotDirectory))
		{
			GameContext.UserInterface?.ShowPopupMessage(
				TranslationServer.Translate("REPLAY NOT PLAYABLE"),
				TranslationServer.Translate("This replay's start map is missing."));
			return;
		}

		GameContext.SessionState.IsPlayingMapEditorReplay = true;
		GameContext.SessionState.SuppressStartupMapOnEditorOpen = true;
		GameContext.SessionState.PendingNewMapOnEditorOpen = false;
		var playback = new MapEditorReplayPlayback
		{
			Name = "MapEditorReplayPlayback",
			ReplayPath = path
		};
		GetTree().Root.AddChild(playback);
		if (!GameContext.SessionState.IsPlayingMapEditorReplay)
		{
			return;
		}
		GameContext.UserInterface?.TransitionTo(GameScreen.MapEditorHUD);
	}

	private void OnExportReplayPressed(string path)
	{
		GameContext.UserInterface?.PlayClickSound();
		string extension = Path.GetExtension(path);
		string filter = string.Equals(extension, ".rep", StringComparison.OrdinalIgnoreCase)
			? "*.rep ; Realm Replay (*.rep)"
			: "*.json ; Map Editor Replay (*.json)";
		var err = DisplayServer.FileDialogShow(
			TranslationServer.Translate("Export Replay"),
			GetFileDialogInitialDirectory(),
			Path.GetFileName(path),
			false,
			DisplayServer.FileDialogMode.SaveFile,
			new[] { filter },
			Callable.From((bool status, string[] selectedPaths, int selectedFilterIndex) =>
			{
				if (!status || selectedPaths.Length == 0)
				{
					return;
				}

				string destinationPath = selectedPaths[0];
				if (!string.IsNullOrEmpty(extension) && !destinationPath.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
				{
					destinationPath += extension;
				}

				if (!GameContext.ReplayStorageService.ExportReplay(path, destinationPath))
				{
					GameLog.LogError($"[ReplayListPanel] Failed to export replay '{path}' to '{destinationPath}'.");
				}
			})
		);

		if (err != Error.Ok)
		{
			GameLog.LogError($"[ReplayListPanel] Could not open export file dialog: {err}");
		}
	}

	private void OnImportPressed()
	{
		GameContext.UserInterface?.PlayClickSound();
		var err = DisplayServer.FileDialogShow(
			TranslationServer.Translate("Import Replay"),
			GetFileDialogInitialDirectory(),
			string.Empty,
			false,
			DisplayServer.FileDialogMode.OpenFile,
			new[] { "*.rep, *.json ; Realm Replay (*.rep, *.json)" },
			Callable.From((bool status, string[] selectedPaths, int selectedFilterIndex) =>
			{
				if (!status || selectedPaths.Length == 0)
				{
					return;
				}

				string? importedPath = GameContext.ReplayStorageService.ImportReplay(selectedPaths[0]);
				if (string.IsNullOrEmpty(importedPath))
				{
					GameLog.LogError($"[ReplayListPanel] Failed to import replay '{selectedPaths[0]}'.");
					return;
				}

				PopulateReplaysList();
			})
		);

		if (err != Error.Ok)
		{
			GameLog.LogError($"[ReplayListPanel] Could not open import file dialog: {err}");
		}
	}

	private static string GetFileDialogInitialDirectory()
	{
		string documentsDirectory = OS.GetSystemDir(OS.SystemDir.Documents);
		if (!string.IsNullOrWhiteSpace(documentsDirectory) && Directory.Exists(documentsDirectory))
		{
			return documentsDirectory;
		}

		string desktopDirectory = OS.GetSystemDir(OS.SystemDir.Desktop);
		if (!string.IsNullOrWhiteSpace(desktopDirectory) && Directory.Exists(desktopDirectory))
		{
			return desktopDirectory;
		}

		return OS.GetUserDataDir();
	}

	private void OnDeleteReplayPressed(string path)
	{
		ShowConfirmationDialog(TranslationServer.Translate("Are you sure you want to delete this replay?"), () =>
		{
			try
			{
				GameContext.ReplayStorageService.DeleteReplay(path);
			}
			catch (Exception ex)
			{
				GameLog.LogError($"[ReplayListPanel] Failed to delete replay file '{path}': {ex}");
			}

			PopulateReplaysList();
		});
	}

	private void OnDeleteAllPressed()
	{
		ShowConfirmationDialog(TranslationServer.Translate("Are you sure you want to delete all replays?"), () =>
		{
			try
			{
				GameContext.ReplayStorageService.DeleteAllReplays();
			}
			catch (Exception ex)
			{
				GameLog.LogError($"[ReplayListPanel] Failed to delete all replays: {ex}");
			}

			PopulateReplaysList();
		});
	}

	private void ShowConfirmationDialog(string message, Action onConfirm)
	{
			GameContext.UserInterface?.ShowConfirmationDialog(message, onConfirm);
	}
}
