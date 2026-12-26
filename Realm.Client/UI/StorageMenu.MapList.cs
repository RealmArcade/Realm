
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Realm.Client.Network;
using Godot;
using Realm.Client.Services;
using Realm.Shared.Distribution;
using Environment = System.Environment;
using static Godot.Control;
using static Godot.CanvasItem;


namespace Realm.Client.UI;

public partial class StorageMenu
{
	private bool _mapsLoaded;
	private int _refreshGeneration;

	private async void RefreshDownloadedMaps()
	{
		int generation = ++_refreshGeneration;
		string globalArchive = MapAssetManager.GlobalArchiveDirectory;
		var workshopFolders = DownloadedMapDiscovery.GetInstalledWorkshopFolders();

		IReadOnlyList<DownloadedMapInfo> discovered;
		AiGenerationStorageInfo aiGenerationStorage;
		try
		{
			(discovered, aiGenerationStorage) = await Task.Run(() =>
			{
				IReadOnlyList<DownloadedMapInfo> maps = DownloadedMapDiscovery.CollectFromRoots(globalArchive, null, workshopFolders);
				AiGenerationStorageInfo storage = AiGenerationStorageService.InspectStorage();
				return (maps, storage);
			});
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[StorageMenu] Loading downloaded maps failed: {exception}");
			return;
		}

		if (!GodotObject.IsInstanceValid(this) || generation != _refreshGeneration) return;

		_mapsLoaded = true;
		_allDownloadedMaps = discovered.ToList();
		if (aiGenerationStorage.Exists)
		{
			_allDownloadedMaps.Add(CreateAiGenerationStorageInfo(aiGenerationStorage));
		}
		RenderMapList();

		if (_selectedMap != null)
		{
			var currentSelected = _allDownloadedMaps.FirstOrDefault(m => string.Equals(m.Title, _selectedMap.Title, StringComparison.OrdinalIgnoreCase));
			if (currentSelected != null)
			{
				SelectMap(currentSelected);
			}
			else if (_allDownloadedMaps.Count > 0)
			{
				SelectMap(_allDownloadedMaps[0]);
			}
			else
			{
				ClearSelection();
			}
		}
		else if (_allDownloadedMaps.Count > 0)
		{
			SelectMap(_allDownloadedMaps[0]);
		}
		else
		{
			ClearSelection();
		}
	}

	private void RenderMapList()
	{
		if (!_mapsLoaded)
		{
			foreach (var child in _mapListContainer.GetChildren())
			{
				child.QueueFree();
			}

			var loadingLabel = new Label();
			loadingLabel.Name = "LoadingLabel_Label";
			loadingLabel.Text = TranslationServer.Translate("Loading maps...");
			loadingLabel.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
			loadingLabel.AddThemeFontSizeOverride("font_size", 13);
			loadingLabel.MouseFilter = MouseFilterEnum.Ignore;
			_mapListContainer.AddChild(loadingLabel);
			return;
		}

		foreach (var child in _mapListContainer.GetChildren())
		{
			child.QueueFree();
		}

		var filteredMaps = string.IsNullOrWhiteSpace(_searchFilter)
			? _allDownloadedMaps
			: _allDownloadedMaps.Where(m =>
				m.Title.Contains(_searchFilter, StringComparison.OrdinalIgnoreCase) ||
				m.Author.Contains(_searchFilter, StringComparison.OrdinalIgnoreCase) ||
				m.Tags.Any(t => t.Contains(_searchFilter, StringComparison.OrdinalIgnoreCase))).ToList();

		_mapCountLabel.Text = string.Format(TranslationServer.Translate("Downloaded Maps ({0})"), filteredMaps.Count);

		if (filteredMaps.Count == 0)
		{
			var emptyLabel = new Label();
			emptyLabel.Name = "EmptyLabel_Label";
			emptyLabel.Text = TranslationServer.Translate("No maps currently downloaded to storage.");
			emptyLabel.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
			emptyLabel.AddThemeFontSizeOverride("font_size", 13);
			emptyLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
			emptyLabel.MouseFilter = MouseFilterEnum.Ignore;
			_mapListContainer.AddChild(emptyLabel);
			return;
		}

		foreach (var map in filteredMaps)
		{
			var mapCard = CreateMapCard(map);
			_mapListContainer.AddChild(mapCard);
		}
	}

	private Button CreateMapCard(DownloadedMapInfo map)
	{
		var btn = new Button();
		btn.Name = "Btn_Button";
		btn.AddThemeConstantOverride("icon_max_width", 0);
		btn.CustomMinimumSize = new Vector2(0, 60);
		btn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		btn.FocusMode = FocusModeEnum.None;
		btn.MouseFilter = MouseFilterEnum.Stop;

		bool isSelected = _selectedMap != null && string.Equals(_selectedMap.Title, map.Title, StringComparison.OrdinalIgnoreCase);

		btn.AddThemeStyleboxOverride("normal", CreateCardStyle(isSelected, false));
		btn.AddThemeStyleboxOverride("hover", CreateCardStyle(isSelected, true));
		btn.AddThemeStyleboxOverride("pressed", CreateCardStyle(true, false));

		var hbox = new HBoxContainer();
		hbox.Name = "Hbox_HBoxContainer";
		hbox.SetAnchorsPreset(LayoutPreset.FullRect);
		hbox.AddThemeConstantOverride("margin_left", 8);
		hbox.AddThemeConstantOverride("margin_right", 8);
		hbox.AddThemeConstantOverride("separation", 10);
		hbox.MouseFilter = MouseFilterEnum.Ignore;
		btn.AddChild(hbox);

		var cardVBox = new VBoxContainer();
		cardVBox.Name = "CardVBox_VBoxContainer";
		cardVBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		cardVBox.Alignment = BoxContainer.AlignmentMode.Center;
		cardVBox.AddThemeConstantOverride("separation", 2);
		cardVBox.MouseFilter = MouseFilterEnum.Ignore;
		hbox.AddChild(cardVBox);

		var titleLbl = new Label();
		titleLbl.Name = "TitleLbl_Label";
		titleLbl.Text = map.IsAiGenerationStorage ? TranslationServer.Translate("Editor: AI Generation Models") : map.Title;
		titleLbl.AddThemeColorOverride("font_color", isSelected ? UIStyle.ColorGold : new Color(0.95f, 0.95f, 0.95f));
		titleLbl.AddThemeFontSizeOverride("font_size", 14);
		titleLbl.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		titleLbl.MouseFilter = MouseFilterEnum.Ignore;
		cardVBox.AddChild(titleLbl);

		var subLbl = new Label();
		subLbl.Name = "SubLbl_Label";
		bool anyHacked = map.Versions.Any(v => v.IsHackedMap);
		string subText;
		if (map.IsAiGenerationStorage)
		{
			subText = $"{map.Author} • {map.FormattedTotalSize}";
		}
		else
		{
			string versionsText = map.Versions.Count == 1
				? TranslationServer.Translate("1 Version")
				: string.Format(TranslationServer.Translate("{0} Versions"), map.Versions.Count);
			subText = $"{map.Author} • {versionsText} • {map.FormattedTotalSize}";
			if (map.IsWorkshopMap) subText += $" • {TranslationServer.Translate("Steam Workshop")}";
		}
		if (anyHacked) subText += $" • ⚠️ {TranslationServer.Translate("HACKED MAP")}";
		subLbl.Text = subText;
		subLbl.AddThemeColorOverride("font_color", anyHacked ? new Color(0.95f, 0.35f, 0.35f) : UIStyle.ColorGoldDull);
		subLbl.AddThemeFontSizeOverride("font_size", 11);
		subLbl.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		subLbl.MouseFilter = MouseFilterEnum.Ignore;
		cardVBox.AddChild(subLbl);

		btn.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();
		btn.Pressed += () =>
		{
			GameContext.UserInterface?.PlayClickSound();
			SelectMap(map);
			RenderMapList();
		};

		return btn;
	}

	private void SelectMap(DownloadedMapInfo map)
	{
		_selectedMap = map;
		_emptySelectionLabel.Visible = false;
		_selectedMapContainer.Visible = true;

		_selectedTitleLabel.Text = map.IsAiGenerationStorage ? TranslationServer.Translate("Editor: AI Generation Models") : map.Title;
		LocalizedText.Bind(_selectedAuthorLabel, () => $"{TranslationServer.Translate("Author:")} {map.Author}");
		string tagsCsv = MapTagCatalog.FormatCsv(map.Tags);
		_selectedGenreLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		_selectedGenreLabel.TooltipText = tagsCsv;
		LocalizedText.Bind(_selectedGenreLabel, () => map.IsAiGenerationStorage
			? $"{TranslationServer.Translate("Genre:")} {TranslationServer.Translate("AI Generation Storage")}"
			: (map.Tags.Count > 0
				? $"{TranslationServer.Translate("Genre:")} {map.Genre}  •  {TranslationServer.Translate("Tags:")} {tagsCsv}"
				: $"{TranslationServer.Translate("Genre:")} {map.Genre}"));
		LocalizedText.Bind(_selectedTotalSizeLabel, () => $"{TranslationServer.Translate("Total Storage:")} {map.FormattedTotalSize}");
		LocalizedText.Bind(_selectedDescriptionLabel, () => map.IsAiGenerationStorage
			? TranslationServer.Translate("Downloaded local AI models, runtimes, Python environments, and workflow sessions stored in %APPDATA%\\Realm.Tools.Cli. Uninstalling removes all of these files and frees disk space.")
			: (!string.IsNullOrWhiteSpace(map.Description) ? map.Description : TranslationServer.Translate("No description provided.")));

		if (!string.IsNullOrEmpty(map.ThumbnailPath) && File.Exists(map.ThumbnailPath))
		{
			var img = Image.LoadFromFile(map.ThumbnailPath);
			if (img != null && !img.IsEmpty())
			{
				_mapThumbnail.Texture = ImageTexture.CreateFromImage(img);
			}
			else
			{
				_mapThumbnail.Texture = UIStyle.EmptyBlackTexture;
			}
		}
		else
		{
			_mapThumbnail.Texture = UIStyle.EmptyBlackTexture;
		}

		_downloadUpdateButton.Visible = false;
		if (map.IsAiGenerationStorage)
		{
			UIStyle.ApplyTitle(_versionsHeaderLabel, TranslationServer.Translate("STORAGE CONTENTS"), 16);
		}
		else
		{
			UIStyle.ApplyTitle(_versionsHeaderLabel, TranslationServer.Translate("INSTALLED VERSIONS"), 16);
		}
		RenderVersionsList(map);
		if (!map.IsAiGenerationStorage)
		{
			CheckForServerUpdatesAsync(map);
		}
	}

	private void ClearSelection()
	{
		_selectedMap = null;
		_emptySelectionLabel.Visible = true;
		_selectedMapContainer.Visible = false;
	}

	private void RenderVersionsList(DownloadedMapInfo map)
	{
		foreach (var child in _versionsListContainer.GetChildren())
		{
			child.QueueFree();
		}

		if (map.IsAiGenerationStorage)
		{
			if (map.Versions.Count > 0)
			{
				_versionsListContainer.AddChild(CreateAiGenerationStorageRow(map, map.Versions[0]));
			}
			return;
		}

		foreach (var version in map.Versions)
		{
			var versionPanel = CreateVersionRow(map, version);
			_versionsListContainer.AddChild(versionPanel);
		}
	}

	private PanelContainer CreateVersionRow(DownloadedMapInfo map, DownloadedMapVersionInfo version)
	{
		bool isWorkshop = version.WorkshopPublishedFileId != 0;
		var panel = new PanelContainer();
		panel.Name = "Panel_PanelContainer";
		panel.AddThemeStyleboxOverride("panel", CreateVersionRowStyle());
		panel.CustomMinimumSize = new Vector2(0, 52);
		panel.MouseFilter = MouseFilterEnum.Pass;

		var hbox = new HBoxContainer();
		hbox.Name = "Hbox_HBoxContainer";
		hbox.AddThemeConstantOverride("separation", 12);
		hbox.MouseFilter = MouseFilterEnum.Pass;
		panel.AddChild(hbox);

		var infoVBox = UIStyle.CreateInfoColumn();
		infoVBox.Alignment = BoxContainer.AlignmentMode.Center;
		infoVBox.AddThemeConstantOverride("separation", 2);
		infoVBox.MouseFilter = MouseFilterEnum.Ignore;
		hbox.AddChild(infoVBox);

		var verLabel = new Label();
		verLabel.Name = "VerLabel_Label";
		LocalizedText.Bind(verLabel, () => $"{TranslationServer.Translate("Version:")} {MapInfoHelper.FormatVersionDisplay(version.Version, version.ManifestHash)}");
		verLabel.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		verLabel.AddThemeFontSizeOverride("font_size", 14);
		verLabel.MouseFilter = MouseFilterEnum.Ignore;
		infoVBox.AddChild(verLabel);

		var detailsLabel = new Label();
		detailsLabel.Name = "DetailsLabel_Label";
		string shortHash = MapPackageHash.Short(version.ManifestHash);
		LocalizedText.Bind(detailsLabel, () => string.Format(
			TranslationServer.Translate("BLAKE3: {0}  •  Size: {1}  •  Modified: {2}"),
			shortHash,
			version.FormattedSize,
			version.LastModified.ToString("yyyy-MM-dd HH:mm")));
		detailsLabel.AddThemeColorOverride("font_color", new Color(0.75f, 0.75f, 0.8f));
		detailsLabel.AddThemeFontSizeOverride("font_size", 11);
		detailsLabel.MouseFilter = MouseFilterEnum.Ignore;
		infoVBox.AddChild(detailsLabel);

		if (version.IsHackedMap)
		{
			var hackedLabel = new Label();
			hackedLabel.Name = "HackedLabel_Label";
			hackedLabel.Text = "⚠️ " + TranslationServer.Translate(MapPackageVerifier.HackedMessageKey);
			hackedLabel.AddThemeColorOverride("font_color", new Color(0.95f, 0.35f, 0.35f));
			hackedLabel.AddThemeFontSizeOverride("font_size", 11);
			hackedLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
			hackedLabel.MouseFilter = MouseFilterEnum.Ignore;
			infoVBox.AddChild(hackedLabel);
		}

		if (isWorkshop)
		{
			var workshopLabel = new Label();
			workshopLabel.Name = "WorkshopLabel_Label";
			workshopLabel.Text = TranslationServer.Translate("Steam Workshop");
			workshopLabel.AddThemeColorOverride("font_color", UIStyle.ColorCyanGlow);
			workshopLabel.AddThemeFontSizeOverride("font_size", 11);
			workshopLabel.MouseFilter = MouseFilterEnum.Ignore;
			infoVBox.AddChild(workshopLabel);
		}

		var openInEditorBtn = new Button();
		openInEditorBtn.Name = "OpenInEditorBtn_Button";
		openInEditorBtn.AddThemeConstantOverride("icon_max_width", 20);
		openInEditorBtn.CustomMinimumSize = new Vector2(140, 36);
		openInEditorBtn.SizeFlagsVertical = SizeFlags.ShrinkCenter;
		UIStyle.ApplyButtonText(openInEditorBtn, "✏️ " + TranslationServer.Translate("OPEN IN EDITOR"), 12);
		UIStyle.ApplyButtonStyleBoxesClearingFocus(openInEditorBtn);
		openInEditorBtn.TooltipText = TranslationServer.Translate("Copy map to editor workspace. Saves will go to Documents/MapName.");
		openInEditorBtn.FocusMode = FocusModeEnum.None;
		openInEditorBtn.MouseFilter = MouseFilterEnum.Stop;
		openInEditorBtn.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();
		openInEditorBtn.Pressed += () =>
		{
			GameContext.UserInterface?.PlayClickSound();
			OnOpenInEditorPressed(map.Title, version);
		};
		hbox.AddChild(openInEditorBtn);

		var exportBtn = new Button();
		exportBtn.Name = "ExportBtn_Button";
		exportBtn.AddThemeConstantOverride("icon_max_width", 20);
		exportBtn.CustomMinimumSize = new Vector2(140, 36);
		exportBtn.SizeFlagsVertical = SizeFlags.ShrinkCenter;
		UIStyle.ApplyButtonText(exportBtn, "📦 " + TranslationServer.Translate("EXPORT MAP"), 12);
		UIStyle.ApplyButtonStyleBoxesClearingFocus(exportBtn);
		exportBtn.TooltipText = TranslationServer.Translate("Export this version as a standalone .rmap package");
		exportBtn.FocusMode = FocusModeEnum.None;
		exportBtn.MouseFilter = MouseFilterEnum.Stop;
		exportBtn.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();
		exportBtn.Pressed += () =>
		{
			GameContext.UserInterface?.PlayClickSound();
			OnExportMapVersionPressed(map, version, exportBtn);
		};
		hbox.AddChild(exportBtn);

		var deleteBtn = new Button();
		deleteBtn.Name = isWorkshop ? "UninstallBtn_Button" : "DeleteBtn_Button";
		deleteBtn.AddThemeConstantOverride("icon_max_width", 24);
		deleteBtn.CustomMinimumSize = isWorkshop ? new Vector2(140, 36) : new Vector2(36, 36);
		deleteBtn.SizeFlagsVertical = SizeFlags.ShrinkCenter;
		if (isWorkshop)
		{
			UIStyle.ApplyButtonText(deleteBtn, "UNINSTALL", 12);
			ApplyWorkshopUninstallStyle(deleteBtn);
			deleteBtn.TooltipText = TranslationServer.Translate("Unsubscribe from this map on Steam and delete its local files");
		}
		else
		{
			deleteBtn.Text = "✕";
			deleteBtn.AddThemeColorOverride("font_color", new Color(1.0f, 0.4f, 0.4f));
			deleteBtn.AddThemeStyleboxOverride("normal", CreateDeleteButtonStyle(false));
			deleteBtn.AddThemeStyleboxOverride("hover", CreateDeleteButtonStyle(true));
			deleteBtn.AddThemeStyleboxOverride("pressed", CreateDeleteButtonStyle(false));
			deleteBtn.TooltipText = TranslationServer.Translate("Delete version from CAS");
		}
		deleteBtn.FocusMode = FocusModeEnum.None;
		deleteBtn.MouseFilter = MouseFilterEnum.Stop;
		deleteBtn.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();

		deleteBtn.Pressed += () =>
		{
			GameContext.UserInterface?.PlayClickSound();
			if (isWorkshop)
			{
				RequestUninstallWorkshopMap(map, version, deleteBtn);
				return;
			}

			string confirmMsg = string.Format(
				TranslationServer.Translate("Are you sure you want to delete version {0} of {1} from storage?"),
				version.Version,
				map.Title
			);

			GameContext.UserInterface?.ShowConfirmationDialog(
				confirmMsg,
				onConfirm: () =>
				{
					bool deleted = GameContext.MapStorageService.DeleteMapVersion(map.Title, version.Version, version.ManifestHash);
					if (deleted)
					{
						RefreshDownloadedMaps();
					}
				},
				confirmText: TranslationServer.Translate("DELETE"),
				cancelText: TranslationServer.Translate("CANCEL")
			);
		};

		hbox.AddChild(deleteBtn);
		return panel;
	}

}