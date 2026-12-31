using Godot;
using Realm.Client.Services.ModelOptimization;

namespace Realm.Client.UI.MapEditor;

public static class ModelPreviewFraming
{
	public static void ApplyLod0Only(Node root)
	{
		if (root == null) return;
		GltfDocumentExtensionMsftLod.ApplyLod0Only(root);
	}

	public const float DefaultYawDegrees = 45.0f;
	public const float DefaultPitchDegrees = 25.0f;
	public const float MinimumCameraDistance = 0.02f;
	public const float MaximumCameraDistance = 500.0f;
	public const float DefaultFallbackDistance = 3.0f;
	private const float FitMargin = 1.04f;
	private const float MinimumBoundsExtent = 0.001f;

	public static Aabb ComputeVisibleBounds(Node root)
	{
		Aabb totalBounds = new Aabb();
		bool hasBounds = false;
		CollectNodeBounds(root, Transform3D.Identity, ref totalBounds, ref hasBounds);
		return hasBounds ? totalBounds : new Aabb(Vector3.Zero, Vector3.Zero);
	}

	public static bool HasUsableBounds(Aabb bounds)
	{
		return bounds.Size.LengthSquared() > MinimumBoundsExtent * MinimumBoundsExtent;
	}

	public static Vector3 ComputeFramedCenter(Aabb bounds)
	{
		return bounds.Position + bounds.Size * 0.5f;
	}

	public static float ComputeCameraDistance(Aabb bounds, float verticalFovDegrees, float aspectRatio)
	{
		return ComputeCameraDistance(
			bounds,
			verticalFovDegrees,
			aspectRatio,
			Mathf.DegToRad(DefaultYawDegrees),
			Mathf.DegToRad(DefaultPitchDegrees)
		);
	}

	public static float ComputeCameraDistance(
		Aabb bounds,
		float verticalFovDegrees,
		float aspectRatio,
		float yawRadians,
		float pitchRadians)
	{
		if (!HasUsableBounds(bounds))
		{
			return DefaultFallbackDistance;
		}

		float safeVerticalFov = Mathf.Clamp(verticalFovDegrees, 1.0f, 179.0f);
		float tanHalfVerticalFov = Mathf.Tan(Mathf.DegToRad(safeVerticalFov) * 0.5f);
		float safeAspectRatio = aspectRatio > 0.01f ? aspectRatio : 1.0f;
		float tanHalfHorizontalFov = tanHalfVerticalFov * safeAspectRatio;

		Vector3 eyeDirection = ComputeCameraOffset(1.0f, yawRadians, pitchRadians).Normalized();
		Vector3 upHint = Mathf.Abs(eyeDirection.Dot(Vector3.Up)) > 0.99f ? Vector3.Forward : Vector3.Up;
		Vector3 right = upHint.Cross(eyeDirection).Normalized();
		Vector3 up = eyeDirection.Cross(right).Normalized();

		Vector3 halfExtents = bounds.Size * 0.5f;
		float requiredDistance = 0.0f;
		for (int xSign = -1; xSign <= 1; xSign += 2)
		{
			for (int ySign = -1; ySign <= 1; ySign += 2)
			{
				for (int zSign = -1; zSign <= 1; zSign += 2)
				{
					Vector3 cornerOffset = new Vector3(
						halfExtents.X * xSign,
						halfExtents.Y * ySign,
						halfExtents.Z * zSign
					);
					float horizontalExtent = Mathf.Abs(cornerOffset.Dot(right));
					float verticalExtent = Mathf.Abs(cornerOffset.Dot(up));
					float depthExtent = Mathf.Max(
						horizontalExtent / tanHalfHorizontalFov,
						verticalExtent / tanHalfVerticalFov
					);
					float candidateDistance = cornerOffset.Dot(eyeDirection) + depthExtent;
					if (candidateDistance > requiredDistance)
					{
						requiredDistance = candidateDistance;
					}
				}
			}
		}

		return Mathf.Clamp(requiredDistance * FitMargin, MinimumCameraDistance, MaximumCameraDistance);
	}

	public static Vector3 ComputeCameraOffset(float distance, float yawRadians, float pitchRadians)
	{
		float cosPitch = Mathf.Cos(pitchRadians);
		return new Vector3(
			distance * cosPitch * Mathf.Sin(yawRadians),
			distance * Mathf.Sin(pitchRadians),
			distance * cosPitch * Mathf.Cos(yawRadians)
		);
	}

	public static Vector3 ComputeFramedEyePosition(Vector3 center, float distance)
	{
		return ComputeFramedEyePosition(
			center,
			distance,
			Mathf.DegToRad(DefaultYawDegrees),
			Mathf.DegToRad(DefaultPitchDegrees)
		);
	}

	public static Vector3 ComputeFramedEyePosition(Vector3 center, float distance, float yawRadians, float pitchRadians)
	{
		return center + ComputeCameraOffset(distance, yawRadians, pitchRadians);
	}

	private static void CollectNodeBounds(Node node, Transform3D parentTransform, ref Aabb totalBounds, ref bool hasBounds)
	{
		Transform3D nodeTransform = parentTransform;
		if (node is Node3D node3D)
		{
			nodeTransform = parentTransform * node3D.Transform;
		}

		if (node is VisualInstance3D visualInstance && node is not Decal && visualInstance.Visible)
		{
			Aabb localBounds = visualInstance.GetAabb();
			if (localBounds.Size.LengthSquared() > MinimumBoundsExtent * MinimumBoundsExtent)
			{
				Aabb transformedBounds = nodeTransform * localBounds;
				totalBounds = hasBounds ? totalBounds.Merge(transformedBounds) : transformedBounds;
				hasBounds = true;
			}
		}

		int childCount = node.GetChildCount();
		for (int i = 0; i < childCount; i++)
		{
			CollectNodeBounds(node.GetChild(i), nodeTransform, ref totalBounds, ref hasBounds);
		}
	}
}
