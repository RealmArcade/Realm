using System;
using Godot;
using Realm.Client.Utils;
using Realm.Shared;

namespace Realm.Client.Services;

public static class ModelImportNormalization
{
	public const float CanonicalSizeMeters = GlbSizeNormalizer.DefaultTargetSizeMeters;

	public static float GetTargetWorldSizeMeters(string? category)
	{
		string normalized = (category ?? string.Empty).Trim().ToLowerInvariant();
		return normalized switch
		{
			"resource" or "resources" => 5.5f,
			"building" or "buildings" => 3.0f,
			"prop" or "props" => 2.5f,
			"character" or "characters" or "unit" or "units" => 2.0f,
			"item" or "items" or "attachment" or "attachments" or "weapon" or "weapons" or "projectile" or "projectiles" => 2.0f,
			_ => CanonicalSizeMeters
		};
	}

	public static float GetDefaultScale(float normalizedLargestExtentMeters, string? category)
	{
		float target = GetTargetWorldSizeMeters(category);
		if (!float.IsFinite(normalizedLargestExtentMeters) || normalizedLargestExtentMeters <= 0.0001f)
		{
			return RoundScale(target / CanonicalSizeMeters);
		}

		return RoundScale(target / normalizedLargestExtentMeters);
	}

	public static (float DefaultScale, float CollisionRadius) CalculateDefaultPlacement(string modelFullPath, string? category)
	{
		float fallbackScale = RoundScale(GetTargetWorldSizeMeters(category) / CanonicalSizeMeters);
		if (string.IsNullOrWhiteSpace(modelFullPath) || !ModelCache.TryMeasureModelAabb(modelFullPath, out Vector3 boundsMin, out Vector3 boundsMax))
		{
			return (fallbackScale, 0f);
		}

		float largestExtent = MathF.Max(boundsMax.X - boundsMin.X, MathF.Max(boundsMax.Y - boundsMin.Y, boundsMax.Z - boundsMin.Z));
		if (!float.IsFinite(largestExtent) || largestExtent <= 0.0001f)
		{
			return (fallbackScale, 0f);
		}

		float defaultScale = GetDefaultScale(largestExtent, category);
		float collisionRadius = ModelCache.CalculateHorizontalRadius(boundsMin, boundsMax) * defaultScale;
		if (!float.IsFinite(collisionRadius) || collisionRadius <= 0.0001f)
		{
			return (defaultScale, 0f);
		}

		return (defaultScale, (float)Math.Round(collisionRadius, 2));
	}

	private static float RoundScale(float scale)
	{
		if (!float.IsFinite(scale) || scale <= 0f) return 1f;
		return (float)Math.Round(scale, 4);
	}
}
