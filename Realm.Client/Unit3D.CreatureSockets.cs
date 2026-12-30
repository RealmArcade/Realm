using System;
using System.Collections.Generic;
using Godot;
using Realm.Client.Animation;
using Realm.Client.Core;
using Realm.Shared.Animation;
using Realm.Shared.Metadata;

namespace Realm.Client;

public partial class Unit3D
{
	private readonly Dictionary<string, Node3D> _customBoneAttachments = new(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<string, string> _currentCustomBoneAttachmentIds = new(StringComparer.OrdinalIgnoreCase);

	public static int FindBoneIndexByName(Skeleton3D? skeleton, string? boneName)
	{
		if (skeleton == null || string.IsNullOrWhiteSpace(boneName)) return -1;
		string trimmed = boneName.Trim();
		int boneIndex = skeleton.FindBone(trimmed);
		if (boneIndex >= 0) return boneIndex;

		int boneCount = skeleton.GetBoneCount();
		for (int i = 0; i < boneCount; i++)
		{
			if (string.Equals(skeleton.GetBoneName(i), trimmed, StringComparison.OrdinalIgnoreCase)) return i;
		}

		return -1;
	}

	public void SetScriptSocketAttachment(string socketName, string? attachmentId)
	{
		if (string.IsNullOrWhiteSpace(socketName)) return;
		SetBoneSocketAttachment(socketName.Trim(), attachmentId);
	}

	public void SetBoneSocketAttachment(
		string socketName,
		string? attachmentId,
		Vector3? posOffsetOverride = null,
		Vector3? rotOffsetOverride = null,
		float? scaleOverride = null,
		Vector3? scaleVectorOverride = null,
		float? normalOffsetOverride = null,
		bool clearExisting = false,
		string? parentAttachmentId = null)
	{
		if (string.IsNullOrWhiteSpace(socketName)) return;

		string trimmed = socketName.Trim();
		if (TryResolveHumanoidSocket(trimmed, out HumanoidBone humanoidBone))
		{
			SetSocketAttachment(humanoidBone, attachmentId, posOffsetOverride, rotOffsetOverride, scaleOverride, scaleVectorOverride, normalOffsetOverride, clearExisting, parentAttachmentId);
			return;
		}

		var parentNode = (_modelNode != null && GodotObject.IsInstanceValid(_modelNode)) ? _modelNode : (Node3D)this;
		var skeleton = FindSkeleton(parentNode);
		int boneIdx = FindBoneIndexByName(skeleton, trimmed);

		if (skeleton == null || boneIdx < 0)
		{
			SetPseudoSocketAttachment(trimmed, attachmentId ?? string.Empty, posOffsetOverride, rotOffsetOverride, scaleOverride, scaleVectorOverride, normalOffsetOverride, clearExisting, parentAttachmentId);
			return;
		}

		string boneKey = skeleton.GetBoneName(boneIdx);
		if (IsAttachmentIdEmptyOrNone(attachmentId))
		{
			_currentCustomBoneAttachmentIds.Remove(boneKey);
			if (_customBoneAttachments.TryGetValue(boneKey, out var existingNode) && GodotObject.IsInstanceValid(existingNode))
			{
				ClearNodeChildren(existingNode);
			}

			return;
		}

		_currentCustomBoneAttachmentIds[boneKey] = attachmentId!;
		Node3D attachTarget = EnsureCustomBoneAttachTarget(skeleton, boneKey, boneIdx);

		if (clearExisting)
		{
			ClearNodeChildren(attachTarget);
		}

		Node3D? model = ResolveAndInstantiateAttachment(attachmentId, out float defScale, out Vector3 defPos, out Vector3 defRot);
		if (model == null) return;

		float effectiveScale = scaleOverride ?? defScale;
		Vector3 effectivePos = posOffsetOverride ?? defPos;
		Vector3 effectiveRot = rotOffsetOverride ?? defRot;
		Vector3 effectiveScaleVec = scaleVectorOverride ?? (Vector3.One * (effectiveScale <= 0f ? 1.0f : effectiveScale));
		float effectiveNormalOffset = normalOffsetOverride ?? 0.0f;

		ApplyCustomBoneUnitOverrides(boneKey, attachmentId!, ref effectivePos, ref effectiveRot, ref effectiveScaleVec, ref effectiveNormalOffset, scaleOverride.HasValue, scaleVectorOverride.HasValue, posOffsetOverride.HasValue, rotOffsetOverride.HasValue, normalOffsetOverride.HasValue);

		Node3D targetParent = ResolveSocketTargetParent(attachTarget, parentNode, parentAttachmentId);
		ApplyEffectiveTransformAndMetadata(model, attachmentId!, targetParent, effectivePos, effectiveRot, effectiveScaleVec, effectiveNormalOffset);
	}

	private Node3D EnsureCustomBoneAttachTarget(Skeleton3D skeleton, string boneName, int boneIdx)
	{
		string nodeName = $"BoneAttachment_{boneName}";
		var boneAttachment = skeleton.GetNodeOrNull<BoneAttachment3D>(nodeName);
		if (boneAttachment == null)
		{
			boneAttachment = new BoneAttachment3D { Name = nodeName, BoneName = boneName, BoneIdx = boneIdx };
			skeleton.AddChild(boneAttachment);
		}

		_customBoneAttachments[boneName] = boneAttachment;
		return boneAttachment;
	}

	private void ApplyCustomBoneUnitOverrides(string boneName, string attachmentId, ref Vector3 effectivePos, ref Vector3 effectiveRot, ref Vector3 effectiveScaleVec, ref float effectiveNormalOffset, bool hasScaleOverride, bool hasScaleVecOverride, bool hasPosOverride, bool hasRotOverride, bool hasNormalOverride)
	{
		if (string.IsNullOrEmpty(UnitId)) return;
		if (!GameHost.TryGetUnitOrBuildingMetadata(UnitId, out var uMeta)) return;
		if (uMeta.ObjectAttachments == null) return;
		if (!uMeta.ObjectAttachments.TryGetSocketOrientation(boneName, attachmentId, out var unitOrient)) return;

		if (!hasScaleOverride && !hasScaleVecOverride) effectiveScaleVec = unitOrient.ScaleVector.ToGodotVector3();
		if (!hasPosOverride) effectivePos = unitOrient.Position.ToGodotVector3();
		if (!hasRotOverride) effectiveRot = unitOrient.RotationDegrees.ToGodotVector3();
		if (!hasNormalOverride) effectiveNormalOffset = unitOrient.NormalOffset;
	}

	private void ApplyCustomBoneAttachmentList(string boneName, List<Dictionary<string, HandAttachmentOrientation>>? list)
	{
		if (list == null) return;
		foreach (var dict in list)
		{
			if (dict == null) continue;
			foreach (var kvp in dict)
			{
				if (string.IsNullOrEmpty(kvp.Value.ParentAttachmentId))
				{
					SetBoneSocketAttachment(boneName, kvp.Key, kvp.Value.Position.ToGodotVector3(), kvp.Value.RotationDegrees.ToGodotVector3(), kvp.Value.Scale, kvp.Value.ScaleVector.ToGodotVector3(), kvp.Value.NormalOffset, false, null);
				}
			}
		}

		foreach (var dict in list)
		{
			if (dict == null) continue;
			foreach (var kvp in dict)
			{
				if (!string.IsNullOrEmpty(kvp.Value.ParentAttachmentId))
				{
					SetBoneSocketAttachment(boneName, kvp.Key, kvp.Value.Position.ToGodotVector3(), kvp.Value.RotationDegrees.ToGodotVector3(), kvp.Value.Scale, kvp.Value.ScaleVector.ToGodotVector3(), kvp.Value.NormalOffset, false, kvp.Value.ParentAttachmentId);
				}
			}
		}
	}

	private void ApplyRiggedCustomSocketAttachmentLists(UnitObjectAttachments atts)
	{
		var customLists = atts.CustomSocketLists;
		if (customLists == null) return;

		var parentNode = (_modelNode != null && GodotObject.IsInstanceValid(_modelNode)) ? _modelNode : (Node3D)this;
		var skeleton = FindSkeleton(parentNode);

		foreach (var kvp in customLists)
		{
			bool isBoneSocket = skeleton != null && FindBoneIndexByName(skeleton, kvp.Key) >= 0;
			if (isBoneSocket)
			{
				ApplyCustomBoneAttachmentList(kvp.Key, kvp.Value);
			}
			else
			{
				ApplyPseudoSocketAttachmentList(kvp.Key, kvp.Value);
			}
		}
	}
}
