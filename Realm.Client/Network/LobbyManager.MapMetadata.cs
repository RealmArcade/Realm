using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.UI;
using Realm.Client.Utils;
using Realm.Shared;
using Realm.Shared.Distribution;
using Realm.Shared.Maps;
using Realm.Shared.Metadata;
using Realm.Shared.Network;
using Realm.Shared.Services;
using Environment = System.Environment;
using FileAccess = System.IO.FileAccess;

namespace Realm.Client.Network;
public partial class LobbyManager
{
	private (string Version, string Signature, string PublicKey, string MapHash, long SizeBytes) GetMapMetadataInfo(string mapPathName, string mapDisplayName, string? explicitVersion)
	{
		string mapVersion = "1.0.0";
		if (!string.IsNullOrWhiteSpace(explicitVersion))
		{
			mapVersion = explicitVersion.Trim();
		}

		string signature = "";
		string publicKey = "";
		string mapHash = "";

		try
		{
			string? manifestPath = MapAssetManager.FindManifestPath(mapPathName, mapVersion);
			if (manifestPath == null)
			{
				manifestPath = MapAssetManager.FindManifestPath(mapDisplayName, mapVersion);
			}

			if (manifestPath != null)
			{
				TryReadManifestMetadata(manifestPath, ref mapVersion, out signature, out publicKey, out mapHash);
			}
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[LobbyManager] Failed to read map signature metadata: {ex.Message}");
		}

		long mapSizeBytes = MapAssetManager.GetMapTotalSizeBytes(mapPathName, mapVersion);
		if (mapSizeBytes <= 0)
		{
			mapSizeBytes = MapAssetManager.GetMapTotalSizeBytes(mapDisplayName, mapVersion);
		}

		return (mapVersion, signature, publicKey, mapHash, mapSizeBytes);
	}

	private void TryReadManifestMetadata(string manifestPath, ref string mapVersion, out string signature, out string publicKey, out string mapHash)
	{
		signature = "";
		publicKey = "";
		mapHash = "";

		if (!File.Exists(manifestPath))
		{
			return;
		}

		MapManifest manifest = MapFileService.LoadManifest(manifestPath);
		if (!string.IsNullOrWhiteSpace(manifest.Version))
		{
			mapVersion = manifest.Version;
		}

		string? mapDirectory = Path.GetDirectoryName(manifestPath);
		if (string.IsNullOrEmpty(mapDirectory))
		{
			return;
		}

		string metadataPath = Path.Combine(mapDirectory, "metadata.json");
		if (!File.Exists(metadataPath))
		{
			return;
		}

		MapMetadata metadata = MapFileService.LoadMetadata(metadataPath);
		signature = metadata.Signature ?? "";
		publicKey = metadata.AuthorKey ?? "";

		if (string.IsNullOrEmpty(signature) || string.IsNullOrEmpty(publicKey))
		{
			return;
		}

		byte[] mapBytes = File.ReadAllBytes(manifestPath);
		string mapBlake3 = RealmMetadataHelper.ComputeBlake3(mapBytes, ".json");
		mapHash = $"{mapBlake3}.json";
	}
}
