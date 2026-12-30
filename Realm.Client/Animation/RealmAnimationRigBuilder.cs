using System.Collections.Generic;
using Godot;
using Realm.Shared.Animation;

namespace Realm.Client.Animation;

public static class RealmAnimationRigBuilder
{
	private static readonly HumanoidBone[] RequiredHumanoidBones =
	{
		HumanoidBone.Hips,
		HumanoidBone.Spine,
		HumanoidBone.LeftUpperArm,
		HumanoidBone.LeftLowerArm,
		HumanoidBone.LeftHand,
		HumanoidBone.RightUpperArm,
		HumanoidBone.RightLowerArm,
		HumanoidBone.RightHand,
		HumanoidBone.LeftUpperLeg,
		HumanoidBone.LeftLowerLeg,
		HumanoidBone.LeftFoot,
		HumanoidBone.RightUpperLeg,
		HumanoidBone.RightLowerLeg,
		HumanoidBone.RightFoot
	};

	public static bool IsHumanoidSkeleton(Skeleton3D skeleton)
	{
		if (skeleton == null) return false;
		foreach (var bone in RequiredHumanoidBones)
		{
			if (skeleton.FindBoneInSkeleton(bone) < 0) return false;
		}

		return true;
	}

	public static void ApplyRig(RealmAnimationData animData, Skeleton3D skeleton)
	{
		if (animData == null || skeleton == null) return;

		animData.FormatVersion = 2;
		animData.RigKind = IsHumanoidSkeleton(skeleton) ? RealmAnimationRigKind.Humanoid : RealmAnimationRigKind.Creature;
		animData.BoneRestPoses = ExtractRestPoses(skeleton);
		animData.SkeletonSignature = RealmSkeletonSignature.Compute(animData.BoneRestPoses);
		animData.RootBoneName = ResolveRootBoneName(skeleton);
	}

	public static RealmAnimationBoneRestPose[] ExtractRestPoses(Skeleton3D skeleton)
	{
		if (skeleton == null) return System.Array.Empty<RealmAnimationBoneRestPose>();

		int boneCount = skeleton.GetBoneCount();
		var poses = new RealmAnimationBoneRestPose[boneCount];
		for (int i = 0; i < boneCount; i++)
		{
			Transform3D rest = skeleton.GetBoneRest(i);
			Quaternion rotation = rest.Basis.GetRotationQuaternion();
			int parentIdx = skeleton.GetBoneParent(i);
			poses[i] = new RealmAnimationBoneRestPose
			{
				BoneName = skeleton.GetBoneName(i),
				ParentBoneName = parentIdx >= 0 ? skeleton.GetBoneName(parentIdx) : string.Empty,
				PositionX = rest.Origin.X,
				PositionY = rest.Origin.Y,
				PositionZ = rest.Origin.Z,
				RotationX = rotation.X,
				RotationY = rotation.Y,
				RotationZ = rotation.Z,
				RotationW = rotation.W,
				ScaleX = rest.Basis.Scale.X,
				ScaleY = rest.Basis.Scale.Y,
				ScaleZ = rest.Basis.Scale.Z
			};
		}

		return poses;
	}

	public static string ComputeSignature(Skeleton3D skeleton)
	{
		if (skeleton == null) return string.Empty;
		var names = new List<string>();
		var parents = new List<int>();
		int boneCount = skeleton.GetBoneCount();
		for (int i = 0; i < boneCount; i++)
		{
			names.Add(skeleton.GetBoneName(i));
			parents.Add(skeleton.GetBoneParent(i));
		}

		return RealmSkeletonSignature.Compute(names, parents);
	}

	public static string MountRootBoneName(Skeleton3D skeleton)
	{
		return skeleton == null ? string.Empty : ResolveRootBoneName(skeleton);
	}

	private static string ResolveRootBoneName(Skeleton3D skeleton)
	{
		int boneCount = skeleton.GetBoneCount();
		for (int i = 0; i < boneCount; i++)
		{
			if (skeleton.GetBoneParent(i) < 0)
			{
				string rootName = skeleton.GetBoneName(i);
				if (!string.IsNullOrEmpty(rootName)) return rootName;
			}
		}

		return boneCount > 0 ? skeleton.GetBoneName(0) : string.Empty;
	}
}
