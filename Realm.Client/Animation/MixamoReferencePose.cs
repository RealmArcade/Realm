using System.Collections.Generic;
using Godot;

namespace Realm.Client.Animation;

public static class MixamoReferencePose
{
	public const float ReferenceHipToFootDistance = 0.7566f;

	private static readonly Dictionary<HumanoidBone, Quaternion> RestLocalRotations = new()
	{
		[HumanoidBone.Hips] = new Quaternion(0.0723744f, 0.0005356f, 0.0073807f, 0.9973501f),
		[HumanoidBone.Spine] = new Quaternion(0.0169116f, 0.0123090f, -0.0015702f, 0.9997800f),
		[HumanoidBone.Chest] = new Quaternion(0.0125604f, -0.0094559f, -0.0086853f, 0.9998387f),
		[HumanoidBone.UpperChest] = new Quaternion(-0.0210921f, -0.0053312f, 0.0029047f, 0.9997591f),
		[HumanoidBone.Neck] = new Quaternion(-0.0106822f, -0.0004348f, 0.0042908f, 0.9999337f),
		[HumanoidBone.Head] = new Quaternion(-0.0115592f, -0.0053775f, -0.0051155f, 0.9999056f),
		[HumanoidBone.LeftShoulder] = new Quaternion(0.4908547f, 0.3776837f, -0.6511616f, 0.4386404f),
		[HumanoidBone.LeftUpperArm] = new Quaternion(-0.1572801f, 0.0182627f, 0.0611275f, 0.9854912f),
		[HumanoidBone.LeftLowerArm] = new Quaternion(-0.0268961f, 0.1770828f, -0.0108560f, 0.9837685f),
		[HumanoidBone.LeftHand] = new Quaternion(-0.0029137f, -0.0191802f, 0.0131583f, 0.9997252f),
		[HumanoidBone.RightShoulder] = new Quaternion(0.4595846f, -0.3861864f, 0.6683637f, 0.4392404f),
		[HumanoidBone.RightUpperArm] = new Quaternion(-0.1330649f, 0.0203477f, -0.1007847f, 0.9857597f),
		[HumanoidBone.RightLowerArm] = new Quaternion(-0.0216833f, -0.1974227f, 0.0227075f, 0.9798155f),
		[HumanoidBone.RightHand] = new Quaternion(-0.0309719f, -0.0231973f, -0.0244772f, 0.9989513f),
		[HumanoidBone.LeftUpperLeg] = new Quaternion(0.0105387f, 0.0503673f, 0.9986752f, 0.0001680f),
		[HumanoidBone.LeftLowerLeg] = new Quaternion(-0.1162073f, 0.0302590f, -0.0060653f, 0.9927455f),
		[HumanoidBone.LeftFoot] = new Quaternion(0.4380636f, -0.0653610f, 0.0614293f, 0.8944578f),
		[HumanoidBone.LeftToes] = new Quaternion(0.3930551f, -0.0814746f, -0.0146928f, 0.9157804f),
		[HumanoidBone.RightUpperLeg] = new Quaternion(-0.0065586f, 0.0460641f, 0.9988002f, 0.0152718f),
		[HumanoidBone.RightLowerLeg] = new Quaternion(-0.1137363f, -0.0470429f, 0.0121022f, 0.9923228f),
		[HumanoidBone.RightFoot] = new Quaternion(0.4246517f, 0.0360485f, -0.0929255f, 0.8998535f),
		[HumanoidBone.RightToes] = new Quaternion(0.4211492f, 0.1109585f, -0.0083138f, 0.9001403f)
	};

	private static readonly Dictionary<HumanoidBone, Vector3> RestLocalBoneDirections = new()
	{
		[HumanoidBone.Hips] = new Vector3(0.011480f, 0.999119f, 0.040372f),
		[HumanoidBone.Spine] = new Vector3(-0.008372f, 0.999664f, -0.024528f),
		[HumanoidBone.Chest] = new Vector3(-0.002090f, 0.998639f, -0.052120f),
		[HumanoidBone.UpperChest] = new Vector3(-0.013317f, 0.987047f, -0.159880f),
		[HumanoidBone.Neck] = new Vector3(-0.001353f, 0.996207f, 0.087007f),
		[HumanoidBone.LeftShoulder] = new Vector3(0.013033f, 0.999915f, 0.000246f),
		[HumanoidBone.LeftUpperArm] = new Vector3(0.006051f, 0.999982f, -0.000606f),
		[HumanoidBone.LeftLowerArm] = new Vector3(0.013998f, 0.999902f, -0.000402f),
		[HumanoidBone.RightShoulder] = new Vector3(-0.009298f, 0.999729f, 0.021363f),
		[HumanoidBone.RightUpperArm] = new Vector3(-0.005929f, 0.999969f, 0.005128f),
		[HumanoidBone.RightLowerArm] = new Vector3(-0.004500f, 0.999858f, 0.016241f),
		[HumanoidBone.LeftUpperLeg] = new Vector3(-0.004645f, 0.999959f, 0.007838f),
		[HumanoidBone.LeftLowerLeg] = new Vector3(-0.001714f, 0.999996f, 0.002396f),
		[HumanoidBone.LeftFoot] = new Vector3(-0.002710f, 0.999919f, -0.012432f),
		[HumanoidBone.RightUpperLeg] = new Vector3(0.001875f, 0.999986f, 0.004929f),
		[HumanoidBone.RightLowerLeg] = new Vector3(0.001285f, 0.999993f, -0.003424f),
		[HumanoidBone.RightFoot] = new Vector3(0.003198f, 0.999995f, 0.000578f)
	};

	private static readonly Dictionary<HumanoidBone, HumanoidBone> ParentBones = new()
	{
		[HumanoidBone.Spine] = HumanoidBone.Hips,
		[HumanoidBone.Chest] = HumanoidBone.Spine,
		[HumanoidBone.UpperChest] = HumanoidBone.Chest,
		[HumanoidBone.Neck] = HumanoidBone.UpperChest,
		[HumanoidBone.Head] = HumanoidBone.Neck,
		[HumanoidBone.LeftShoulder] = HumanoidBone.UpperChest,
		[HumanoidBone.LeftUpperArm] = HumanoidBone.LeftShoulder,
		[HumanoidBone.LeftLowerArm] = HumanoidBone.LeftUpperArm,
		[HumanoidBone.LeftHand] = HumanoidBone.LeftLowerArm,
		[HumanoidBone.RightShoulder] = HumanoidBone.UpperChest,
		[HumanoidBone.RightUpperArm] = HumanoidBone.RightShoulder,
		[HumanoidBone.RightLowerArm] = HumanoidBone.RightUpperArm,
		[HumanoidBone.RightHand] = HumanoidBone.RightLowerArm,
		[HumanoidBone.LeftUpperLeg] = HumanoidBone.Hips,
		[HumanoidBone.LeftLowerLeg] = HumanoidBone.LeftUpperLeg,
		[HumanoidBone.LeftFoot] = HumanoidBone.LeftLowerLeg,
		[HumanoidBone.LeftToes] = HumanoidBone.LeftFoot,
		[HumanoidBone.RightUpperLeg] = HumanoidBone.Hips,
		[HumanoidBone.RightLowerLeg] = HumanoidBone.RightUpperLeg,
		[HumanoidBone.RightFoot] = HumanoidBone.RightLowerLeg,
		[HumanoidBone.RightToes] = HumanoidBone.RightFoot,
		[HumanoidBone.LeftThumb1] = HumanoidBone.LeftHand,
		[HumanoidBone.LeftThumb2] = HumanoidBone.LeftThumb1,
		[HumanoidBone.LeftThumb3] = HumanoidBone.LeftThumb2,
		[HumanoidBone.LeftIndex1] = HumanoidBone.LeftHand,
		[HumanoidBone.LeftIndex2] = HumanoidBone.LeftIndex1,
		[HumanoidBone.LeftIndex3] = HumanoidBone.LeftIndex2,
		[HumanoidBone.LeftMiddle1] = HumanoidBone.LeftHand,
		[HumanoidBone.LeftMiddle2] = HumanoidBone.LeftMiddle1,
		[HumanoidBone.LeftMiddle3] = HumanoidBone.LeftMiddle2,
		[HumanoidBone.LeftRing1] = HumanoidBone.LeftHand,
		[HumanoidBone.LeftRing2] = HumanoidBone.LeftRing1,
		[HumanoidBone.LeftRing3] = HumanoidBone.LeftRing2,
		[HumanoidBone.LeftLittle1] = HumanoidBone.LeftHand,
		[HumanoidBone.LeftLittle2] = HumanoidBone.LeftLittle1,
		[HumanoidBone.LeftLittle3] = HumanoidBone.LeftLittle2,
		[HumanoidBone.RightThumb1] = HumanoidBone.RightHand,
		[HumanoidBone.RightThumb2] = HumanoidBone.RightThumb1,
		[HumanoidBone.RightThumb3] = HumanoidBone.RightThumb2,
		[HumanoidBone.RightIndex1] = HumanoidBone.RightHand,
		[HumanoidBone.RightIndex2] = HumanoidBone.RightIndex1,
		[HumanoidBone.RightIndex3] = HumanoidBone.RightIndex2,
		[HumanoidBone.RightMiddle1] = HumanoidBone.RightHand,
		[HumanoidBone.RightMiddle2] = HumanoidBone.RightMiddle1,
		[HumanoidBone.RightMiddle3] = HumanoidBone.RightMiddle2,
		[HumanoidBone.RightRing1] = HumanoidBone.RightHand,
		[HumanoidBone.RightRing2] = HumanoidBone.RightRing1,
		[HumanoidBone.RightRing3] = HumanoidBone.RightRing2,
		[HumanoidBone.RightLittle1] = HumanoidBone.RightHand,
		[HumanoidBone.RightLittle2] = HumanoidBone.RightLittle1,
		[HumanoidBone.RightLittle3] = HumanoidBone.RightLittle2
	};

	private static readonly Dictionary<HumanoidBone, HumanoidBone[]> PrimaryChildCandidates = new()
	{
		[HumanoidBone.Hips] = new[] { HumanoidBone.Spine },
		[HumanoidBone.Spine] = new[] { HumanoidBone.Chest },
		[HumanoidBone.Chest] = new[] { HumanoidBone.UpperChest },
		[HumanoidBone.UpperChest] = new[] { HumanoidBone.Neck },
		[HumanoidBone.Neck] = new[] { HumanoidBone.Head },
		[HumanoidBone.LeftShoulder] = new[] { HumanoidBone.LeftUpperArm },
		[HumanoidBone.LeftUpperArm] = new[] { HumanoidBone.LeftLowerArm },
		[HumanoidBone.LeftLowerArm] = new[] { HumanoidBone.LeftHand },
		[HumanoidBone.LeftHand] = new[] { HumanoidBone.LeftMiddle1, HumanoidBone.LeftIndex1, HumanoidBone.LeftRing1, HumanoidBone.LeftLittle1, HumanoidBone.LeftThumb1 },
		[HumanoidBone.RightShoulder] = new[] { HumanoidBone.RightUpperArm },
		[HumanoidBone.RightUpperArm] = new[] { HumanoidBone.RightLowerArm },
		[HumanoidBone.RightLowerArm] = new[] { HumanoidBone.RightHand },
		[HumanoidBone.RightHand] = new[] { HumanoidBone.RightMiddle1, HumanoidBone.RightIndex1, HumanoidBone.RightRing1, HumanoidBone.RightLittle1, HumanoidBone.RightThumb1 },
		[HumanoidBone.LeftUpperLeg] = new[] { HumanoidBone.LeftLowerLeg },
		[HumanoidBone.LeftLowerLeg] = new[] { HumanoidBone.LeftFoot },
		[HumanoidBone.LeftFoot] = new[] { HumanoidBone.LeftToes },
		[HumanoidBone.RightUpperLeg] = new[] { HumanoidBone.RightLowerLeg },
		[HumanoidBone.RightLowerLeg] = new[] { HumanoidBone.RightFoot },
		[HumanoidBone.RightFoot] = new[] { HumanoidBone.RightToes },
		[HumanoidBone.LeftThumb1] = new[] { HumanoidBone.LeftThumb2 },
		[HumanoidBone.LeftThumb2] = new[] { HumanoidBone.LeftThumb3 },
		[HumanoidBone.LeftIndex1] = new[] { HumanoidBone.LeftIndex2 },
		[HumanoidBone.LeftIndex2] = new[] { HumanoidBone.LeftIndex3 },
		[HumanoidBone.LeftMiddle1] = new[] { HumanoidBone.LeftMiddle2 },
		[HumanoidBone.LeftMiddle2] = new[] { HumanoidBone.LeftMiddle3 },
		[HumanoidBone.LeftRing1] = new[] { HumanoidBone.LeftRing2 },
		[HumanoidBone.LeftRing2] = new[] { HumanoidBone.LeftRing3 },
		[HumanoidBone.LeftLittle1] = new[] { HumanoidBone.LeftLittle2 },
		[HumanoidBone.LeftLittle2] = new[] { HumanoidBone.LeftLittle3 },
		[HumanoidBone.RightThumb1] = new[] { HumanoidBone.RightThumb2 },
		[HumanoidBone.RightThumb2] = new[] { HumanoidBone.RightThumb3 },
		[HumanoidBone.RightIndex1] = new[] { HumanoidBone.RightIndex2 },
		[HumanoidBone.RightIndex2] = new[] { HumanoidBone.RightIndex3 },
		[HumanoidBone.RightMiddle1] = new[] { HumanoidBone.RightMiddle2 },
		[HumanoidBone.RightMiddle2] = new[] { HumanoidBone.RightMiddle3 },
		[HumanoidBone.RightRing1] = new[] { HumanoidBone.RightRing2 },
		[HumanoidBone.RightRing2] = new[] { HumanoidBone.RightRing3 },
		[HumanoidBone.RightLittle1] = new[] { HumanoidBone.RightLittle2 },
		[HumanoidBone.RightLittle2] = new[] { HumanoidBone.RightLittle3 }
	};

	private static readonly Dictionary<HumanoidBone, Quaternion> RestWorldRotations = BuildRestWorldRotations();

	public static Quaternion GetRestLocalRotation(HumanoidBone bone)
	{
		if (RestLocalRotations.TryGetValue(bone, out Quaternion rotation))
		{
			return rotation.Normalized();
		}

		return Quaternion.Identity;
	}

	public static Quaternion GetRestWorldRotation(HumanoidBone bone)
	{
		if (RestWorldRotations.TryGetValue(bone, out Quaternion rotation))
		{
			return rotation;
		}

		return Quaternion.Identity;
	}

	public static Vector3 GetRestBoneDirection(HumanoidBone bone)
	{
		return (GetRestWorldRotation(bone) * GetRestLocalBoneDirection(bone)).Normalized();
	}

	public static Vector3 GetRestLocalBoneDirection(HumanoidBone bone)
	{
		if (RestLocalBoneDirections.TryGetValue(bone, out Vector3 direction))
		{
			return direction.Normalized();
		}

		return Vector3.Up;
	}

	public static bool TryGetParentBone(HumanoidBone bone, out HumanoidBone parent)
	{
		return ParentBones.TryGetValue(bone, out parent);
	}

	public static HumanoidBone[]? GetPrimaryChildCandidates(HumanoidBone bone)
	{
		return PrimaryChildCandidates.TryGetValue(bone, out var candidates) ? candidates : null;
	}

	private static Dictionary<HumanoidBone, Quaternion> BuildRestWorldRotations()
	{
		var rotations = new Dictionary<HumanoidBone, Quaternion>();
		foreach (HumanoidBone bone in System.Enum.GetValues<HumanoidBone>())
		{
			rotations[bone] = ComputeRestWorldRotation(bone, rotations);
		}

		return rotations;
	}

	private static Quaternion ComputeRestWorldRotation(HumanoidBone bone, Dictionary<HumanoidBone, Quaternion> cached)
	{
		if (cached.TryGetValue(bone, out Quaternion existing))
		{
			return existing;
		}

		Quaternion localRotation = GetRestLocalRotation(bone);
		Quaternion worldRotation = ParentBones.TryGetValue(bone, out HumanoidBone parent)
			? (ComputeRestWorldRotation(parent, cached) * localRotation).Normalized()
			: localRotation;
		cached[bone] = worldRotation;
		return worldRotation;
	}
}
