using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Realm.Client.Services;
using Realm.Shared.Audio;
using Realm.Shared.Distribution;
using Realm.Shared.Services;

namespace Realm.Client.UI.MapEditor;

public partial class AssetBrowserDialog
{
	private void RefreshFolderChips()
	{
		foreach (var child in _folderChipsContainer.GetChildren())
		{
			child.QueueFree();
		}

		_optDirectoryFilter.Clear();
		_optDirectoryFilter.AddItem(TranslationServer.Translate("All Indexed Folders & Maps"), 0);
		_optDirectoryFilter.SetItemMetadata(0, "all");

		int currentItemIndex = 1;
		int selectedIndex = 0;

		selectedIndex = PopulateMapGroupsFilter(ref currentItemIndex, selectedIndex);
		selectedIndex = PopulateIndexedDirsFilter(ref currentItemIndex, selectedIndex);

		if (selectedIndex == 0 && (_selectedDirectoryFilter != null || _selectedMapNameFilter != null))
		{
			_selectedDirectoryFilter = null;
			_selectedMapNameFilter = null;
			_selectedMapVersionFilter = null;
		}

		_optDirectoryFilter.Selected = selectedIndex;
		if (_folderScroll != null)
		{
			_folderScroll.Visible = _folderChipsContainer.GetChildCount() > 0;
		}
	}

	private int PopulateMapGroupsFilter(ref int currentItemIndex, int selectedIndex)
	{
		var downloadedPackages = GameContext.AssetIndexService.GetDownloadedMapPackages();
		var mapGroups = downloadedPackages
			.GroupBy(p => p.MapName, StringComparer.OrdinalIgnoreCase)
			.OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

		foreach (var group in mapGroups)
		{
			string mapName = group.Key;
			var sortedVersions = group.OrderBy(p => p.MapVersion, StringComparer.OrdinalIgnoreCase).ToList();
			sortedVersions.Sort((a, b) => AssetIndexService.CompareVersions(b.MapVersion, a.MapVersion));

			bool isFirst = true;
			foreach (var pkg in sortedVersions)
			{
				string ver = pkg.MapVersion;
				bool isLatest = isFirst;
				string label = isLatest
					? string.Format(TranslationServer.Translate("📦 [Map] {0} ({1} - {2})"), mapName, ver, TranslationServer.Translate("Latest"))
					: string.Format(TranslationServer.Translate("📦 [Map] {0} ({1})"), mapName, ver);
				string metaKey = $"map:{mapName}|{ver}";

				_optDirectoryFilter.AddItem(label, currentItemIndex);
				_optDirectoryFilter.SetItemMetadata(currentItemIndex, metaKey);
				LocalizedText.BindOptionItem(_optDirectoryFilter, currentItemIndex, () => isLatest
					? string.Format(TranslationServer.Translate("📦 [Map] {0} ({1} - {2})"), mapName, ver, TranslationServer.Translate("Latest"))
					: string.Format(TranslationServer.Translate("📦 [Map] {0} ({1})"), mapName, ver));

				if (IsMapFilterSelected(mapName, ver, isFirst))
				{
					selectedIndex = currentItemIndex;
				}

				currentItemIndex++;
				isFirst = false;
			}
		}

		return selectedIndex;
	}

	private bool IsMapFilterSelected(string mapName, string ver, bool isFirst)
	{
		if (string.IsNullOrEmpty(_selectedMapNameFilter)) return false;
		if (!string.Equals(mapName, _selectedMapNameFilter, StringComparison.OrdinalIgnoreCase)) return false;

		if (string.IsNullOrEmpty(_selectedMapVersionFilter)) return true;
		if (string.Equals(_selectedMapVersionFilter, "latest", StringComparison.OrdinalIgnoreCase) && isFirst) return true;
		if (string.Equals(_selectedMapVersionFilter, ver, StringComparison.OrdinalIgnoreCase)) return true;

		return false;
	}

	private int PopulateIndexedDirsFilter(ref int currentItemIndex, int selectedIndex)
	{
		var indexedDirs = GameContext.AssetIndexService.GetIndexedDirectories();
		var downloadedPackages = GameContext.AssetIndexService.GetDownloadedMapPackages();

		for (int i = 0; i < indexedDirs.Count; i++)
		{
			string dirPath = indexedDirs[i];
			if (string.Equals(dirPath, AssetIndexService.GlobalCasAssetsDirectory, StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}

			int itemIdx = currentItemIndex++;
			selectedIndex = AddIndexedDirItem(dirPath, itemIdx, selectedIndex, downloadedPackages);
			AddIndexedDirChip(dirPath, downloadedPackages);
		}

		return selectedIndex;
	}

	private static string ResolveIndexedDirectoryDisplayName(string dirPath, IReadOnlyList<IndexedMapPackage> downloadedPackages)
	{
		string folderName = Path.GetFileName(dirPath.TrimEnd('/', '\\'));
		if (string.IsNullOrEmpty(folderName)) folderName = dirPath;

		string? mapName = TryReadIndexedDirectoryMapName(dirPath, downloadedPackages);
		return string.IsNullOrWhiteSpace(mapName) ? folderName : mapName.Trim();
	}

	private static string? TryReadIndexedDirectoryMapName(string dirPath, IReadOnlyList<IndexedMapPackage> downloadedPackages)
	{
		try
		{
			string manifestPath = Path.Combine(dirPath, "manifest.json");
			if (File.Exists(manifestPath))
			{
				string mapName = MapManifest.LoadFromJson(File.ReadAllText(manifestPath)).MapName;
				if (!string.IsNullOrWhiteSpace(mapName)) return mapName;
			}

			string metadataPath = Path.Combine(dirPath, "metadata.json");
			if (File.Exists(metadataPath))
			{
				string? mapName = MapFileService.LoadMetadata(dirPath).MapProperties?.MapName;
				if (!string.IsNullOrWhiteSpace(mapName)) return mapName;
			}
		}
		catch
		{
		}

		IndexedMapPackage? matchingPackage = downloadedPackages.FirstOrDefault(package => PathsEqual(Path.GetDirectoryName(package.ManifestPath), dirPath))
			?? downloadedPackages.FirstOrDefault(package => IsUnderDirectory(package.ManifestPath, dirPath));
		return matchingPackage?.MapName;
	}

	private static bool PathsEqual(string? firstPath, string? secondPath)
	{
		if (string.IsNullOrWhiteSpace(firstPath) || string.IsNullOrWhiteSpace(secondPath)) return false;

		try
		{
			string normalizedFirst = Path.GetFullPath(firstPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			string normalizedSecond = Path.GetFullPath(secondPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			return string.Equals(normalizedFirst, normalizedSecond, StringComparison.OrdinalIgnoreCase);
		}
		catch
		{
			return false;
		}
	}

	private static bool IsUnderDirectory(string filePath, string directoryPath)
	{
		if (string.IsNullOrWhiteSpace(filePath) || string.IsNullOrWhiteSpace(directoryPath)) return false;

		try
		{
			string normalizedDirectory = Path.GetFullPath(directoryPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
			string normalizedFile = Path.GetFullPath(filePath);
			return normalizedFile.StartsWith(normalizedDirectory, StringComparison.OrdinalIgnoreCase);
		}
		catch
		{
			return false;
		}
	}

	private int AddIndexedDirItem(string dirPath, int itemIdx, int selectedIndex, IReadOnlyList<IndexedMapPackage> downloadedPackages)
	{
		string displayName = ResolveIndexedDirectoryDisplayName(dirPath, downloadedPackages);

		bool isIndexing = GameContext.AssetIndexService.IsDirectoryIndexing(dirPath);
		string metaKey = $"dir:{dirPath}";
		_optDirectoryFilter.AddItem(isIndexing ? $"⏳ {displayName} ({TranslationServer.Translate("Indexing...")})" : displayName, itemIdx);
		_optDirectoryFilter.SetItemMetadata(itemIdx, metaKey);

		if (string.IsNullOrEmpty(_selectedMapNameFilter) && !string.IsNullOrEmpty(_selectedDirectoryFilter) && string.Equals(dirPath, _selectedDirectoryFilter, StringComparison.OrdinalIgnoreCase))
		{
			return itemIdx;
		}

		return selectedIndex;
	}

	private void AddIndexedDirChip(string dirPath, IReadOnlyList<IndexedMapPackage> downloadedPackages)
	{
		string displayName = ResolveIndexedDirectoryDisplayName(dirPath, downloadedPackages);

		bool isIndexing = GameContext.AssetIndexService.IsDirectoryIndexing(dirPath);
		var chip = new PanelContainer();
		chip.Name = "Chip_PanelContainer";
		var chipStyle = UIStyle.CreateCardPlate(
			isIndexing ? new Color(0.18f, 0.16f, 0.12f, 0.9f) : new Color(0.15f, 0.16f, 0.19f, 0.9f),
			isIndexing ? UIStyle.ColorGold : new Color(0.35f, 0.32f, 0.28f, 0.7f),
			1, 3, 6, 4, 2, 2);
		chip.AddThemeStyleboxOverride("panel", chipStyle);
		chip.TooltipText = isIndexing
			? $"{dirPath}\n({TranslationServer.Translate("Indexing in progress...")})"
			: dirPath;

		var chipHBox = new HBoxContainer();
		chipHBox.Name = "ChipHBox_HBoxContainer";
		chipHBox.AddThemeConstantOverride("separation", 4);
		chip.AddChild(chipHBox);

		var lblName = new Label();
		lblName.Name = "LblName_Label";
		lblName.Text = isIndexing ? $"⏳ {displayName}" : $"📁 {displayName}";
		lblName.AddThemeFontSizeOverride("font_size", 10);
		lblName.AddThemeColorOverride("font_color", isIndexing ? UIStyle.ColorCyanGlow : UIStyle.ColorGold);
		chipHBox.AddChild(lblName);

		var btnRemove = UIStyle.CreateBareButton("BtnRemove_Button");
		btnRemove.Text = "✕";
		btnRemove.AddThemeFontSizeOverride("font_size", 9);
		btnRemove.CustomMinimumSize = new Vector2(16, 16);
		btnRemove.FocusMode = FocusModeEnum.None;
		btnRemove.TooltipText = $"{TranslationServer.Translate("Remove folder from index")}: {dirPath}";
		btnRemove.Pressed += () =>
		{
			GameContext.AssetIndexService.RemoveDirectory(dirPath);
			RefreshFolderChips();
			RefreshSearchResults();
		};
		chipHBox.AddChild(btnRemove);

		_folderChipsContainer.AddChild(chip);
	}

	private void RefreshAssetTypeFilterOptions()
	{
		if (_optAssetTypeFilter == null) return;
		_optAssetTypeFilter.Clear();

		var validTypes = GetValidAssetTypes();

		if (validTypes.Count == 0)
		{
			_optAssetTypeFilter.Visible = false;
			_selectedAssetTypeFilter = null;
			return;
		}

		_optAssetTypeFilter.Visible = true;
		_optAssetTypeFilter.AddItem(TranslationServer.Translate("All Types"), 0);
		_optAssetTypeFilter.SetItemMetadata(0, "");

		int selectedIndex = PopulateAssetTypeFilterDropdown(validTypes);

		if (selectedIndex == 0 && !string.IsNullOrEmpty(_selectedAssetTypeFilter))
		{
			_selectedAssetTypeFilter = null;
		}

		_optAssetTypeFilter.Selected = selectedIndex;
	}

	private void OnDirectoryFilterChanged(long index)
	{
		int idx = (int)index;
		if (idx <= 0 || _optDirectoryFilter == null)
		{
			_selectedDirectoryFilter = null;
			_selectedMapNameFilter = null;
			_selectedMapVersionFilter = null;
		}
		else
		{
			string meta = _optDirectoryFilter.GetItemMetadata(idx).AsString();
			if (meta.StartsWith("map:"))
			{
				string payload = meta.Substring(4);
				string[] parts = payload.Split('|');
				_selectedDirectoryFilter = null;
				_selectedMapNameFilter = parts[0];
				_selectedMapVersionFilter = parts.Length > 1 ? parts[1] : "latest";
			}
			else if (meta.StartsWith("dir:"))
			{
				_selectedDirectoryFilter = meta.Substring(4);
				_selectedMapNameFilter = null;
				_selectedMapVersionFilter = null;
			}
			else
			{
				_selectedDirectoryFilter = null;
				_selectedMapNameFilter = null;
				_selectedMapVersionFilter = null;
			}
		}

		RefreshSearchResults();
	}

	private void OnAddFolderPressed()
	{
		var err = DisplayServer.FileDialogShow(
			TranslationServer.Translate("Select Folder to Index"),
			PathUtils.GetProjectRoot(),
			"",
			false,
			DisplayServer.FileDialogMode.OpenDir,
			Array.Empty<string>(),
			Callable.From((bool status, string[] selectedPaths, int selectedFilterIndex) =>
			{
				if (status && selectedPaths.Length > 0)
				{
					string folderPath = selectedPaths[0];
					GameContext.AssetIndexService.AddDirectory(folderPath);
					RefreshFolderChips();
					RefreshSearchResults();
				}
			})
		);

		if (err != Error.Ok)
		{
			Hud?.ShowFeedback(TranslationServer.Translate("Failed to show folder dialog"));
		}
	}
}
