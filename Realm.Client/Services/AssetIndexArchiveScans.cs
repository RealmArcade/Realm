using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using LiteDB;
using Realm.Client.Network;
using Realm.Shared.Distribution;

namespace Realm.Client.Services;

public static class AssetIndexArchiveScans
{
	public static void ScanAll(
		Func<AssetIndexTarget> globalTarget,
		Func<AssetIndexTarget> localGeneratedTarget,
		Action<MapManifest, string, bool> registerManifest,
		object syncLock,
		IProgress<AssetIndexProgressUpdate>? progress)
	{
		var referencedCasPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		ScanGlobalManifests(globalTarget, referencedCasPaths, progress);
		CleanupOrphanedCasData(globalTarget(), syncLock, referencedCasPaths);
		ScanLocalGeneratedManifest(localGeneratedTarget, syncLock, progress);
		ScanP2PManifests(registerManifest, progress);
	}

	private static void ScanLocalGeneratedManifest(Func<AssetIndexTarget> localGeneratedTarget, object syncLock, IProgress<AssetIndexProgressUpdate>? progress)
	{
		try
		{
			string manifestPath = Path.Combine(MapAssetManager.LocalGeneratedArchiveDirectory, "manifest.json");
			if (!File.Exists(manifestPath)) return;

			var manifest = MapManifest.LoadFromFile(manifestPath);
			if (manifest?.Files == null || manifest.Files.Count == 0) return;

			progress?.Report(new AssetIndexProgressUpdate(0.84, string.Format(TranslationServer.Translate("Indexing local generated assets..."))));
			AssetIndexTarget target = localGeneratedTarget();
			var paths = AssetIndexManifestRegistration.Register(target, manifest, manifestPath, isP2P: false);
			var referencedPaths = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
			lock (syncLock)
			{
				var orphanedAssets = target.Assets.Find(Query.EQ("DirectoryPath", target.StorageDirectory))
					.Where(a => !referencedPaths.Contains(a.FilePath) || !File.Exists(a.FilePath))
					.Select(a => (BsonValue)a.Id)
					.ToArray();
				if (orphanedAssets.Length > 0)
				{
					target.Assets.DeleteMany(Query.In("_id", orphanedAssets));
				}

				target.Database.Checkpoint();
			}
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[AssetIndexService] ScanLocalGeneratedManifest error: {ex.Message}");
		}
	}

	private static void ScanGlobalManifests(Func<AssetIndexTarget> globalTarget, HashSet<string> referencedCasPaths, IProgress<AssetIndexProgressUpdate>? progress)
	{
		if (!Directory.Exists(MapAssetManager.GlobalArchiveDirectory)) return;

		var manifestFiles = Directory.GetFiles(MapAssetManager.GlobalArchiveDirectory, "manifest.json", SearchOption.AllDirectories);
		for (int i = 0; i < manifestFiles.Length; i++)
		{
			ProcessGlobalManifestFile(globalTarget, manifestFiles[i], i, manifestFiles.Length, referencedCasPaths, progress);
		}
	}

	private static void ProcessGlobalManifestFile(Func<AssetIndexTarget> globalTarget, string file, int index, int total, HashSet<string> referencedCasPaths, IProgress<AssetIndexProgressUpdate>? progress)
	{
		try
		{
			var manifest = MapManifest.LoadFromFile(file);
			if (manifest?.Files == null || manifest.Files.Count == 0) return;

			string mapName = !string.IsNullOrWhiteSpace(manifest.MapName) ? manifest.MapName : Path.GetFileName(Path.GetDirectoryName(file)) ?? "Map";
			double pct = 0.20 + 0.65 * ((double)index / Math.Max(1, total));
			progress?.Report(new AssetIndexProgressUpdate(pct, string.Format(TranslationServer.Translate("Indexing manifest {0}/{1}: {2}..."), index + 1, total, mapName)));

			var paths = AssetIndexManifestRegistration.Register(globalTarget(), manifest, file, isP2P: false);
			foreach (var p in paths)
			{
				referencedCasPaths.Add(p);
			}
		}
		catch
		{
		}
	}

	private static void CleanupOrphanedCasData(AssetIndexTarget target, object syncLock, HashSet<string> referencedCasPaths)
	{
		lock (syncLock)
		{
			var orphanedCasAssets = target.Assets.Find(Query.EQ("DirectoryPath", target.StorageDirectory))
				.Where(a => !referencedCasPaths.Contains(a.FilePath) || !File.Exists(a.FilePath))
				.Select(a => (BsonValue)a.Id)
				.ToArray();

			if (orphanedCasAssets.Length > 0)
			{
				target.Assets.DeleteMany(Query.In("_id", orphanedCasAssets));
			}

			var orphanedPackages = target.Packages.FindAll()
				.Where(p => !p.IsP2P && (string.IsNullOrWhiteSpace(p.ManifestPath) || !File.Exists(p.ManifestPath)))
				.Select(p => (BsonValue)p.Id)
				.ToArray();

			if (orphanedPackages.Length > 0)
			{
				target.Packages.DeleteMany(Query.In("_id", orphanedPackages));
			}

			target.Database.Checkpoint();
		}
	}

	private static void ScanP2PManifests(Action<MapManifest, string, bool> registerManifest, IProgress<AssetIndexProgressUpdate>? progress)
	{
		if (!Directory.Exists(MapAssetManager.P2PArchiveDirectory)) return;

		var p2pManifestFiles = Directory.GetFiles(MapAssetManager.P2PArchiveDirectory, "manifest.json", SearchOption.AllDirectories);
		for (int j = 0; j < p2pManifestFiles.Length; j++)
		{
			ProcessP2PManifestFile(registerManifest, p2pManifestFiles[j], j, p2pManifestFiles.Length, progress);
		}
	}

	private static void ProcessP2PManifestFile(Action<MapManifest, string, bool> registerManifest, string file, int index, int total, IProgress<AssetIndexProgressUpdate>? progress)
	{
		try
		{
			var manifest = MapManifest.LoadFromFile(file);
			if (manifest?.Files == null || manifest.Files.Count == 0) return;

			double pct = 0.85 + 0.12 * ((double)index / Math.Max(1, total));
			progress?.Report(new AssetIndexProgressUpdate(pct, string.Format(TranslationServer.Translate("Indexing P2P archive {0}/{1}..."), index + 1, total)));
			registerManifest(manifest, file, true);
		}
		catch
		{
		}
	}
}
