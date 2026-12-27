using System;
using System.Collections.Generic;
using Godot;
using Realm.Shared.Animation;

namespace Realm.Client.Animation;

public class HumanoidAnimationRetargeter
{
	private static readonly int HumanoidBoneCount = Enum.GetValues<HumanoidBone>().Length;

	private readonly Skeleton3D _targetSkeleton;
	private readonly Dictionary<HumanoidBone, int> _boneMap;
	private readonly int _targetBoneCount;
	private readonly int[] _parentFirstBoneOrder;
	private readonly Quaternion[] _targetRestLocalRotations;
	private readonly Quaternion[] _targetRestWorldRotations;
	private readonly Vector3[] _targetRestWorldPositions;
	private readonly Quaternion[] _boneCalibrations;
	private readonly HumanoidBone[] _targetCanonicalBones;
	private readonly bool[] _targetBoneUsesRetargeting;
	private readonly Dictionary<HumanoidBone, RealmAnimationBoneTrack> _sourceRotationTracks = new();
	private readonly Quaternion[] _sourceAnimatedWorldRotations;
	private readonly Quaternion[] _desiredTargetWorldRotations;
	private readonly Quaternion[] _targetWorldPoseBuffer;

	public HumanoidAnimationRetargeter(
		RealmAnimationData animData,
		Skeleton3D targetSkeleton,
		Dictionary<HumanoidBone, int> boneMap)
	{
		_targetSkeleton = targetSkeleton;
		_boneMap = boneMap;
		_targetBoneCount = targetSkeleton.GetBoneCount();
		_parentFirstBoneOrder = BuildParentFirstBoneOrder();
		_targetRestLocalRotations = new Quaternion[_targetBoneCount];
		_targetRestWorldRotations = new Quaternion[_targetBoneCount];
		_targetRestWorldPositions = new Vector3[_targetBoneCount];
		_boneCalibrations = new Quaternion[HumanoidBoneCount];
		_targetCanonicalBones = new HumanoidBone[_targetBoneCount];
		_targetBoneUsesRetargeting = new bool[_targetBoneCount];
		_sourceAnimatedWorldRotations = new Quaternion[HumanoidBoneCount];
		_desiredTargetWorldRotations = new Quaternion[_targetBoneCount];
		_targetWorldPoseBuffer = new Quaternion[_targetBoneCount];

		for (int i = 0; i < HumanoidBoneCount; i++)
		{
			_boneCalibrations[i] = Quaternion.Identity;
		}

		BuildTargetRestData();
		BuildSourceRotationTracks(animData);
		BuildBoneCalibrations();
	}

	public bool HasSourceRotationTrack(HumanoidBone bone)
	{
		return _sourceRotationTracks.ContainsKey(bone);
	}

	public float ComputeHipHeightRatio()
	{
		if (!_boneMap.TryGetValue(HumanoidBone.Hips, out int hipsIndex) || hipsIndex < 0 || hipsIndex >= _targetBoneCount)
		{
			return 1.0f;
		}

		Vector3 hipsPosition = _targetRestWorldPositions[hipsIndex];
		float totalDistance = 0f;
		int footCount = 0;

		AccumulateFootDistance(HumanoidBone.LeftFoot, hipsPosition, ref totalDistance, ref footCount);
		AccumulateFootDistance(HumanoidBone.RightFoot, hipsPosition, ref totalDistance, ref footCount);

		if (footCount == 0)
		{
			return 1.0f;
		}

		float averageDistance = totalDistance / footCount;
		if (averageDistance <= 0.01f)
		{
			return 1.0f;
		}

		return averageDistance / MixamoReferencePose.ReferenceHipToFootDistance;
	}

	public Quaternion[] ComputeTargetLocalRotations(float time)
	{
		ComputeSourceAnimatedWorldRotations(time);

		for (int i = 0; i < _targetBoneCount; i++)
		{
			if (!_targetBoneUsesRetargeting[i]) continue;

			HumanoidBone canonicalBone = _targetCanonicalBones[i];
			Quaternion sourceAnimatedWorld = _sourceAnimatedWorldRotations[(int)canonicalBone];
			Quaternion sourceRestWorld = MixamoReferencePose.GetRestWorldRotation(canonicalBone);
			Quaternion sourceWorldDelta = (sourceAnimatedWorld * sourceRestWorld.Inverse()).Normalized();
			Quaternion calibration = _boneCalibrations[(int)canonicalBone];
			_desiredTargetWorldRotations[i] = (sourceWorldDelta * calibration * _targetRestWorldRotations[i]).Normalized();
		}

		var localPose = new Quaternion[_targetBoneCount];
		for (int orderIndex = 0; orderIndex < _parentFirstBoneOrder.Length; orderIndex++)
		{
			int boneIndex = _parentFirstBoneOrder[orderIndex];
			int parentIndex = _targetSkeleton.GetBoneParent(boneIndex);
			Quaternion parentWorld = parentIndex >= 0 ? _targetWorldPoseBuffer[parentIndex] : Quaternion.Identity;

			if (_targetBoneUsesRetargeting[boneIndex])
			{
				Quaternion desiredWorld = _desiredTargetWorldRotations[boneIndex];
				localPose[boneIndex] = (parentWorld.Inverse() * desiredWorld).Normalized();
				_targetWorldPoseBuffer[boneIndex] = desiredWorld;
			}
			else
			{
				Quaternion restLocal = _targetRestLocalRotations[boneIndex];
				localPose[boneIndex] = restLocal;
				_targetWorldPoseBuffer[boneIndex] = (parentWorld * restLocal).Normalized();
			}
		}

		return localPose;
	}

	private void AccumulateFootDistance(HumanoidBone footBone, Vector3 hipsPosition, ref float totalDistance, ref int footCount)
	{
		if (!_boneMap.TryGetValue(footBone, out int footIndex) || footIndex < 0 || footIndex >= _targetBoneCount) return;

		float distance = _targetRestWorldPositions[footIndex].DistanceTo(hipsPosition);
		if (distance <= 0.001f) return;

		totalDistance += distance;
		footCount++;
	}

	private void BuildTargetRestData()
	{
		for (int orderIndex = 0; orderIndex < _parentFirstBoneOrder.Length; orderIndex++)
		{
			int boneIndex = _parentFirstBoneOrder[orderIndex];
			Transform3D rest = _targetSkeleton.GetBoneRest(boneIndex);
			Quaternion localRotation = NormalizeRotation(rest.Basis.Orthonormalized().GetRotationQuaternion());
			_targetRestLocalRotations[boneIndex] = localRotation;

			int parentIndex = _targetSkeleton.GetBoneParent(boneIndex);
			if (parentIndex >= 0)
			{
				Quaternion parentRotation = _targetRestWorldRotations[parentIndex];
				_targetRestWorldRotations[boneIndex] = (parentRotation * localRotation).Normalized();
				_targetRestWorldPositions[boneIndex] = _targetRestWorldPositions[parentIndex] + parentRotation * rest.Origin;
			}
			else
			{
				_targetRestWorldRotations[boneIndex] = localRotation;
				_targetRestWorldPositions[boneIndex] = rest.Origin;
			}
		}
	}

	private void BuildSourceRotationTracks(RealmAnimationData animData)
	{
		_sourceRotationTracks.Clear();
		if (animData.Tracks == null) return;

		foreach (RealmAnimationBoneTrack track in animData.Tracks)
		{
			if (track == null || track.RotationKeys == null || track.RotationKeys.Length == 0) continue;
			if (!HumanoidBoneMapper.TryMapToCanonical(track.BoneName, out HumanoidBone canonicalBone)) continue;
			if (!_sourceRotationTracks.ContainsKey(canonicalBone))
			{
				_sourceRotationTracks[canonicalBone] = track;
			}
		}
	}

	private void BuildBoneCalibrations()
	{
		foreach (var pair in _boneMap)
		{
			HumanoidBone canonicalBone = pair.Key;
			int boneIndex = pair.Value;
			if (boneIndex < 0 || boneIndex >= _targetBoneCount) continue;

			_targetCanonicalBones[boneIndex] = canonicalBone;
			Vector3 targetRestDirection = ComputeTargetRestBoneDirection(canonicalBone, boneIndex);
			Vector3 sourceRestDirection = MixamoReferencePose.GetRestBoneDirection(canonicalBone);
			_boneCalibrations[(int)canonicalBone] = CreateFromToRotation(targetRestDirection, sourceRestDirection);

			if (_sourceRotationTracks.ContainsKey(canonicalBone))
			{
				_targetBoneUsesRetargeting[boneIndex] = true;
			}
		}
	}

	private Vector3 ComputeTargetRestBoneDirection(HumanoidBone canonicalBone, int boneIndex)
	{
		HumanoidBone[]? primaryChildCandidates = MixamoReferencePose.GetPrimaryChildCandidates(canonicalBone);
		if (primaryChildCandidates != null)
		{
			foreach (HumanoidBone childBone in primaryChildCandidates)
			{
				if (!_boneMap.TryGetValue(childBone, out int childIndex)) continue;
				if (childIndex < 0 || childIndex >= _targetBoneCount || childIndex == boneIndex) continue;

				Vector3 delta = _targetRestWorldPositions[childIndex] - _targetRestWorldPositions[boneIndex];
				if (delta.LengthSquared() > 0.0000001f)
				{
					return delta.Normalized();
				}
			}
		}

		Vector3 fallbackDirection = _targetRestWorldRotations[boneIndex] * MixamoReferencePose.GetRestLocalBoneDirection(canonicalBone);
		if (fallbackDirection.LengthSquared() > 0.0000001f)
		{
			return fallbackDirection.Normalized();
		}

		return Vector3.Up;
	}

	private void ComputeSourceAnimatedWorldRotations(float time)
	{
		for (int boneValue = 0; boneValue < HumanoidBoneCount; boneValue++)
		{
			HumanoidBone bone = (HumanoidBone)boneValue;
			Quaternion localRotation = SampleSourceLocalRotation(bone, time);
			if (MixamoReferencePose.TryGetParentBone(bone, out HumanoidBone parentBone))
			{
				_sourceAnimatedWorldRotations[boneValue] = (_sourceAnimatedWorldRotations[(int)parentBone] * localRotation).Normalized();
			}
			else
			{
				_sourceAnimatedWorldRotations[boneValue] = localRotation;
			}
		}
	}

	private Quaternion SampleSourceLocalRotation(HumanoidBone bone, float time)
	{
		if (_sourceRotationTracks.TryGetValue(bone, out RealmAnimationBoneTrack? track) &&
		    track != null &&
		    track.RotationKeys != null &&
		    track.RotationKeys.Length > 0)
		{
			return SampleRotationTrack(track.RotationKeys, time);
		}

		return MixamoReferencePose.GetRestLocalRotation(bone);
	}

	private static Quaternion SampleRotationTrack(RealmKeyframeQuaternion[] keys, float time)
	{
		if (keys.Length == 1 || time <= keys[0].Time)
		{
			return NormalizeRotation(ToQuaternion(keys[0]));
		}

		if (time >= keys[^1].Time)
		{
			return NormalizeRotation(ToQuaternion(keys[^1]));
		}

		int low = 0;
		int high = keys.Length - 1;
		while (low + 1 < high)
		{
			int middle = (low + high) / 2;
			if (keys[middle].Time <= time)
			{
				low = middle;
			}
			else
			{
				high = middle;
			}
		}

		RealmKeyframeQuaternion firstKey = keys[low];
		RealmKeyframeQuaternion secondKey = keys[low + 1];
		if (secondKey.Time <= firstKey.Time)
		{
			return NormalizeRotation(ToQuaternion(secondKey));
		}

		float weight = Math.Clamp((time - firstKey.Time) / (secondKey.Time - firstKey.Time), 0f, 1f);
		Quaternion firstRotation = NormalizeRotation(ToQuaternion(firstKey));
		Quaternion secondRotation = NormalizeRotation(ToQuaternion(secondKey));
		return SlerpRotation(firstRotation, secondRotation, weight);
	}

	private static Quaternion ToQuaternion(RealmKeyframeQuaternion key)
	{
		return new Quaternion(key.X, key.Y, key.Z, key.W);
	}

	private static Quaternion SlerpRotation(Quaternion first, Quaternion second, float weight)
	{
		float dot = first.X * second.X + first.Y * second.Y + first.Z * second.Z + first.W * second.W;
		if (dot < 0f)
		{
			second = new Quaternion(-second.X, -second.Y, -second.Z, -second.W);
			dot = -dot;
		}

		if (dot > 0.9995f)
		{
			return NormalizeRotation(new Quaternion(
				first.X + (second.X - first.X) * weight,
				first.Y + (second.Y - first.Y) * weight,
				first.Z + (second.Z - first.Z) * weight,
				first.W + (second.W - first.W) * weight));
		}

		float theta = MathF.Acos(Math.Clamp(dot, -1f, 1f));
		float sinTheta = MathF.Sin(theta);
		float firstWeight = MathF.Sin((1f - weight) * theta) / sinTheta;
		float secondWeight = MathF.Sin(weight * theta) / sinTheta;
		return NormalizeRotation(new Quaternion(
			first.X * firstWeight + second.X * secondWeight,
			first.Y * firstWeight + second.Y * secondWeight,
			first.Z * firstWeight + second.Z * secondWeight,
			first.W * firstWeight + second.W * secondWeight));
	}

	private static Quaternion NormalizeRotation(Quaternion rotation)
	{
		float lengthSquared = rotation.LengthSquared();
		if (lengthSquared <= 0.0000001f || !float.IsFinite(lengthSquared))
		{
			return Quaternion.Identity;
		}

		float inverseLength = 1f / MathF.Sqrt(lengthSquared);
		return new Quaternion(
			rotation.X * inverseLength,
			rotation.Y * inverseLength,
			rotation.Z * inverseLength,
			rotation.W * inverseLength);
	}

	private static Quaternion CreateFromToRotation(Vector3 from, Vector3 to)
	{
		if (from.LengthSquared() <= 0.0000001f || to.LengthSquared() <= 0.0000001f)
		{
			return Quaternion.Identity;
		}

		Vector3 normalizedFrom = from.Normalized();
		Vector3 normalizedTo = to.Normalized();
		float dot = Math.Clamp(normalizedFrom.Dot(normalizedTo), -1f, 1f);

		if (dot > 0.999999f)
		{
			return Quaternion.Identity;
		}

		if (dot < -0.999999f)
		{
			Vector3 axis = normalizedFrom.Cross(Vector3.Up);
			if (axis.LengthSquared() <= 0.000001f)
			{
				axis = normalizedFrom.Cross(Vector3.Right);
			}

			axis = axis.Normalized();
			return new Quaternion(axis.X, axis.Y, axis.Z, 0f);
		}

		Vector3 cross = normalizedFrom.Cross(normalizedTo);
		return NormalizeRotation(new Quaternion(cross.X, cross.Y, cross.Z, 1f + dot));
	}

	private int[] BuildParentFirstBoneOrder()
	{
		var order = new List<int>(_targetBoneCount);
		var visited = new bool[_targetBoneCount];
		for (int i = 0; i < _targetBoneCount; i++)
		{
			VisitBone(i, visited, order);
		}

		return order.ToArray();
	}

	private void VisitBone(int boneIndex, bool[] visited, List<int> order)
	{
		if (visited[boneIndex]) return;
		visited[boneIndex] = true;
		int parentIndex = _targetSkeleton.GetBoneParent(boneIndex);
		if (parentIndex >= 0)
		{
			VisitBone(parentIndex, visited, order);
		}

		order.Add(boneIndex);
	}
}
