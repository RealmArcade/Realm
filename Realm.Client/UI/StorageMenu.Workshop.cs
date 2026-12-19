using System;
using Godot;
using Realm.Client.Services;
using Realm.Client.Services.Steam;

namespace Realm.Client.UI;

public partial class StorageMenu
{
	private static void ApplyWorkshopUninstallStyle(Button button)
	{
		button.AddThemeStyleboxOverride("normal", CreateDeleteButtonStyle(false));
		button.AddThemeStyleboxOverride("hover", CreateDeleteButtonStyle(true));
		button.AddThemeStyleboxOverride("pressed", CreateDeleteButtonStyle(false));
		button.AddThemeStyleboxOverride("disabled", CreateDeleteButtonStyle(false));
		button.AddThemeColorOverride("font_color", new Color(1.0f, 0.4f, 0.4f));
		button.AddThemeColorOverride("font_hover_color", new Color(1.0f, 0.6f, 0.6f));
		button.AddThemeColorOverride("font_pressed_color", new Color(1.0f, 0.4f, 0.4f));
		button.AddThemeColorOverride("font_disabled_color", new Color(0.65f, 0.45f, 0.45f));
	}

	private void RequestUninstallWorkshopMap(DownloadedMapInfo map, DownloadedMapVersionInfo version, Button uninstallButton)
	{
		if (version.WorkshopPublishedFileId == 0) return;

		string confirmMessage = string.Format(
			TranslationServer.Translate("Uninstall {0}? Steam will remove the subscription and its local files from disk."),
			map.Title);

		GameContext.UserInterface?.ShowConfirmationDialog(
			confirmMessage,
			onConfirm: () => UninstallWorkshopMapAsync(map, version, uninstallButton),
			confirmText: TranslationServer.Translate("UNINSTALL"),
			cancelText: TranslationServer.Translate("CANCEL"),
			titleOverride: TranslationServer.Translate("UNINSTALL WORKSHOP MAP"),
			destructiveConfirm: true);
	}

	private async void UninstallWorkshopMapAsync(DownloadedMapInfo map, DownloadedMapVersionInfo version, Button uninstallButton)
	{
		ulong publishedFileId = version.WorkshopPublishedFileId;
		if (publishedFileId == 0) return;

		if (GodotObject.IsInstanceValid(uninstallButton))
		{
			uninstallButton.Disabled = true;
			UIStyle.ApplyButtonText(uninstallButton, "UNINSTALLING...", 12);
			ApplyWorkshopUninstallStyle(uninstallButton);
		}

		bool removed = false;
		try
		{
			removed = await SteamWorkshopService.UninstallAsync(publishedFileId);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[StorageMenu] Uninstalling Workshop item {publishedFileId} failed: {exception}");
		}

		if (!GodotObject.IsInstanceValid(this)) return;

		if (removed)
		{
			RefreshDownloadedMaps();
			return;
		}

		if (GodotObject.IsInstanceValid(uninstallButton))
		{
			uninstallButton.Disabled = false;
			UIStyle.ApplyButtonText(uninstallButton, "UNINSTALL", 12);
			ApplyWorkshopUninstallStyle(uninstallButton);
		}

		GameContext.UserInterface?.ShowPopupMessage(
			TranslationServer.Translate("UNINSTALL FAILED"),
			string.Format(TranslationServer.Translate("Steam could not remove {0}. Try again from the Steam client."), map.Title));
	}
}
