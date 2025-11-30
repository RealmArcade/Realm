using System;
using System.Collections.Generic;
using System.IO;
using Realm.Client.Core;
using Realm.Client.Utils;

namespace Realm.Client.Services;

public static class PropModelPathResolver
{
	private static readonly Dictionary<string, string> ResolvedPathCache = new(StringComparer.OrdinalIgnoreCase);

	public static string Resolve(string propId)
	{
		if (string.IsNullOrEmpty(propId))
			return string.Empty;

		if (ResolvedPathCache.TryGetValue(propId, out var cachedPath))
			return cachedPath;

		string resolved = ResolveUncached(propId);
		ResolvedPathCache[propId] = resolved;
		return resolved;
	}

	public static string ResolveRegistered(string assetKey)
	{
		if (string.IsNullOrEmpty(assetKey))
			return string.Empty;

		string? targetModel = FindRegistryModelPath(assetKey, Path.GetFileNameWithoutExtension(assetKey));
		if (!string.IsNullOrEmpty(targetModel))
		{
			string? resolvedPath = ModelCache.ResolveModelPath(targetModel);
			if (!string.IsNullOrEmpty(resolvedPath) && (resolvedPath.StartsWith("res://") || File.Exists(resolvedPath)))
			{
				return resolvedPath;
			}

			return targetModel;
		}

		return ResolveKeyAsModelPath(assetKey);
	}

	private static string ResolveKeyAsModelPath(string assetKey)
	{
		string? resolvedPath = ModelCache.ResolveModelPath(assetKey);
		if (!string.IsNullOrEmpty(resolvedPath) && (resolvedPath.StartsWith("res://") || File.Exists(resolvedPath)))
		{
			return resolvedPath;
		}

		return string.Empty;
	}

	public static void Invalidate(string propId)
	{
		if (string.IsNullOrEmpty(propId)) return;
		ResolvedPathCache.Remove(propId);
	}

	public static void Clear()
	{
		ResolvedPathCache.Clear();
	}

	private static string ResolveUncached(string propId)
	{
		string cleanId = Path.GetFileNameWithoutExtension(propId);
		string targetModel = FindRegistryModelPath(propId, cleanId) ?? propId;

		if (string.IsNullOrEmpty(targetModel))
			return string.Empty;

		string? resolvedPath = ModelCache.ResolveModelPath(targetModel);
		if (!string.IsNullOrEmpty(resolvedPath) && (resolvedPath.StartsWith("res://") || File.Exists(resolvedPath)))
		{
			return resolvedPath;
		}

		return targetModel;
	}

	private static string? FindRegistryModelPath(string propId, string cleanId)
	{
		var registry = GameContext.RegistryService;
		if (registry == null) return null;

		if (registry.Placeables.Find(propId)?.ModelPath is { Length: > 0 } modelPath) return modelPath;
		if (!string.IsNullOrEmpty(cleanId) && registry.Placeables.Find(cleanId)?.ModelPath is { Length: > 0 } cleanModelPath) return cleanModelPath;

		return null;
	}
}
