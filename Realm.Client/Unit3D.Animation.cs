using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using Godot;
using Realm.Client.Animation;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Client.Services;
using Realm.Client.Services.ModelOptimization;
using Realm.Client.VFX;
using Realm.Ecs;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Combat;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Components.Terrain;
using Realm.Ecs.Services;
using Realm.Shared.Animation;

namespace Realm.Client;
public partial class Unit3D
{
	private void UpdateDropShadow()
	{
		if (GameContext.Host == null || !GameContext.Host.IsPathingCapability(Entity, TerrainPathingFlags.Flying))
		{
			var oldDecal = GetNodeOrNull<Decal>("DropShadow");
			if (oldDecal != null)
			{
				oldDecal.QueueFree();
			}

			return;
		}

		var existing = GetNodeOrNull<Decal>("DropShadow");
		if (existing != null)
		{
			float updatedRadius = GetBaseObstacleRadius();
			if (updatedRadius > 0.001f)
			{
				float safeRadius = Mathf.Max(0.1f, updatedRadius * 2.5f);
				existing.Size = new Vector3(safeRadius, 3f, safeRadius);
			}

			return;
		}

		float radius = GetBaseObstacleRadius();
		if (radius <= 0.001f) radius = 1f;

		Decal shadowDecal = new Decal();
		shadowDecal.Name = "DropShadow";
		shadowDecal.TextureAlbedo = GameContext.Host.GetSharedShadowGradient();
		float decalSize = Mathf.Max(0.1f, radius * 2.5f);
		shadowDecal.Size = new Vector3(decalSize, 3f, decalSize);
		shadowDecal.Position = Vector3.Zero;
		shadowDecal.RotationDegrees = new Vector3(-90f, 0f, 0f);
		shadowDecal.CullMask = RuntimeTerrain.TerrainDecalCullMask;

		AddChild(shadowDecal);
	}

	private const double AnimationTransitionSeconds = 0.15;

	public bool AnimationsFrozen { get; private set; }

	public bool HasHeldAnimation => _heldAnimationSecondsRemaining > 0f;

	public void SetAnimationsFrozen(bool frozen)
	{
		if (AnimationsFrozen == frozen) return;
		AnimationsFrozen = frozen;

		_lastRequestedAnimName = string.Empty;
		_currentAnimation = string.Empty;
		CancelDeferredAnimation();

		if (_animationPlayer == null || !GodotObject.IsInstanceValid(_animationPlayer)) return;

		if (_animationLayerTree != null && GodotObject.IsInstanceValid(_animationLayerTree))
		{
			_animationLayerTree.ProcessMode = (frozen || _isCulled) ? ProcessModeEnum.Disabled : ProcessModeEnum.Inherit;
			_animationLayerTree.Active = !frozen && _animationLayers.Count > 0;
		}

		if (frozen)
		{
			_animationPlayer.Pause();
			GameContext.Host?.SuspendProceduralAnimation(this);
		}
		else
		{
			if (!IsAnimationLayerTreeActive())
			{
				_animationPlayer.Play();
			}
			if (HasProceduralAnimation)
			{
				GameContext.Host?.ReapplyProceduralAnimation(this);
			}
		}
	}

	public string? ScriptAnimationLoop { get; private set; }

	public void PlayScriptAnimation(string request, float holdSeconds = 0f)
	{
		const string loopPrefix = "Loop:";
		ScriptAnimationLoop = request.StartsWith(loopPrefix, StringComparison.Ordinal) && request.Length > loopPrefix.Length
			? request[loopPrefix.Length..] : null;
		if (ScriptAnimationLoop != null)
		{
			PlayAnimation(ScriptAnimationLoop);
		}
		else
		{
			PlayAnimationHeld(request, holdSeconds);
		}
	}

	public void PlayAnimation(string animName)
	{
		if (AnimationsFrozen) return;
		if (_animationPlayer == null || !GodotObject.IsInstanceValid(_animationPlayer)) return;
		if (string.IsNullOrEmpty(animName)) return;

		if (HasHeldAnimation && !IsMovementAnimation(animName) && !string.Equals(_heldAnimationName, animName, StringComparison.Ordinal)) return;

		if (string.Equals(_deferredAnimationName, animName, StringComparison.Ordinal)) return;
		if (string.Equals(_lastRequestedAnimName, animName, StringComparison.Ordinal) && _animationPlayer.IsPlaying())
		{
			return;
		}

		_lastRequestedAnimName = animName;

		float entryDelay = (float)AnimationTransitionSeconds * AnimationEntryDelayShare;
		if (entryDelay <= 0.0001f)
		{
			ApplyAnimation(animName);
			return;
		}

		_deferredAnimationName = animName;
		_deferredAnimationDelayRemaining = entryDelay;
	}

	public void PlayAnimationHeld(string animName, float seconds = 0f)
	{
		if (AnimationsFrozen) return;
		if (_animationPlayer == null || !GodotObject.IsInstanceValid(_animationPlayer)) return;
		if (string.IsNullOrEmpty(animName)) return;
		if (IsPreview) return;

		CancelDeferredAnimation();
		ApplyAnimation(animName);

		if (!_animationPlayer.IsPlaying()) return;

		float holdSeconds = seconds > 0f ? seconds : (float)_animationPlayer.CurrentAnimationLength;
		if (holdSeconds <= 0f) return;

		_heldAnimationName = animName;
		_heldAnimationSecondsRemaining = holdSeconds;
	}

	private static bool IsMovementAnimation(string animName)
	{
		return string.Equals(animName, "Walk", StringComparison.Ordinal);
	}

	private void ApplyAnimation(string animName)
	{
		_deferredAnimationName = null;
		_deferredAnimationDelayRemaining = 0f;

		StringName? resolved = ResolveAnimationName(animName);
		if (resolved == null) return;

		AnimationPlayer? animationPlayer = _animationPlayer;
		if (animationPlayer == null) return;

		string resolvedStr = resolved.ToString();
		UpdateHandAttachmentsForAnimation(animName, resolvedStr);

		if (_currentAnimation == resolvedStr && animationPlayer.IsPlaying()) return;

		_currentAnimation = resolvedStr;
		SyncAnimationLayerBase(resolvedStr);

		var animResource = animationPlayer.GetAnimation(resolved);
		if (animResource != null)
		{
			animResource.LoopMode = ResolveAnimationType(animName) == RealmAnimationType.Death
				? Godot.Animation.LoopModeEnum.None
				: Godot.Animation.LoopModeEnum.Linear;
		}

		if (_isCulled)
		{
			_culledGameTime = GameContext.Host?.GameElapsedTime ?? 0f;
		}

		_animStepAccumulator = 0f;
		if (!IsPreview)
		{
			animationPlayer.CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual;
		}
		animationPlayer.ProcessMode = _isCulled ? ProcessModeEnum.Disabled : ProcessModeEnum.Inherit;
		if (!IsAnimationLayerTreeActive())
		{
			animationPlayer.Play(resolved, AnimationTransitionSeconds);
			if (!_isCulled)
			{
				animationPlayer.Advance(0.0);
			}
		}
	}

	private void AdvanceDeferredAnimation(float fDelta)
	{
		if (_deferredAnimationName == null) return;

		_deferredAnimationDelayRemaining -= fDelta;
		if (_deferredAnimationDelayRemaining > 0f) return;

		ApplyAnimation(_deferredAnimationName);
	}

	private void AdvanceHeldAnimation(float fDelta)
	{
		if (_heldAnimationSecondsRemaining <= 0f) return;

		_heldAnimationSecondsRemaining -= fDelta;
		if (_heldAnimationSecondsRemaining > 0f) return;

		_heldAnimationSecondsRemaining = 0f;
		_heldAnimationName = null;
		_lastRequestedAnimName = null;
	}

	private void CancelDeferredAnimation()
	{
		_deferredAnimationName = null;
		_deferredAnimationDelayRemaining = 0f;
		_heldAnimationName = null;
		_heldAnimationSecondsRemaining = 0f;

		_lastRequestedAnimName = null;
	}

	private RealmAnimationType ResolveAnimationType(string animationName)
	{
		ParseAnimationName(animationName, out string actionType, out _);
		return AnimationRetargetingService.TryParseAnimationType(actionType, out RealmAnimationType animationType) ? animationType : RealmAnimationType.Unknown;
	}

	private float AnimationEntryDelayShare
	{
		get
		{
			ulong instanceId = GetInstanceId();
			uint hash = (uint)(instanceId ^ (instanceId >> 32));
			hash *= 2654435761u;
			hash ^= hash >> 13;
			return (hash & 0x3FFu) / 1024f;
		}
	}

	public void UpdateFrustumCulling(bool hasFrustum, ReadOnlySpan<Plane> frustumPlanes, float currentGameTime)
	{
		EvaluateFrustumCulling(hasFrustum, frustumPlanes, currentGameTime, true, true);
	}

	private void SeekToIdleFirstFrame()
	{
		if (_modelNode == null || !GodotObject.IsInstanceValid(_modelNode)) return;
		if (_animationPlayer == null || !GodotObject.IsInstanceValid(_animationPlayer))
		{
			_animationPlayer = AnimationRetargetingService.FindOrCreateAnimationPlayer(_modelNode);
		}

		StringName? idleAnim = ResolveAnimationName("Idle");
		if (idleAnim != null && _animationPlayer != null && _animationPlayer.HasAnimation(idleAnim))
		{
			UpdateHandAttachmentsForAnimation("Idle", idleAnim.ToString());
			_animationPlayer.ProcessMode = ProcessModeEnum.Inherit;
			_animationPlayer.Play(idleAnim);
			_animationPlayer.Seek(0.0, update: true);
			_animationPlayer.Pause();
		}
		else
		{
			AnimationRetargetingService.TryApplyRiggedIdlePose(_modelNode, UnitId);
		}
	}

	public static Skeleton3D? FindSkeleton(Node? root)
	{
		if (root == null || !GodotObject.IsInstanceValid(root)) return null;
		if (root is Skeleton3D skeleton) return skeleton;
		int childCount = root.GetChildCount();
		for (int i = 0; i < childCount; i++)
		{
			var found = FindSkeleton(root.GetChild(i));
			if (found != null) return found;
		}

		return null;
	}

}
