using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using NSec.Cryptography;
using Realm.Client.Network;
using Realm.Client.Utils;
using Realm.Shared;
using Realm.Shared.Distribution;
using Realm.Shared.Metadata;
using Realm.Shared.Services;

namespace Realm.Client.Services.Publishing;

public static class PublishPackageBuilder
{
	public readonly record struct Package(
		string ManifestJsonContent,
		string ManifestBlake3,
		string ManifestSigBase64,
		string PubKeyBase64,
		List<string> ReferencedHashes,
		Dictionary<string, string> HashToRelativePath);

	public static async Task<Package> BuildAsync(
		string workspace, string metadataPath, string mapTitle, string mapVersion, string authorName,
		Key authorshipKey, bool isTestVersion, Func<Task> prepareMetadataAsync)
	{
		string pubKeyBase64 = Convert.ToBase64String(authorshipKey.PublicKey.Export(KeyBlobFormat.RawPublicKey));

		MapWorkspaceService.NormalizeMetadataTextureEntries(workspace);

		if (File.Exists(metadataPath))
		{
			try
			{
				MapMetadata metadata = GameContext.MetadataService.LoadMetadata(metadataPath);
				metadata.EngineVersion = RealmVersion.GameBinaryVersion;
				GameContext.MetadataService.SaveMetadata(metadataPath, metadata);
			}
			catch
			{
			}

			GameContext.EditorService.LastMetadataSyncTime = GameContext.EditorService.GetLastWriteTimeSafe(metadataPath);
		}


		MapAssetHelper.SyncManifestWithWorkspace(workspace);

		await prepareMetadataAsync();

		MapAssetHelper.SyncManifestWithWorkspace(workspace);
		MapArchiveHelper.SyncManifestReferences(workspace);

		var manifest = MapFileService.LoadManifest(workspace);
		manifest.MapName = mapTitle;
		manifest.Author = authorName;
		manifest.Version = mapVersion;
		manifest.Attribution_SourceMap = GameContext.MapAttributionService.CollectSortedSourceMapNames(workspace).ToList();
		manifest.IsTestVersion = isTestVersion;
		string manifestJsonPath = Path.Combine(workspace, "manifest.json");
		string manifestSigBase64 = MapFileService.SaveSignedManifest(workspace, manifest, authorshipKey, pubKeyBase64);
		string manifestJsonContent = File.ReadAllText(manifestJsonPath);

		byte[] manifestBytes = File.ReadAllBytes(manifestJsonPath);
		string manifestBlake3 = RealmMetadataHelper.ComputeBlake3(manifestBytes, ".json");
		string manifestHash = $"{manifestBlake3}.json";

		MapAssetManager.Storage.StoreAsset(manifestBytes, ".json", null, pubKeyBase64, manifestSigBase64, precomputedBlake3: manifestBlake3);

		byte[]? referencesBytes = MapArchiveHelper.GetReferencesDistributionBytes(workspace);
		var hashToRelativePath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (var pair in manifest.Files)
		{
			string norm = ContentAddressableStorage.NormalizeBlake3Hash(pair.Value);
			hashToRelativePath[norm] = pair.Key;
			hashToRelativePath[pair.Value] = pair.Key;

			string? localPath = manifest.ResolveFileOnDisk(workspace, pair.Key);
			if (!string.IsNullOrEmpty(localPath) && File.Exists(localPath))
			{
				string normalizedKey = pair.Key.Replace('\\', '/').TrimStart('/');
				bool isReferences = referencesBytes != null && string.Equals(normalizedKey, MapReferences.FileName, StringComparison.OrdinalIgnoreCase);
				byte[] fileBytes = isReferences ? referencesBytes! : File.ReadAllBytes(localPath);
				string ext = Path.GetExtension(localPath).ToLowerInvariant();
				MapAssetManager.Storage.StoreAsset(fileBytes, ext, null, pubKeyBase64, null, precomputedBlake3: norm);
			}
		}

		hashToRelativePath[manifestBlake3] = "manifest.json";
		hashToRelativePath[manifestHash] = "manifest.json";
		hashToRelativePath["manifest.json"] = "manifest.json";
		hashToRelativePath[MapFileService.ManifestSignatureFileName] = MapFileService.ManifestSignatureFileName;

		if (File.Exists(metadataPath))
		{
			byte[] metaBytes = File.ReadAllBytes(metadataPath);
			string metaBlake3 = RealmMetadataHelper.ComputeBlake3(metaBytes, ".json");
			string metaNorm = ContentAddressableStorage.NormalizeBlake3Hash(metaBlake3);
			string metaAssetKey = $"{metaBlake3}.json";

			hashToRelativePath[metaBlake3] = "metadata.json";
			hashToRelativePath[metaNorm] = "metadata.json";
			hashToRelativePath[metaAssetKey] = "metadata.json";
			hashToRelativePath["metadata.json"] = "metadata.json";
			MapAssetManager.Storage.StoreAsset(metaBytes, ".json", null, pubKeyBase64, null, precomputedBlake3: metaNorm);
		}

		return new Package(
			manifestJsonContent,
			manifestBlake3,
			manifestSigBase64,
			pubKeyBase64,
			manifest.Files.Values.ToList(),
			hashToRelativePath);
	}
}
