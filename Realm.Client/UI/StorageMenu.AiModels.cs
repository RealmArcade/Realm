using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Services;
using static Godot.Control;

namespace Realm.Client.UI;

public partial class StorageMenu
{
	private static DownloadedMapInfo CreateAiGenerationStorageInfo(AiGenerationStorageInfo storageInfo)
	{
		long totalSizeBytes = storageInfo.TotalSizeBytes;
		var version = new DownloadedMapVersionInfo
		{
			Version = "AI Models",
			DirectoryPath = AiGenerationStorageService.StorageDirectory,
			TotalSizeBytes = totalSizeBytes,
			FormattedSize = MapStorageService.FormatBytes(totalSizeBytes),
			LastModified = storageInfo.LastModified
		};

		return new DownloadedMapInfo
		{
			Title = "Editor: AI Generation Models",
			Author = "Realm",
			Genre = "AI Generation Storage",
			Tags = new List<string> { "AI", "Models" },
			IsAiGenerationStorage = true,
			Versions = new List<DownloadedMapVersionInfo> { version }
		};
	}

	private PanelContainer CreateAiGenerationStorageRow(DownloadedMapInfo map, DownloadedMapVersionInfo version)
	{
		var panel = new PanelContainer();
		panel.Name = "AiGenerationStoragePanel_PanelContainer";
		panel.AddThemeStyleboxOverride("panel", CreateVersionRowStyle());
		panel.CustomMinimumSize = new Vector2(0, 52);
		panel.MouseFilter = MouseFilterEnum.Pass;

		var hbox = new HBoxContainer();
		hbox.Name = "Hbox_HBoxContainer";
		hbox.AddThemeConstantOverride("separation", 12);
		hbox.MouseFilter = MouseFilterEnum.Pass;
		panel.AddChild(hbox);

		var infoVBox = UIStyle.CreateInfoColumn();
		infoVBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		infoVBox.Alignment = BoxContainer.AlignmentMode.Center;
		infoVBox.AddThemeConstantOverride("separation", 2);
		infoVBox.MouseFilter = MouseFilterEnum.Ignore;
		hbox.AddChild(infoVBox);

		var pathLabel = new Label();
		pathLabel.Name = "PathLabel_Label";
		pathLabel.Text = version.DirectoryPath;
		pathLabel.TooltipText = version.DirectoryPath;
		pathLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		pathLabel.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		pathLabel.AddThemeFontSizeOverride("font_size", 14);
		pathLabel.MouseFilter = MouseFilterEnum.Ignore;
		infoVBox.AddChild(pathLabel);

		var detailsLabel = new Label();
		detailsLabel.Name = "DetailsLabel_Label";
		LocalizedText.Bind(detailsLabel, () => string.Format(
			TranslationServer.Translate("Size: {0}  •  Modified: {1}"),
			version.FormattedSize,
			version.LastModified.ToString("yyyy-MM-dd HH:mm")));
		detailsLabel.AddThemeColorOverride("font_color", new Color(0.75f, 0.75f, 0.8f));
		detailsLabel.AddThemeFontSizeOverride("font_size", 11);
		detailsLabel.MouseFilter = MouseFilterEnum.Ignore;
		infoVBox.AddChild(detailsLabel);

		var uninstallButton = new Button();
		uninstallButton.Name = "UninstallBtn_Button";
		uninstallButton.AddThemeConstantOverride("icon_max_width", 24);
		uninstallButton.CustomMinimumSize = new Vector2(140, 36);
		uninstallButton.SizeFlagsVertical = SizeFlags.ShrinkCenter;
		UIStyle.ApplyButtonText(uninstallButton, TranslationServer.Translate("UNINSTALL"), 12);
		ApplyWorkshopUninstallStyle(uninstallButton);
		uninstallButton.TooltipText = TranslationServer.Translate("Delete all downloaded AI models, runtimes, Python environments, and workflow sessions");
		uninstallButton.FocusMode = FocusModeEnum.None;
		uninstallButton.MouseFilter = MouseFilterEnum.Stop;
		uninstallButton.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();
		uninstallButton.Pressed += () =>
		{
			GameContext.UserInterface?.PlayClickSound();
			RequestUninstallAiGenerationStorage(map, version, uninstallButton);
		};
		hbox.AddChild(uninstallButton);

		return panel;
	}

	private void RequestUninstallAiGenerationStorage(DownloadedMapInfo map, DownloadedMapVersionInfo version, Button uninstallButton)
	{
		string confirmMessage = string.Format(
			TranslationServer.Translate("Uninstall Editor: AI Generation Models?\n\nThis permanently deletes all downloaded AI models, runtimes, Python environments, and workflow sessions from:\n{0}"),
			version.DirectoryPath);

		GameContext.UserInterface?.ShowConfirmationDialog(
			confirmMessage,
			onConfirm: () => UninstallAiGenerationStorageAsync(map, version, uninstallButton),
			confirmText: TranslationServer.Translate("UNINSTALL"),
			cancelText: TranslationServer.Translate("CANCEL"),
			titleOverride: TranslationServer.Translate("UNINSTALL AI GENERATION MODELS"),
			destructiveConfirm: true);
	}

	private async void UninstallAiGenerationStorageAsync(DownloadedMapInfo map, DownloadedMapVersionInfo version, Button uninstallButton)
	{
		if (GodotObject.IsInstanceValid(uninstallButton))
		{
			uninstallButton.Disabled = true;
			UIStyle.ApplyButtonText(uninstallButton, TranslationServer.Translate("UNINSTALLING..."), 12);
			ApplyWorkshopUninstallStyle(uninstallButton);
		}

		AiGenerationStorageDeleteResult result = await Task.Run(AiGenerationStorageService.DeleteStorage);

		if (!GodotObject.IsInstanceValid(this)) return;

		if (result.Success)
		{
			RefreshDownloadedMaps();
			return;
		}

		if (GodotObject.IsInstanceValid(uninstallButton))
		{
			uninstallButton.Disabled = false;
			UIStyle.ApplyButtonText(uninstallButton, TranslationServer.Translate("UNINSTALL"), 12);
			ApplyWorkshopUninstallStyle(uninstallButton);
		}

		GameContext.UserInterface?.ShowPopupMessage(
			TranslationServer.Translate("UNINSTALL FAILED"),
			string.Format(TranslationServer.Translate("Could not delete AI generation storage: {0}"), result.Error ?? TranslationServer.Translate("Unknown error.")));
	}
}
