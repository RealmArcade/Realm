using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Client.Services;
using Realm.Client.Utils;
using Realm.EditorAPI;
using Realm.Shared.Distribution;
using Realm.Shared.Metadata;
using Realm.Shared.Services;

namespace Realm.Client.UI.MapEditor;

[GlobalClass]
public partial class AssetVariationsDialog : FloatingDialogBase
{
	public AssetVariationsDialog() { }

	private class AlternateEntry
	{
		public string Blake3 = string.Empty;
		public string FileName = string.Empty;
		public string FilePath = string.Empty;
		public string Category = string.Empty;
		public IndexedAsset IndexedAsset = null!;
		public TextureRect Thumbnail = null!;
	}

	private readonly List<ReferencedMapAsset> _sourceAssets = new();
	private readonly List<AlternateEntry> _alternates = new();
	private readonly List<(string NormalizedPath, TextureRect Rect)> _thumbnailTargets = new();

	private OptionButton _optSourceAsset = null!;
	private TextureRect _sourcePreview = null!;
	private Label _lblSourceInfo = null!;
	private Label _lblAlternatesHeader = null!;
	private ScrollContainer _alternatesScroll = null!;
	private GridContainer _alternatesGrid = null!;
	private Label _lblEmptyState = null!;
	private Button _btnReplaceAsset = null!;
	private ButtonGroup _alternateGroup = null!;
	private ReferencedMapAsset? _selectedSource;
	private AlternateEntry? _selectedAlternate;
	private string _sourcePreviewPath = string.Empty;
	private string _workspacePath = string.Empty;

	public AssetVariationsDialog(MapEditorHUD hud)
		: base(hud, TranslationServer.Translate("Asset Variations"), new Vector2(820, 640))
	{
		BuildControls();
		SetFooterCloseOnly();
		AssetThumbnailProvider.ThumbnailGenerated += OnThumbnailGenerated;
	}

	public override void _ExitTree()
	{
		AssetThumbnailProvider.ThumbnailGenerated -= OnThumbnailGenerated;
		base._ExitTree();
	}

	public override void OpenDialog()
	{
		base.OpenDialog();
		RefreshSources();
	}

	private void BuildControls()
	{
		var sourceRow = new HBoxContainer();
		sourceRow.Name = "SourceRow_HBoxContainer";
		sourceRow.AddThemeConstantOverride("separation", 12);

		var sourceInfoVBox = new VBoxContainer();
		sourceInfoVBox.Name = "SourceInfoVBox_VBoxContainer";
		sourceInfoVBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		sourceInfoVBox.AddThemeConstantOverride("separation", 6);
		sourceRow.AddChild(sourceInfoVBox);

		var lblSourceTitle = new Label();
		lblSourceTitle.Name = "LblSourceTitle_Label";
		lblSourceTitle.Text = TranslationServer.Translate("SOURCE ASSET");
		lblSourceTitle.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		lblSourceTitle.AddThemeFontSizeOverride("font_size", 11);
		sourceInfoVBox.AddChild(lblSourceTitle);

		_optSourceAsset = new OptionButton();
		_optSourceAsset.Name = "OptSourceAsset_OptionButton";
		_optSourceAsset.CustomMinimumSize = new Vector2(360, 28);
		_optSourceAsset.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_optSourceAsset.AddThemeFontSizeOverride("font_size", 11);
		_optSourceAsset.FocusMode = FocusModeEnum.None;
		_optSourceAsset.ItemSelected += OnSourceSelected;
		sourceInfoVBox.AddChild(_optSourceAsset);

		_lblSourceInfo = new Label();
		_lblSourceInfo.Name = "LblSourceInfo_Label";
		_lblSourceInfo.Text = string.Empty;
		_lblSourceInfo.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblSourceInfo.AddThemeFontSizeOverride("font_size", 10);
		_lblSourceInfo.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		sourceInfoVBox.AddChild(_lblSourceInfo);

		var previewPanel = new PanelContainer();
		previewPanel.Name = "SourcePreviewPanel_PanelContainer";
		previewPanel.CustomMinimumSize = new Vector2(132, 132);
		previewPanel.AddThemeStyleboxOverride("panel", UIStyle.CreateCardPlate(
			new Color(0.08f, 0.09f, 0.11f, 0.95f), new Color(0.25f, 0.23f, 0.20f, 0.8f), 1, 4, 6, 6, 6, 6));
		sourceRow.AddChild(previewPanel);

		_sourcePreview = new TextureRect();
		_sourcePreview.Name = "SourcePreview_TextureRect";
		_sourcePreview.CustomMinimumSize = new Vector2(120, 120);
		_sourcePreview.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
		_sourcePreview.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
		previewPanel.AddChild(_sourcePreview);

		BodyContainer.AddChild(sourceRow);

		_lblAlternatesHeader = new Label();
		_lblAlternatesHeader.Name = "LblAlternatesHeader_Label";
		_lblAlternatesHeader.Text = TranslationServer.Translate("ALTERNATES");
		_lblAlternatesHeader.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		_lblAlternatesHeader.AddThemeFontSizeOverride("font_size", 11);
		BodyContainer.AddChild(_lblAlternatesHeader);

		var gridPanel = new PanelContainer();
		gridPanel.Name = "AlternatesPanel_PanelContainer";
		gridPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
		gridPanel.CustomMinimumSize = new Vector2(0, 320);
		gridPanel.AddThemeStyleboxOverride("panel", UIStyle.CreateLightInnerPanel());
		BodyContainer.AddChild(gridPanel);

		_alternatesScroll = new ScrollContainer();
		_alternatesScroll.Name = "AlternatesScroll_ScrollContainer";
		_alternatesScroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_alternatesScroll.SizeFlagsVertical = SizeFlags.ExpandFill;
		_alternatesScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
		gridPanel.AddChild(_alternatesScroll);

		_alternatesGrid = new GridContainer();
		_alternatesGrid.Name = "AlternatesGrid_GridContainer";
		_alternatesGrid.Columns = 4;
		_alternatesGrid.AddThemeConstantOverride("h_separation", 10);
		_alternatesGrid.AddThemeConstantOverride("v_separation", 10);
		_alternatesGrid.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_alternatesScroll.AddChild(_alternatesGrid);

		_lblEmptyState = new Label();
		_lblEmptyState.Name = "EmptyState_Label";
		_lblEmptyState.Text = TranslationServer.Translate("No generated alternates found for the selected asset.");
		_lblEmptyState.HorizontalAlignment = HorizontalAlignment.Center;
		_lblEmptyState.VerticalAlignment = VerticalAlignment.Center;
		_lblEmptyState.AutowrapMode = TextServer.AutowrapMode.Word;
		_lblEmptyState.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_lblEmptyState.SizeFlagsVertical = SizeFlags.ExpandFill;
		_lblEmptyState.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		_lblEmptyState.AddThemeFontSizeOverride("font_size", 11);
		_lblEmptyState.Visible = false;
		gridPanel.AddChild(_lblEmptyState);

		_btnReplaceAsset = new Button();
		_btnReplaceAsset.Name = "BtnReplaceAsset_Button";
		_btnReplaceAsset.Set("icon_max_width", 0);
		_btnReplaceAsset.Text = TranslationServer.Translate("Replace Asset");
		_btnReplaceAsset.CustomMinimumSize = new Vector2(140, 30);
		_btnReplaceAsset.FocusMode = FocusModeEnum.None;
		_btnReplaceAsset.MouseDefaultCursorShape = CursorShape.PointingHand;
		_btnReplaceAsset.TooltipText = TranslationServer.Translate("Import the selected alternate into the map, update metadata.json references and remove the old asset from manifest.json");
		_btnReplaceAsset.AddThemeFontSizeOverride("font_size", 11);
		_btnReplaceAsset.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		UIStyle.ApplyButtonStyleBoxesClearingFocus(_btnReplaceAsset);
		_btnReplaceAsset.Disabled = true;
		_btnReplaceAsset.Pressed += OnReplaceAssetPressed;
		FooterHBox.AddChild(_btnReplaceAsset);
	}

	private string ResolveWorkspacePath()
	{
		if (!string.IsNullOrWhiteSpace(GameContext.EditorService._editingDirectory))
		{
			return GameContext.EditorService._editingDirectory;
		}

		return MapWorkspaceService.GetActiveWorkspacePath();
	}

	private void RefreshSources()
	{
		_workspacePath = ResolveWorkspacePath() ?? string.Empty;
		_sourceAssets.Clear();
		_selectedSource = null;
		_selectedAlternate = null;
		_optSourceAsset.Clear();
		ClearAlternates();

		if (string.IsNullOrWhiteSpace(_workspacePath) || !Directory.Exists(_workspacePath))
		{
			_lblSourceInfo.Text = TranslationServer.Translate("No map workspace is open.");
			_sourcePreview.Texture = null;
			_sourcePreviewPath = string.Empty;
			_lblEmptyState.Visible = true;
			_btnReplaceAsset.Disabled = true;
			return;
		}

		AlternateAssetBlake3Cluster cluster = AlternateAiAssetGenerationStore.GetBlake3Cluster();
		Dictionary<string, ReferencedMapAsset> referencedAssets = MapAssetReferenceService.CollectReferencedMapAssets(_workspacePath);
		foreach (ReferencedMapAsset asset in referencedAssets.Values.OrderBy(asset => asset.FileName, StringComparer.OrdinalIgnoreCase))
		{
			if (!cluster.Contains(asset.Blake3)) continue;
			_sourceAssets.Add(asset);
		}

		if (_sourceAssets.Count == 0)
		{
			_lblSourceInfo.Text = TranslationServer.Translate("No map assets have generated alternates yet.");
			_sourcePreview.Texture = null;
			_sourcePreviewPath = string.Empty;
			_lblEmptyState.Visible = true;
			_btnReplaceAsset.Disabled = true;
			return;
		}

		for (int index = 0; index < _sourceAssets.Count; index++)
		{
			ReferencedMapAsset asset = _sourceAssets[index];
			_optSourceAsset.AddItem($"{asset.FileName} ({asset.Category})", index);
		}

		_optSourceAsset.Select(0);
		ApplySelectedSource(0);
	}

	private void OnSourceSelected(long index)
	{
		ApplySelectedSource((int)index);
	}

	private void ApplySelectedSource(int index)
	{
		if (index < 0 || index >= _sourceAssets.Count) return;
		_selectedSource = _sourceAssets[index];
		_selectedAlternate = null;
		_btnReplaceAsset.Disabled = true;
		_lblSourceInfo.Text = $"{TranslationServer.Translate("BLAKE3")}: {_selectedSource.Blake3}";
		UpdateSourcePreview();
		PopulateAlternates(_selectedSource);
	}

	private void UpdateSourcePreview()
	{
		_sourcePreviewPath = string.Empty;
		_sourcePreview.Texture = null;
		if (_selectedSource == null || string.IsNullOrWhiteSpace(_selectedSource.FilePath) || !File.Exists(_selectedSource.FilePath)) return;
		IndexedAsset indexed = CreateIndexedAsset(_selectedSource.FilePath, _selectedSource.FileName, _selectedSource.Blake3, _selectedSource.Category);
		_sourcePreviewPath = AssetThumbnailProvider.NormalizePath(_selectedSource.FilePath);
		_sourcePreview.Texture = AssetThumbnailProvider.GetThumbnail(indexed, isHighPriority: true);
	}

	private void PopulateAlternates(ReferencedMapAsset source)
	{
		ClearAlternates();
		AlternateAssetBlake3Cluster cluster = AlternateAiAssetGenerationStore.GetBlake3Cluster();
		IReadOnlyList<string> correlated = cluster.FindCorrelated(source.Blake3);
		_alternateGroup = new ButtonGroup();
		int cellIndex = 0;
		foreach (string blake3 in correlated)
		{
			(string libraryFileName, string libraryCategory) = LocalGeneratedAssetLibrary.FindManifestEntryByHash(blake3);
			if (string.IsNullOrWhiteSpace(libraryFileName)) continue;
			string? filePath = MapAssetManager.LocalGeneratedStorage.FindAssetFilePath(blake3);
			if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) continue;
			string category = !string.IsNullOrWhiteSpace(libraryCategory) ? libraryCategory : source.Category;
			string extension = Path.GetExtension(filePath).ToLowerInvariant();
			string fileName = Path.GetFileName(filePath);
			IndexedAsset indexed = CreateIndexedAsset(filePath, fileName, blake3, category);

			var cellButton = new Button
			{
				Name = $"AlternateCell_{cellIndex}_Button",
				ToggleMode = true,
				ButtonGroup = _alternateGroup,
				CustomMinimumSize = new Vector2(176, 176),
				FocusMode = FocusModeEnum.None,
				MouseDefaultCursorShape = CursorShape.PointingHand,
				TooltipText = $"{fileName}\n{blake3}",
				ClipContents = true
			};
			cellButton.Set("icon_max_width", 0);
			UIStyle.ApplyButtonStyleBoxesClearingFocus(cellButton);

			var cellMargin = new MarginContainer();
			cellMargin.Name = "AlternateCellMargin_MarginContainer";
			cellMargin.SetAnchorsPreset(LayoutPreset.FullRect);
			cellMargin.MouseFilter = MouseFilterEnum.Ignore;
			cellMargin.AddThemeConstantOverride("margin_left", 6);
			cellMargin.AddThemeConstantOverride("margin_right", 6);
			cellMargin.AddThemeConstantOverride("margin_top", 6);
			cellMargin.AddThemeConstantOverride("margin_bottom", 6);
			cellButton.AddChild(cellMargin);

			var cellVBox = new VBoxContainer();
			cellVBox.Name = "AlternateCellVBox_VBoxContainer";
			cellVBox.MouseFilter = MouseFilterEnum.Ignore;
			cellVBox.AddThemeConstantOverride("separation", 4);
			cellMargin.AddChild(cellVBox);

			var thumbnail = new TextureRect();
			thumbnail.Name = "AlternateThumbnail_TextureRect";
			thumbnail.CustomMinimumSize = new Vector2(150, 124);
			thumbnail.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			thumbnail.SizeFlagsVertical = SizeFlags.ExpandFill;
			thumbnail.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
			thumbnail.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
			thumbnail.MouseFilter = MouseFilterEnum.Ignore;
			thumbnail.Texture = AssetThumbnailProvider.GetThumbnail(indexed, isHighPriority: true);
			cellVBox.AddChild(thumbnail);

			var nameLabel = new Label();
			nameLabel.Name = "AlternateFileName_Label";
			nameLabel.Text = fileName;
			nameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
			nameLabel.ClipText = true;
			nameLabel.HorizontalAlignment = HorizontalAlignment.Center;
			nameLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			nameLabel.AddThemeFontSizeOverride("font_size", 10);
			nameLabel.AddThemeColorOverride("font_color", UIStyle.ColorCyanGlow);
			nameLabel.MouseFilter = MouseFilterEnum.Ignore;
			cellVBox.AddChild(nameLabel);

			var entry = new AlternateEntry
			{
				Blake3 = blake3,
				FileName = fileName,
				FilePath = filePath,
				Category = category,
				IndexedAsset = indexed,
				Thumbnail = thumbnail
			};
			cellButton.Toggled += pressed =>
			{
				if (!pressed) return;
				_selectedAlternate = entry;
				_btnReplaceAsset.Disabled = false;
			};
			_alternatesGrid.AddChild(cellButton);
			_alternates.Add(entry);
			_thumbnailTargets.Add((AssetThumbnailProvider.NormalizePath(filePath), thumbnail));
			cellIndex++;
		}

		_lblEmptyState.Visible = _alternates.Count == 0;
		_lblAlternatesHeader.Text = string.Format(TranslationServer.Translate("ALTERNATES ({0})"), _alternates.Count);
	}

	private void ClearAlternates()
	{
		_thumbnailTargets.Clear();
		_alternates.Clear();
		_alternateGroup = null!;
		foreach (Node child in _alternatesGrid.GetChildren())
		{
			child.QueueFree();
		}
	}

	private static IndexedAsset CreateIndexedAsset(string filePath, string fileName, string blake3, string category)
	{
		string extension = Path.GetExtension(filePath).ToLowerInvariant();
		AssetType? assetType = RealmMetadataHelper.NormalizeAssetType(category);
		return new IndexedAsset
		{
			FilePath = filePath,
			FileName = fileName,
			Extension = extension,
			DirectoryPath = Path.GetDirectoryName(filePath) ?? string.Empty,
			Blake3 = blake3,
			AssetType = assetType
		};
	}

	private void OnThumbnailGenerated(string filePath, Texture2D texture)
	{
		string normalized = AssetThumbnailProvider.NormalizePath(filePath);
		if (_sourcePreviewPath.Length > 0 && string.Equals(_sourcePreviewPath, normalized, StringComparison.OrdinalIgnoreCase) && GodotObject.IsInstanceValid(_sourcePreview))
		{
			_sourcePreview.Texture = texture;
		}

		for (int index = 0; index < _thumbnailTargets.Count; index++)
		{
			(string targetPath, TextureRect rect) = _thumbnailTargets[index];
			if (!string.Equals(targetPath, normalized, StringComparison.OrdinalIgnoreCase)) continue;
			if (!GodotObject.IsInstanceValid(rect)) continue;
			rect.Texture = texture;
		}
	}

	private void OnReplaceAssetPressed()
	{
		if (_selectedSource == null || _selectedAlternate == null || string.IsNullOrWhiteSpace(_workspacePath)) return;
		if (!File.Exists(_selectedAlternate.FilePath))
		{
			Hud?.ShowFeedback(TranslationServer.Translate("The selected alternate asset file was not found."));
			return;
		}

		try
		{
			string oldFilePath = _selectedSource.FilePath;
			string oldFileName = _selectedSource.FileName;
			string category = string.IsNullOrWhiteSpace(_selectedSource.Category) ? _selectedAlternate.Category : _selectedSource.Category;
			string subFolder = MapAssetHelper.GetSubFolderForCategoryKey(category);
			string destinationDirectory = Path.Combine(_workspacePath, "Assets", subFolder);
			Directory.CreateDirectory(destinationDirectory);

			string extension = Path.GetExtension(_selectedAlternate.FilePath);
			string newFileName = _selectedAlternate.FileName;
			if (string.IsNullOrWhiteSpace(newFileName)) newFileName = $"{_selectedAlternate.Blake3}{extension}";
			if (string.Equals(newFileName, oldFileName, StringComparison.OrdinalIgnoreCase))
			{
				newFileName = $"{Path.GetFileNameWithoutExtension(oldFileName)}_{_selectedAlternate.Blake3[..8]}{extension}";
			}

			string destinationPath = Path.Combine(destinationDirectory, newFileName);
			if (File.Exists(destinationPath) && !string.Equals(Path.GetFullPath(destinationPath), Path.GetFullPath(_selectedAlternate.FilePath), StringComparison.OrdinalIgnoreCase))
			{
				newFileName = $"{Path.GetFileNameWithoutExtension(oldFileName)}_{_selectedAlternate.Blake3[..8]}{extension}";
				destinationPath = Path.Combine(destinationDirectory, newFileName);
				int suffix = 1;
				while (File.Exists(destinationPath) && !string.Equals(Path.GetFullPath(destinationPath), Path.GetFullPath(oldFilePath), StringComparison.OrdinalIgnoreCase))
				{
					newFileName = $"{Path.GetFileNameWithoutExtension(oldFileName)}_{_selectedAlternate.Blake3[..8]}_{suffix}{extension}";
					destinationPath = Path.Combine(destinationDirectory, newFileName);
					suffix++;
				}
			}

			if (!string.Equals(Path.GetFullPath(destinationPath), Path.GetFullPath(_selectedAlternate.FilePath), StringComparison.OrdinalIgnoreCase))
			{
				File.Copy(_selectedAlternate.FilePath, destinationPath, overwrite: true);
			}

			byte[] destinationBytes = File.ReadAllBytes(destinationPath);
			string newHash = ContentAddressableStorage.NormalizeBlake3Hash(RealmMetadataHelper.ComputeBlake3(destinationBytes, extension.ToLowerInvariant()));

			MapMetadata metadata = MapFileService.LoadMetadata(_workspacePath);
			MapAssetReferenceService.ReplaceAssetReferences(metadata, oldFileName, newFileName);
			MapFileService.SaveMetadata(_workspacePath, metadata);

			MapAssetHelper.UpdateManifestAsset(_workspacePath, category, newFileName, newHash);
			MapAssetHelper.RemoveManifestAsset(_workspacePath, _selectedSource.Category, oldFileName);

			if (!string.Equals(Path.GetFullPath(oldFilePath), Path.GetFullPath(destinationPath), StringComparison.OrdinalIgnoreCase) && File.Exists(oldFilePath))
			{
				File.Delete(oldFilePath);
			}

			GameContext.AssetIndexService?.RescanAllDirectories();
			Hud?.ReadMetadataAndRefreshTextures();
			Hud?.RefreshAllInspectors();
			Hud?.ShowFeedback(string.Format(TranslationServer.Translate("Replaced '{0}' with '{1}'."), oldFileName, newFileName));
			RefreshSources();
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[AssetVariationsDialog] Failed to replace asset: {exception}");
			Hud?.ShowFeedback(string.Format(TranslationServer.Translate("Failed to replace asset: {0}"), exception.Message));
		}
	}
}
