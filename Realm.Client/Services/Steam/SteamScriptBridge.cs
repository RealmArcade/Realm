using System;
using System.Collections.Generic;
using System.IO;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Client.Services;
using Realm.Shared.Network;
using Realm.Shared.Steam;

namespace Realm.Client.Services.Steam;

public static class SteamScriptBridge
{
	public static void Apply(in PresentationMessage message)
	{
		PresentationKind kind = (PresentationKind)message.Kind;
		if (!IsSteamRequest(kind)) return;

		if (GameContext.PerspectiveFilter.IsSpectating) return;
		if (message.PlayerIndex <= 0 || message.PlayerIndex != GameContext.PerspectiveFilter.ControlledPlayerIndex) return;

		SteamService steam = GameContext.Steam;
		if (!steam.IsAvailable) return;

		string mapSlug = CurrentMapSlug();

		switch (kind)
		{
			case PresentationKind.SteamAchievementUnlocked:
				steam.UnlockAchievement(SteamScriptNames.ForMap(mapSlug, message.Key));
				break;

			case PresentationKind.SteamAchievementProgress:
				steam.IndicateAchievementProgress(SteamScriptNames.ForMap(mapSlug, message.Key), message.Count, message.SecondCount);
				break;

			case PresentationKind.SteamStatIntSet:
				steam.SetStatInt(SteamScriptNames.ForMap(mapSlug, message.Key), message.Count);
				break;

			case PresentationKind.SteamStatIntAdd:
				steam.AddStatInt(SteamScriptNames.ForMap(mapSlug, message.Key), message.Count);
				break;

			case PresentationKind.SteamStatFloatSet:
				steam.SetStatFloat(SteamScriptNames.ForMap(mapSlug, message.Key), message.Value);
				break;

			case PresentationKind.SteamCloudFilesRequested:
				UploadCloudFiles(steam, mapSlug, message.Handle);
				break;

			case PresentationKind.SteamCloudFileWritten:
				steam.WriteCloudFile(mapSlug, message.Key, message.Text);
				break;

			case PresentationKind.SteamCloudFileDeleted:
				steam.DeleteCloudFile(mapSlug, message.Key);
				break;
		}
	}

	public static bool IsSteamRequest(PresentationKind kind)
	{
		return kind is PresentationKind.SteamAchievementUnlocked
			or PresentationKind.SteamAchievementProgress
			or PresentationKind.SteamStatIntSet
			or PresentationKind.SteamStatIntAdd
			or PresentationKind.SteamStatFloatSet
			or PresentationKind.SteamCloudFilesRequested
			or PresentationKind.SteamCloudFileWritten
			or PresentationKind.SteamCloudFileDeleted;
	}

	private static void UploadCloudFiles(SteamService steam, string mapSlug, int requestId)
	{
		(bool available, List<(string Name, string Content)> files) = steam.ReadCloudFiles(mapSlug);

		var uploadFiles = new SteamCloudUploadFile[files.Count];
		for (int index = 0; index < files.Count; index++)
		{
			uploadFiles[index] = new SteamCloudUploadFile
			{
				Name = files[index].Name,
				Content = files[index].Content
			};
		}

		var upload = new SteamCloudUpload
		{
			RequestId = requestId,
			CloudAvailable = available,
			Files = uploadFiles
		};

		GameContext.ServerSession?.SendSteamCloudUpload(upload);
	}

	private static string CurrentMapSlug()
	{
		string? matchMapName = GameContext.Lobby?.ActiveMapName;
		if (!string.IsNullOrWhiteSpace(matchMapName)) return Path.GetFileNameWithoutExtension(matchMapName.Replace('\\', '/'));

		string directory = GameContext.MapStorageService.CurrentMapDirectory;
		return string.IsNullOrWhiteSpace(directory) ? string.Empty : Path.GetFileName(directory.Replace('\\', '/').TrimEnd('/'));
	}
}
