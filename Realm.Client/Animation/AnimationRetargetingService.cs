using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Client.Services;
using Realm.Ecs.Services;
using Realm.Shared.Animation;
using GAnimation = Godot.Animation;

namespace Realm.Client.Animation;

public static class AnimationRetargetingService
{
	private static readonly Dictionary<string, AnimationLibrary> InMemoryRetargetedLibraries = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, RealmAnimationData> CachedRanimData = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, string> GodotPathCasingCache = new(StringComparer.OrdinalIgnoreCase);

	public static void ClearCache()
	{
		InMemoryRetargetedLibraries.Clear();
		CachedRanimData.Clear();
		GodotPathCasingCache.Clear();
	}

	public static RealmAnimationData? GetOrLoadRanimData(string filePath)
	{
		if (string.IsNullOrEmpty(filePath)) return null;

		string? resolvedPath = MatchGodotPathCasing(filePath);
		if (resolvedPath == null) return null;

		if (CachedRanimData.TryGetValue(resolvedPath, out var cached))
		{
			return cached;
		}

		try
		{
			RealmAnimationData? data = null;
			if (filePath.StartsWith("res://", StringComparison.OrdinalIgnoreCase) ||
			    filePath.StartsWith("user://", StringComparison.OrdinalIgnoreCase))
			{
				if (Godot.FileAccess.FileExists(filePath))
				{
					byte[] bytes = Godot.FileAccess.GetFileAsBytes(filePath);
					if (bytes != null && bytes.Length > 0)
					{
						data = RealmAnimationSerializer.Deserialize(bytes);
					}
				}
			}
			else if (File.Exists(filePath))
			{
				data = RealmAnimationSerializer.LoadFromFile(filePath);
			}
			else if (Godot.FileAccess.FileExists(filePath))
			{
				byte[] bytes = Godot.FileAccess.GetFileAsBytes(filePath);
				if (bytes != null && bytes.Length > 0)
				{
					data = RealmAnimationSerializer.Deserialize(bytes);
				}
			}

			if (data != null)
			{
				CachedRanimData[resolvedPath] = data;
			}

			return data;
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[AnimationRetargetingService] Failed to load RANIM from '{filePath}': {ex.Message}");
			return null;
		}
	}

	public static string? ResolveAnimationFilePath(string animName, string? unitId = null)
	{
		return MatchGodotPathCasing(ResolveUncasedAnimationFilePath(animName, unitId));
	}

	private static string? MatchGodotPathCasing(string? path)
	{
		if (string.IsNullOrEmpty(path)) return path;
		if (!path.StartsWith("res://", StringComparison.OrdinalIgnoreCase) &&
		    !path.StartsWith("user://", StringComparison.OrdinalIgnoreCase))
		{
			return path;
		}

		if (GodotPathCasingCache.TryGetValue(path, out string? cached)) return cached;

		string resolved = path;
		string directory = path.GetBaseDir();
		string fileName = path.GetFile();

		using (DirAccess dir = DirAccess.Open(directory))
		{
			if (dir != null)
			{
				foreach (string candidate in dir.GetFiles())
				{
					if (!string.Equals(candidate, fileName, StringComparison.OrdinalIgnoreCase)) continue;

					resolved = directory.EndsWith("/", StringComparison.Ordinal) ? $"{directory}{candidate}" : $"{directory}/{candidate}";
					break;
				}
			}
		}

		GodotPathCasingCache[path] = resolved;
		return resolved;
	}

	private static string? ResolveUncasedAnimationFilePath(string animName, string? unitId)
	{
		if (string.IsNullOrEmpty(animName)) return null;
		if (File.Exists(animName)) return animName;

		if (animName.StartsWith("res://", StringComparison.OrdinalIgnoreCase) || animName.StartsWith("user://", StringComparison.OrdinalIgnoreCase))
		{
			if (Godot.FileAccess.FileExists(animName)) return animName;
			string globalized = ProjectSettings.GlobalizePath(animName);
			if (File.Exists(globalized)) return globalized;
		}

		string directRes = $"res://{animName.TrimStart('/')}";
		if (Godot.FileAccess.FileExists(directRes)) return directRes;

		var candidateNames = BuildCandidateNames(animName, unitId);

		string? workspaceResult = TryResolveInWorkspace(candidateNames);
		if (!string.IsNullOrEmpty(workspaceResult)) return workspaceResult;

		string? mapResult = TryResolveInActiveMap(candidateNames);
		if (!string.IsNullOrEmpty(mapResult)) return mapResult;

		string resDir = ProjectSettings.GlobalizePath("res://");
		foreach (var candName in candidateNames)
		{
			string resPath = $"res://Assets/animations/{candName}";
			if (Godot.FileAccess.FileExists(resPath)) return resPath;

			string p = Path.Combine(resDir, "Assets", "animations", candName);
			if (File.Exists(p)) return p;
		}

		return null;
	}

	private static List<string> BuildCandidateNames(string animName, string? unitId)
	{
		var candidateNames = new List<string>();
		string cleanName = animName.ToLowerInvariant();
		if (!cleanName.EndsWith(".ranim")) cleanName += ".ranim";

		if (!string.IsNullOrEmpty(unitId))
		{
			string uClean = unitId.ToLowerInvariant();
			candidateNames.Add($"{uClean}_{cleanName}");
			candidateNames.Add($"{unitId}_{animName}");
		}

		candidateNames.Add(animName);

		if (!animName.EndsWith(".ranim", StringComparison.OrdinalIgnoreCase))
		{
			candidateNames.Add($"{animName}.ranim");
		}

		candidateNames.Add(cleanName);
		return candidateNames;
	}

	private static string? TryResolveInWorkspace(List<string> candidateNames)
	{
		string wsPath = !string.IsNullOrEmpty(MapWorkspaceService.GetActiveWorkspacePath())
			? MapWorkspaceService.GetActiveWorkspacePath()
			: GameContext.EditorService._editingDirectory;

		if (string.IsNullOrEmpty(wsPath)) return null;

		foreach (var candName in candidateNames)
		{
			string p = Path.Combine(wsPath, "Assets", "animations", candName);
			if (File.Exists(p)) return p;

			string directP = Path.Combine(wsPath, candName);
			if (File.Exists(directP)) return directP;
		}

		return null;
	}

	private static string? TryResolveInActiveMap(List<string> candidateNames)
	{
		string? activeMap = null;
		if (GameContext.Host != null)
		{
			activeMap = GameContext.Simulation.ActiveMapName;
		}

		if (string.IsNullOrEmpty(activeMap) && GameContext.Lobby != null)
		{
			activeMap = GameContext.Lobby.ActiveMapName;
		}

		if (string.IsNullOrEmpty(activeMap)) return null;

		string? result = TryResolveInDirectory(activeMap, candidateNames);
		if (result != null) return result;

		string? currentMapDir = null;
		if (GameContext.Host != null)
		{
			currentMapDir = GameContext.MapStorageService.CurrentMapDirectory;
		}

		result = TryResolveInDirectory(currentMapDir, candidateNames);
		if (result != null) return result;

		string mapDir = ProjectSettings.GlobalizePath($"user://maps/{activeMap}");
		result = TryResolveInDirectory(mapDir, candidateNames);
		if (result != null) return result;

		string resMapDir = $"res://Maps/{activeMap}";
		return TryResolveInDirectory(resMapDir, candidateNames);
	}

	private static string? TryResolveInDirectory(string? directory, List<string> candidateNames)
	{
		if (string.IsNullOrEmpty(directory)) return null;

		if (directory.StartsWith("res://", StringComparison.OrdinalIgnoreCase) || directory.StartsWith("user://", StringComparison.OrdinalIgnoreCase))
		{
			foreach (var candName in candidateNames)
			{
				string p = $"{directory.TrimEnd('/')}/Assets/animations/{candName}";
				if (Godot.FileAccess.FileExists(p)) return p;

				string directP = $"{directory.TrimEnd('/')}/{candName}";
				if (Godot.FileAccess.FileExists(directP)) return directP;
			}

			return null;
		}

		if (!Directory.Exists(directory)) return null;

		foreach (var candName in candidateNames)
		{
			string p = Path.Combine(directory, "Assets", "animations", candName);
			if (File.Exists(p)) return p;

			string directP = Path.Combine(directory, candName);
			if (File.Exists(directP)) return directP;
		}

		return null;
	}

	public static AnimationPlayer? FindOrCreateAnimationPlayer(Node? modelRoot)
	{
		if (modelRoot == null) return null;
		if (modelRoot is AnimationPlayer existingPlayer) return existingPlayer;

		var player = FindAnimationPlayerRecursive(modelRoot);
		if (player != null) return player;

		player = new AnimationPlayer();
		player.Name = "AnimationPlayer";
		modelRoot.AddChild(player);
		player.Owner = modelRoot;
		return player;
	}

	private static AnimationPlayer? FindAnimationPlayerRecursive(Node? node)
	{
		if (node == null) return null;
		if (node is AnimationPlayer ap) return ap;

		int childCount = node.GetChildCount();
		for (int i = 0; i < childCount; i++)
		{
			var found = FindAnimationPlayerRecursive(node.GetChild(i));
			if (found != null) return found;
		}

		return null;
	}

	public static bool IsCompatibleRig(RealmAnimationData animData, Skeleton3D skeleton)
	{
		if (animData == null || skeleton == null) return false;
		if (animData.RigKind != RealmAnimationRigKind.Creature) return true;
		if (string.IsNullOrEmpty(animData.SkeletonSignature)) return true;
		return RealmSkeletonSignature.Matches(animData.SkeletonSignature, RealmAnimationRigBuilder.ComputeSignature(skeleton));
	}

	public static GAnimation? RetargetAnimation(
		RealmAnimationData animData,
		Skeleton3D targetSkeleton,
		NodePath skeletonRelativePath,
		string? animationName = null)
	{
		if (animData == null || targetSkeleton == null) return null;
		if (!IsCompatibleRig(animData, targetSkeleton)) return null;

		var godotAnim = CreateBaseAnimation(animData);
		string skelPathStr = GetSkeletonPathString(targetSkeleton, skeletonRelativePath);
		bool isDeath = !string.IsNullOrEmpty(animationName) && animationName.StartsWith("Death", StringComparison.OrdinalIgnoreCase);

		if (animData.RigKind != RealmAnimationRigKind.Humanoid || !RealmAnimationRigBuilder.IsHumanoidSkeleton(targetSkeleton))
		{
			return RetargetCreatureAnimation(godotAnim, animData, targetSkeleton, skelPathStr, isDeath) ? godotAnim : null;
		}

		var boneMap = targetSkeleton.BuildSkeletonBoneMap();
		var retargeter = new HumanoidAnimationRetargeter(animData, targetSkeleton, boneMap);
		float hipHeightRatio = retargeter.ComputeHipHeightRatio();
		Vector3 hipRestOrigin = boneMap.TryGetValue(HumanoidBone.Hips, out int hipBoneIndex)
			? targetSkeleton.GetBoneRest(hipBoneIndex).Origin
			: Vector3.Zero;
		var rotationPoseCache = new Dictionary<float, Quaternion[]>();

		foreach (var track in animData.Tracks)
		{
			ProcessTrack(godotAnim, track, targetSkeleton, boneMap, skelPathStr, isDeath, animData, hipHeightRatio, hipRestOrigin, retargeter, rotationPoseCache);
		}

		return godotAnim;
	}

	private static GAnimation CreateBaseAnimation(RealmAnimationData animData)
	{
		var godotAnim = new GAnimation();
		godotAnim.Length = animData.Duration > 0f ? animData.Duration : 1.0f;
		godotAnim.LoopMode = animData.LoopMode switch
		{
			RealmAnimationLoopMode.Linear => GAnimation.LoopModeEnum.Linear,
			RealmAnimationLoopMode.PingPong => GAnimation.LoopModeEnum.Pingpong,
			_ => GAnimation.LoopModeEnum.None
		};
		godotAnim.Step = animData.FrameRate > 0f ? 1.0f / animData.FrameRate : 1.0f / 30.0f;
		return godotAnim;
	}

	private static string GetSkeletonPathString(Skeleton3D targetSkeleton, NodePath skeletonRelativePath)
	{
		string skelPathStr = skeletonRelativePath.ToString();
		if (string.IsNullOrEmpty(skelPathStr) || skelPathStr == ".")
		{
			skelPathStr = targetSkeleton.Name;
		}

		return skelPathStr;
	}

	private static void ProcessTrack(
		GAnimation godotAnim,
		RealmAnimationBoneTrack track,
		Skeleton3D targetSkeleton,
		Dictionary<HumanoidBone, int> boneMap,
		string skelPathStr,
		bool isDeath,
		RealmAnimationData animData,
		float hipHeightRatio,
		Vector3 hipRestOrigin,
		HumanoidAnimationRetargeter retargeter,
		Dictionary<float, Quaternion[]> rotationPoseCache)
	{
		if (track == null || string.IsNullOrEmpty(track.BoneName)) return;

		if (!ResolveTargetBone(track, targetSkeleton, boneMap, out var canonicalBone, out int targetBoneIndex, out string targetBoneName))
		{
			return;
		}

		NodePath boneTrackPath = new NodePath($"{skelPathStr}:{targetBoneName}");
		bool isHips = canonicalBone == HumanoidBone.Hips;

		if (isHips)
		{
			ProcessPositionTrack(godotAnim, track, boneTrackPath, isDeath, animData, hipHeightRatio, hipRestOrigin);
		}

		if (canonicalBone.HasValue && retargeter.HasSourceRotationTrack(canonicalBone.Value))
		{
			ProcessRetargetedRotationTrack(godotAnim, track, boneTrackPath, targetBoneIndex, retargeter, rotationPoseCache);
		}
		else
		{
			ProcessRotationTrack(godotAnim, track, boneTrackPath);
		}

		ProcessScaleTrack(godotAnim, track, boneTrackPath);
	}

	private static bool ResolveTargetBone(
		RealmAnimationBoneTrack track,
		Skeleton3D targetSkeleton,
		Dictionary<HumanoidBone, int> boneMap,
		out HumanoidBone? canonicalBone,
		out int targetBoneIndex,
		out string targetBoneName)
	{
		canonicalBone = null;
		targetBoneIndex = -1;
		targetBoneName = string.Empty;

		if (HumanoidBoneMapper.TryMapToCanonical(track.BoneName, out HumanoidBone mappedCanonical))
		{
			if (boneMap.TryGetValue(mappedCanonical, out int mappedIdx))
			{
				canonicalBone = mappedCanonical;
				targetBoneIndex = mappedIdx;
				targetBoneName = targetSkeleton.GetBoneName(mappedIdx);
				return !string.IsNullOrEmpty(targetBoneName);
			}
		}

		targetBoneIndex = targetSkeleton.FindBone(track.BoneName);
		if (targetBoneIndex >= 0)
		{
			targetBoneName = targetSkeleton.GetBoneName(targetBoneIndex);
		}

		return targetBoneIndex >= 0 && !string.IsNullOrEmpty(targetBoneName);
	}

	private static void ProcessPositionTrack(GAnimation godotAnim, RealmAnimationBoneTrack track, NodePath boneTrackPath, bool isDeath, RealmAnimationData animData, float hipHeightRatio, Vector3 hipRestOrigin)
	{
		if (track.PositionKeys == null || track.PositionKeys.Length == 0) return;

		int posTrackIdx = godotAnim.AddTrack(GAnimation.TrackType.Position3D);
		godotAnim.TrackSetPath(posTrackIdx, boneTrackPath);
		godotAnim.TrackSetInterpolationType(posTrackIdx, GAnimation.InterpolationType.Linear);

		var firstKey = track.PositionKeys[0];
		var lastKey = track.PositionKeys[^1];

		float driftX = (!isDeath && track.PositionKeys.Length > 1) ? (lastKey.X - firstKey.X) : 0f;
		float driftZ = (!isDeath && track.PositionKeys.Length > 1) ? (lastKey.Z - firstKey.Z) : 0f;

		float totalDuration = lastKey.Time - firstKey.Time;
		if (totalDuration <= 0f && animData.Duration > 0f)
		{
			totalDuration = animData.Duration;
		}

		InsertPositionKeys(godotAnim, track, posTrackIdx, totalDuration, firstKey, driftX, driftZ, hipHeightRatio, hipRestOrigin);
	}

	private static void InsertPositionKeys(
		GAnimation godotAnim,
		RealmAnimationBoneTrack track,
		int posTrackIdx,
		float totalDuration,
		RealmKeyframeVector3 firstKey,
		float driftX,
		float driftZ,
		float hipHeightRatio,
		Vector3 hipRestOrigin)
	{
		var basePos = track.PositionKeys[0];

		foreach (var key in track.PositionKeys)
		{
			float progress = totalDuration > 0.0001f ? Math.Clamp((key.Time - firstKey.Time) / totalDuration, 0f, 1f) : 0f;

			float localX = (key.X - basePos.X) - driftX * progress;
			float localZ = (key.Z - basePos.Z) - driftZ * progress;

			float dx = localX * hipHeightRatio;
			float dy = (key.Y - basePos.Y) * hipHeightRatio;
			float dz = localZ * hipHeightRatio;

			godotAnim.PositionTrackInsertKey(posTrackIdx, key.Time, new Vector3(hipRestOrigin.X + dx, hipRestOrigin.Y + dy, hipRestOrigin.Z + dz));
		}
	}

	private static void ProcessRetargetedRotationTrack(
		GAnimation godotAnim,
		RealmAnimationBoneTrack track,
		NodePath boneTrackPath,
		int targetBoneIndex,
		HumanoidAnimationRetargeter retargeter,
		Dictionary<float, Quaternion[]> rotationPoseCache)
	{
		if (track.RotationKeys == null || track.RotationKeys.Length == 0) return;

		int rotTrackIdx = godotAnim.AddTrack(GAnimation.TrackType.Rotation3D);
		godotAnim.TrackSetPath(rotTrackIdx, boneTrackPath);
		godotAnim.TrackSetInterpolationType(rotTrackIdx, GAnimation.InterpolationType.Linear);

		foreach (var key in track.RotationKeys)
		{
			if (!rotationPoseCache.TryGetValue(key.Time, out Quaternion[]? localPose))
			{
				localPose = retargeter.ComputeTargetLocalRotations(key.Time);
				rotationPoseCache[key.Time] = localPose;
			}

			godotAnim.RotationTrackInsertKey(rotTrackIdx, key.Time, localPose[targetBoneIndex]);
		}
	}

	private static void ProcessRotationTrack(GAnimation godotAnim, RealmAnimationBoneTrack track, NodePath boneTrackPath)
	{
		if (track.RotationKeys == null || track.RotationKeys.Length == 0) return;

		int rotTrackIdx = godotAnim.AddTrack(GAnimation.TrackType.Rotation3D);
		godotAnim.TrackSetPath(rotTrackIdx, boneTrackPath);
		godotAnim.TrackSetInterpolationType(rotTrackIdx, GAnimation.InterpolationType.Linear);

		foreach (var key in track.RotationKeys)
		{
			var quat = new Quaternion(key.X, key.Y, key.Z, key.W);
			if (quat.LengthSquared() > 0.0001f)
			{
				quat = quat.Normalized();
			}
			else
			{
				quat = Quaternion.Identity;
			}

			godotAnim.RotationTrackInsertKey(rotTrackIdx, key.Time, quat);
		}
	}

	private static void ProcessScaleTrack(GAnimation godotAnim, RealmAnimationBoneTrack track, NodePath boneTrackPath)
	{
		if (track.ScaleKeys == null || track.ScaleKeys.Length == 0) return;

		int scaleTrackIdx = godotAnim.AddTrack(GAnimation.TrackType.Scale3D);
		godotAnim.TrackSetPath(scaleTrackIdx, boneTrackPath);
		godotAnim.TrackSetInterpolationType(scaleTrackIdx, GAnimation.InterpolationType.Linear);

		foreach (var key in track.ScaleKeys)
		{
			godotAnim.ScaleTrackInsertKey(scaleTrackIdx, key.Time, new Vector3(key.X, key.Y, key.Z));
		}
	}

	private static bool RetargetCreatureAnimation(GAnimation godotAnim, RealmAnimationData animData, Skeleton3D targetSkeleton, string skelPathStr, bool isDeath)
	{
		bool matchedAny = false;
		var sourceRestByBone = new Dictionary<string, RealmAnimationBoneRestPose>(StringComparer.OrdinalIgnoreCase);
		foreach (var restPose in animData.BoneRestPoses)
		{
			if (restPose != null && !string.IsNullOrEmpty(restPose.BoneName))
			{
				sourceRestByBone[restPose.BoneName] = restPose;
			}
		}

		string rootBoneName = animData.RootBoneName;
		if (string.IsNullOrEmpty(rootBoneName)) rootBoneName = RealmAnimationRigBuilder.MountRootBoneName(targetSkeleton);

		foreach (var track in animData.Tracks)
		{
			if (track == null || string.IsNullOrEmpty(track.BoneName)) continue;

			int targetBoneIndex = FindTargetBoneByName(targetSkeleton, track.BoneName);
			if (targetBoneIndex < 0) continue;

			string targetBoneName = targetSkeleton.GetBoneName(targetBoneIndex);
			if (string.IsNullOrEmpty(targetBoneName)) continue;

			NodePath boneTrackPath = new NodePath($"{skelPathStr}:{targetBoneName}");
			Transform3D targetRest = targetSkeleton.GetBoneRest(targetBoneIndex);
			sourceRestByBone.TryGetValue(track.BoneName, out var sourceRest);
			bool isRootTrack = string.Equals(track.BoneName, rootBoneName, StringComparison.OrdinalIgnoreCase) || targetSkeleton.GetBoneParent(targetBoneIndex) < 0;

			if (track.PositionKeys != null && track.PositionKeys.Length > 0)
			{
				ProcessGenericPositionTrack(godotAnim, track, boneTrackPath, targetRest, sourceRest, isRootTrack, isDeath, animData);
				matchedAny = true;
			}

			if (track.RotationKeys != null && track.RotationKeys.Length > 0)
			{
				ProcessGenericRotationTrack(godotAnim, track, boneTrackPath, targetRest, sourceRest);
				matchedAny = true;
			}

			if (track.ScaleKeys != null && track.ScaleKeys.Length > 0)
			{
				ProcessGenericScaleTrack(godotAnim, track, boneTrackPath, targetRest, sourceRest);
				matchedAny = true;
			}
		}

		return matchedAny;
	}

	private static int FindTargetBoneByName(Skeleton3D skeleton, string boneName)
	{
		int boneIndex = skeleton.FindBone(boneName);
		if (boneIndex >= 0) return boneIndex;

		int boneCount = skeleton.GetBoneCount();
		for (int i = 0; i < boneCount; i++)
		{
			if (string.Equals(skeleton.GetBoneName(i), boneName, StringComparison.OrdinalIgnoreCase)) return i;
		}

		if (HumanoidBoneMapper.TryMapToCanonical(boneName, out HumanoidBone canonicalBone))
		{
			boneIndex = skeleton.FindBoneInSkeleton(canonicalBone);
			if (boneIndex >= 0) return boneIndex;
		}

		return -1;
	}

	private static Vector3 GetSourceRestOrigin(RealmAnimationBoneRestPose? sourceRest, RealmKeyframeVector3 fallback)
	{
		return sourceRest != null ? new Vector3(sourceRest.PositionX, sourceRest.PositionY, sourceRest.PositionZ) : new Vector3(fallback.X, fallback.Y, fallback.Z);
	}

	private static Quaternion GetSourceRestRotation(RealmAnimationBoneRestPose? sourceRest)
	{
		if (sourceRest == null) return Quaternion.Identity;
		var rotation = new Quaternion(sourceRest.RotationX, sourceRest.RotationY, sourceRest.RotationZ, sourceRest.RotationW);
		return rotation.LengthSquared() > 0.0001f ? rotation.Normalized() : Quaternion.Identity;
	}

	private static Vector3 GetSourceRestScale(RealmAnimationBoneRestPose? sourceRest)
	{
		return sourceRest != null ? new Vector3(sourceRest.ScaleX, sourceRest.ScaleY, sourceRest.ScaleZ) : Vector3.One;
	}

	private static float ComputeBoneLengthRatio(Vector3 sourceRestOrigin, Vector3 targetRestOrigin)
	{
		float sourceLength = sourceRestOrigin.Length();
		if (sourceLength <= 0.001f) return 1f;
		float ratio = targetRestOrigin.Length() / sourceLength;
		return Math.Clamp(ratio, 0.01f, 100f);
	}

	private static void ProcessGenericPositionTrack(
		GAnimation godotAnim,
		RealmAnimationBoneTrack track,
		NodePath boneTrackPath,
		Transform3D targetRest,
		RealmAnimationBoneRestPose? sourceRest,
		bool isRootTrack,
		bool isDeath,
		RealmAnimationData animData)
	{
		int trackIndex = godotAnim.AddTrack(GAnimation.TrackType.Position3D);
		godotAnim.TrackSetPath(trackIndex, boneTrackPath);
		godotAnim.TrackSetInterpolationType(trackIndex, GAnimation.InterpolationType.Linear);

		var keys = track.PositionKeys;
		var firstKey = keys[0];
		var lastKey = keys[^1];
		Vector3 targetOrigin = targetRest.Origin;
		Vector3 sourceOrigin = GetSourceRestOrigin(sourceRest, firstKey);
		float ratio = sourceRest != null ? ComputeBoneLengthRatio(sourceOrigin, targetOrigin) : 1f;
		float driftX = isRootTrack && !isDeath && keys.Length > 1 ? lastKey.X - firstKey.X : 0f;
		float driftZ = isRootTrack && !isDeath && keys.Length > 1 ? lastKey.Z - firstKey.Z : 0f;
		float totalDuration = lastKey.Time - firstKey.Time;
		if (totalDuration <= 0f && animData.Duration > 0f) totalDuration = animData.Duration;

		foreach (var key in keys)
		{
			Vector3 local;
			if (isRootTrack)
			{
				float progress = totalDuration > 0.0001f ? Math.Clamp((key.Time - firstKey.Time) / totalDuration, 0f, 1f) : 0f;
				local = new Vector3(
					(key.X - firstKey.X) - driftX * progress,
					key.Y - firstKey.Y,
					(key.Z - firstKey.Z) - driftZ * progress);
			}
			else
			{
				local = new Vector3(key.X - sourceOrigin.X, key.Y - sourceOrigin.Y, key.Z - sourceOrigin.Z);
			}

			godotAnim.PositionTrackInsertKey(trackIndex, key.Time, targetOrigin + local * ratio);
		}
	}

	private static void ProcessGenericRotationTrack(
		GAnimation godotAnim,
		RealmAnimationBoneTrack track,
		NodePath boneTrackPath,
		Transform3D targetRest,
		RealmAnimationBoneRestPose? sourceRest)
	{
		int trackIndex = godotAnim.AddTrack(GAnimation.TrackType.Rotation3D);
		godotAnim.TrackSetPath(trackIndex, boneTrackPath);
		godotAnim.TrackSetInterpolationType(trackIndex, GAnimation.InterpolationType.Linear);

		Quaternion targetRestRotation = targetRest.Basis.GetRotationQuaternion().Normalized();
		Quaternion calibration = targetRestRotation * GetSourceRestRotation(sourceRest).Inverse();

		foreach (var key in track.RotationKeys)
		{
			var quat = new Quaternion(key.X, key.Y, key.Z, key.W);
			quat = quat.LengthSquared() > 0.0001f ? quat.Normalized() : Quaternion.Identity;
			godotAnim.RotationTrackInsertKey(trackIndex, key.Time, (calibration * quat).Normalized());
		}
	}

	private static void ProcessGenericScaleTrack(
		GAnimation godotAnim,
		RealmAnimationBoneTrack track,
		NodePath boneTrackPath,
		Transform3D targetRest,
		RealmAnimationBoneRestPose? sourceRest)
	{
		int trackIndex = godotAnim.AddTrack(GAnimation.TrackType.Scale3D);
		godotAnim.TrackSetPath(trackIndex, boneTrackPath);
		godotAnim.TrackSetInterpolationType(trackIndex, GAnimation.InterpolationType.Linear);

		Vector3 targetScale = targetRest.Basis.Scale;
		Vector3 sourceScale = GetSourceRestScale(sourceRest);

		foreach (var key in track.ScaleKeys)
		{
			var scale = new Vector3(key.X, key.Y, key.Z);
			Vector3 calibrated = new Vector3(
				Mathf.Abs(sourceScale.X) > 0.0001f ? scale.X * targetScale.X / sourceScale.X : scale.X,
				Mathf.Abs(sourceScale.Y) > 0.0001f ? scale.Y * targetScale.Y / sourceScale.Y : scale.Y,
				Mathf.Abs(sourceScale.Z) > 0.0001f ? scale.Z * targetScale.Z / sourceScale.Z : scale.Z);
			godotAnim.ScaleTrackInsertKey(trackIndex, key.Time, calibrated);
		}
	}

	public static bool RetargetAndBind(
		RealmAnimationData animData,
		Node targetModel,
		string animationName,
		out string errorMessage)
	{
		errorMessage = string.Empty;

		if (animData == null)
		{
			errorMessage = "Animation data is null.";
			return false;
		}

		if (targetModel == null)
		{
			errorMessage = "Target model is null.";
			return false;
		}

		var validation = SkeletonValidator.ValidateAny(targetModel);
		if (!validation.IsValid)
		{
			errorMessage = validation.ErrorMessage;
			return false;
		}

		Skeleton3D targetSkeleton = validation.Skeleton!;
		if (!IsCompatibleRig(animData, targetSkeleton))
		{
			errorMessage = "Target skeleton structure does not match the animation rig.";
			return false;
		}

		var player = FindOrCreateAnimationPlayer(targetModel);
		if (player == null)
		{
			errorMessage = "Failed to create or locate AnimationPlayer on target model.";
			return false;
		}

		Node animMixerRoot = DetermineAnimMixerRoot(player, targetModel);

		NodePath relativeSkelPath = animMixerRoot.GetPathTo(validation.Skeleton!);
		var godotAnim = RetargetAnimation(animData, validation.Skeleton!, relativeSkelPath, animationName);
		if (godotAnim == null)
		{
			errorMessage = "Failed to generate retargeted Godot Animation resource in RAM.";
			return false;
		}

		if (!player.HasAnimationLibrary(string.Empty))
		{
			player.AddAnimationLibrary(string.Empty, new AnimationLibrary());
		}

		var library = player.GetAnimationLibrary(string.Empty);
		StringName animStringName = new StringName(animationName);

		if (library.HasAnimation(animStringName))
		{
			library.RemoveAnimation(animStringName);
		}

		library.AddAnimation(animStringName, godotAnim);
		return true;
	}

	private static Node DetermineAnimMixerRoot(AnimationPlayer player, Node targetModel)
	{
		Node? animMixerRoot = null;
		if (player.IsInsideTree() && !player.RootNode.IsEmpty)
		{
			animMixerRoot = player.GetNodeOrNull(player.RootNode);
		}

		if (animMixerRoot == null)
		{
			animMixerRoot = targetModel;
			if (player.GetParent() == targetModel)
			{
				player.RootNode = new NodePath("..");
			}
			else
			{
				player.RootNode = player.GetPathTo(targetModel);
			}
		}

		return animMixerRoot;
	}

	public static bool LoadAndBindUnitAnimations(Node modelRoot, string? unitId, string? modelPath)
	{
		if (modelRoot == null) return false;

		var player = FindOrCreateAnimationPlayer(modelRoot);
		if (player == null) return false;

		string cacheKey = $"{unitId ?? string.Empty}|{modelPath ?? string.Empty}|{MapWorkspaceService.GetActiveWorkspacePath() ?? string.Empty}";
		if (!string.IsNullOrEmpty(unitId) && !string.IsNullOrEmpty(modelPath) &&
		    InMemoryRetargetedLibraries.TryGetValue(cacheKey, out var cachedLib) &&
		    cachedLib != null && GodotObject.IsInstanceValid(cachedLib))
		{
			DetermineAnimMixerRoot(player, modelRoot);
			var libs = player.GetAnimationLibraryList();
			foreach (var libName in libs)
			{
				player.RemoveAnimationLibrary(libName);
			}

			player.AddAnimationLibrary(string.Empty, cachedLib);
			return true;
		}

		var validation = SkeletonValidator.ValidateAny(modelRoot);
		if (!validation.IsValid)
		{
			return false;
		}

		var existingLibs = player.GetAnimationLibraryList();
		foreach (var libName in existingLibs)
		{
			player.RemoveAnimationLibrary(libName);
		}

		var newLib = new AnimationLibrary();
		player.AddAnimationLibrary(string.Empty, newLib);

		var customAnimations = GetCustomAnimations(unitId);
		var standardAnimations = new[]
		{
			RealmAnimationType.Idle,
			RealmAnimationType.Walk,
			RealmAnimationType.Attack,
			RealmAnimationType.Death,
			RealmAnimationType.Labor,
			RealmAnimationType.Spell_Cast,
			RealmAnimationType.Dance
		};

		foreach (var animType in standardAnimations)
		{
			ProcessUnitAnimation(animType, customAnimations, unitId, modelRoot);
		}

		if (!string.IsNullOrEmpty(unitId) && !string.IsNullOrEmpty(modelPath))
		{
			InMemoryRetargetedLibraries[cacheKey] = newLib;
		}

		return true;
	}

	private static Dictionary<string, List<UnitAnimationEntry>>? GetCustomAnimations(string? unitId)
	{
		if (!string.IsNullOrEmpty(unitId) && GameContext.Host != null && GameHost.UnitRegistry.TryGetValue(unitId, out var meta))
		{
			return meta.Animations;
		}

		return null;
	}

	public static bool TryParseAnimationType(string? name, out RealmAnimationType type)
	{
		type = RealmAnimationType.Unknown;
		if (string.IsNullOrWhiteSpace(name)) return false;

		if (Enum.TryParse<RealmAnimationType>(name, true, out type) && type != RealmAnimationType.Unknown)
		{
			return true;
		}

		string cleaned = name.Replace("_", string.Empty).ToLowerInvariant();
		switch (cleaned)
		{
			case "idle": type = RealmAnimationType.Idle; return true;
			case "walk": type = RealmAnimationType.Walk; return true;
			case "attack": type = RealmAnimationType.Attack; return true;
			case "death": type = RealmAnimationType.Death; return true;
			case "labor": type = RealmAnimationType.Labor; return true;
			case "spellcast": type = RealmAnimationType.Spell_Cast; return true;
			case "dance": type = RealmAnimationType.Dance; return true;
			default:
				type = RealmAnimationType.Unknown;
				return false;
		}
	}

	public static RealmAnimationData? GetFallbackAnimationData(RealmAnimationType animType, string? unitId = null)
	{
		return animType switch
		{
			RealmAnimationType.Idle => GetIdleAnimationData(unitId),
			RealmAnimationType.Walk => RealmDefaultAnimations.Walk,
			RealmAnimationType.Attack => RealmDefaultAnimations.Attack,
			RealmAnimationType.Death => RealmDefaultAnimations.Death,
			RealmAnimationType.Labor => RealmDefaultAnimations.Labor,
			RealmAnimationType.Spell_Cast => RealmDefaultAnimations.Spell_Cast,
			RealmAnimationType.Dance => RealmDefaultAnimations.Dance,
			_ => null
		};
	}

	public static RealmAnimationData? GetFallbackAnimationData(string animName, string? unitId = null)
	{
		if (TryParseAnimationType(animName, out var animType))
		{
			return GetFallbackAnimationData(animType, unitId);
		}

		return null;
	}

	private static void ProcessUnitAnimation(RealmAnimationType animType, Dictionary<string, List<UnitAnimationEntry>>? customAnimations, string? unitId, Node modelRoot)
	{
		string animName = animType.ToString();
		if (customAnimations != null && customAnimations.TryGetValue(animName, out var animFiles) && animFiles != null && animFiles.Count > 0)
		{
			BindCustomAnimations(animFiles, animType, unitId, modelRoot);
		}
		else
		{
			BindStandardAnimation(animType, unitId, modelRoot);
		}
	}

	private static void BindCustomAnimations(List<UnitAnimationEntry> animFiles, RealmAnimationType animType, string? unitId, Node modelRoot)
	{
		string animName = animType.ToString();
		for (int i = 0; i < animFiles.Count; i++)
		{
			string animFile = animFiles[i].Animation;
			string variantName = $"{animName}_{i}";
			string? filePath = ResolveAnimationFilePath(animFile, unitId);

			if (string.IsNullOrEmpty(filePath)) continue;

			var animData = GetOrLoadRanimData(filePath);
			if (animData != null)
			{
				RetargetAndBind(animData, modelRoot, variantName, out _);
				if (i == 0)
				{
					RetargetAndBind(animData, modelRoot, animName, out _);
				}
			}
		}
	}

	private static void BindStandardAnimation(RealmAnimationType animType, string? unitId, Node modelRoot)
	{
		string animName = animType.ToString();
		string? filePath = ResolveAnimationFilePath(animName, unitId);
		if (!string.IsNullOrEmpty(filePath))
		{
			var animData = GetOrLoadRanimData(filePath);
			if (animData != null)
			{
				RetargetAndBind(animData, modelRoot, animName, out _);
				RetargetAndBind(animData, modelRoot, $"{animName}_0", out _);
				return;
			}
		}

		BindFallbackAnimation(animType, modelRoot, unitId);
	}

	public static void BindFallbackAnimation(RealmAnimationType animType, Node modelRoot, string? unitId = null)
	{
		RealmAnimationData? fallbackAnim = GetFallbackAnimationData(animType, unitId);

		if (fallbackAnim != null)
		{
			string animName = animType.ToString();
			RetargetAndBind(fallbackAnim, modelRoot, animName, out _);
			RetargetAndBind(fallbackAnim, modelRoot, $"{animName}_0", out _);
		}
	}

	public static void BindFallbackAnimation(string animType, Node modelRoot, string? unitId = null)
	{
		if (TryParseAnimationType(animType, out var type))
		{
			BindFallbackAnimation(type, modelRoot, unitId);
		}
	}

	public static RealmAnimationData? GetIdleAnimationData(string? unitId = null)
	{
		if (!string.IsNullOrEmpty(unitId))
		{
			string? customPath = ResolveAnimationFilePath("Idle", unitId);
			if (!string.IsNullOrEmpty(customPath))
			{
				var data = GetOrLoadRanimData(customPath);
				if (data != null) return data;
			}
		}

		if (RealmDefaultAnimations.Idle != null)
		{
			return RealmDefaultAnimations.Idle;
		}

		string? filePath = ResolveAnimationFilePath("idle.ranim", unitId);
		if (string.IsNullOrEmpty(filePath))
		{
			string resPath = "res://Assets/animations/idle.ranim";
			if (Godot.FileAccess.FileExists(resPath))
			{
				filePath = resPath;
			}
			else
			{
				string globalResPath = ProjectSettings.GlobalizePath(resPath);
				if (File.Exists(globalResPath))
				{
					filePath = globalResPath;
				}
			}
		}

		if (!string.IsNullOrEmpty(filePath))
		{
			return GetOrLoadRanimData(filePath);
		}

		return null;
	}

	public static bool TryApplyRiggedIdlePose(Node scene, string? unitId = null)
	{
		try
		{
			if (scene == null || !GodotObject.IsInstanceValid(scene)) return false;

			var validation = SkeletonValidator.ValidateAny(scene);
			if (!validation.IsValid) return false;

			var idleData = GetIdleAnimationData(unitId);
			if (idleData == null) return false;

			if (RetargetAndBind(idleData, scene, "Idle", out _))
			{
				var player = FindOrCreateAnimationPlayer(scene);
				if (player != null && player.HasAnimation("Idle"))
				{
					player.ProcessMode = Node.ProcessModeEnum.Inherit;
					player.Play("Idle");
					player.Seek(0.0, update: true);
					player.Pause();
					return true;
				}
			}
		}
		catch (Exception ex)
		{
			GameLog.LogError($"Failed to apply idle pose to rigged mesh: {ex.Message}");
		}

		return false;
	}
}