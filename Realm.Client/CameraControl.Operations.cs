using System;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.UI;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Services;

namespace Realm.Client;

public partial class CameraControl : Camera3D
{
	public void ResetCamera()
	{
		if (IsLocked) return;
		_targetYaw = 0.0f;
		_targetPitch = -55.0f;
		TargetHeight = 35.0f;
		_isTopDown = false;
		FollowTarget = null;
		_pendingAttachedFollowUnitServerId = 0;
		_attachedFollowConfigured = false;
		_attachedViewActive = false;
		_attachedFollowNeedsSnap = false;
		if (IsFreeCamera)
		{
			SetFreeCamera(false);
		}
	}

	public void SetScriptCameraFollowUnit(
		int serverUnitId,
		float distance,
		float heightOffset,
		float pitchDegrees,
		float yawOffsetDegrees,
		bool alignToUnitFacing,
		float smoothing,
		bool lockCameraInput)
	{
		IsLocked = lockCameraInput;
		_attachedViewActive = false;

		if (serverUnitId <= 0)
		{
			FollowTarget = null;
			_pendingAttachedFollowUnitServerId = 0;
			_attachedFollowConfigured = false;
			return;
		}

		_attachedFollowDistance = Mathf.Max(0.5f, distance);
		_attachedFollowHeightOffset = heightOffset;
		_attachedFollowPitchDegrees = Mathf.Clamp(pitchDegrees, -89.0f, 89.0f);
		_attachedFollowYawOffsetDegrees = yawOffsetDegrees;
		_attachedFollowAlignToUnitFacing = alignToUnitFacing;
		_attachedFollowSmoothing = smoothing;
		_attachedFollowConfigured = true;
		_attachedFollowNeedsSnap = true;
		_targetPitch = _attachedFollowPitchDegrees;

		if (GameContext.Host != null && GameContext.Host.TryGetUnit3DByServerId(serverUnitId, out Unit3D? unit3D))
		{
			FollowTarget = unit3D;
			_pendingAttachedFollowUnitServerId = 0;
		}
		else
		{
			FollowTarget = null;
			_pendingAttachedFollowUnitServerId = serverUnitId;
		}
	}

	public void SetScriptCameraView(float yawDegrees, float pitchDegrees, float height, bool lockCameraInput)
	{
		FollowTarget = null;
		_pendingAttachedFollowUnitServerId = 0;
		_attachedFollowConfigured = false;
		_attachedViewActive = true;
		_targetYaw = yawDegrees;
		_targetPitch = Mathf.Clamp(pitchDegrees, -89.0f, 89.0f);
		TargetHeight = Mathf.Max(1.0f, height);
		IsLocked = lockCameraInput;
	}

	public float GetScriptCameraYaw()
	{
		return _currentYaw;
	}

	public void SetScriptCameraYawImmediate(float yawDegrees)
	{
		FollowTarget = null;
		_pendingAttachedFollowUnitServerId = 0;
		_attachedFollowConfigured = false;
		_attachedViewActive = true;
		_yawSwing = 0.0f;
		_targetYaw = yawDegrees;
		_currentYaw = yawDegrees;
		RotationDegrees = new Vector3(_currentPitch + _pitchSwing, _currentYaw + _yawSwing, 0.0f);
	}

	public void ResetScriptCamera()
	{
		IsLocked = false;
		_attachedFollowConfigured = false;
		_attachedViewActive = false;
		_pendingAttachedFollowUnitServerId = 0;
		ResetCamera();
	}

	public void ToggleFreeCamera()
	{
		SetFreeCamera(!IsFreeCamera);
	}

	public void SetFreeCamera(bool enabled)
	{
		if (IsFreeCamera == enabled) return;
		IsFreeCamera = enabled;

		if (!enabled)
		{
			ClampToValidGameCamera();
		}

		GameContext.MapEditorHud?.UpdateFreeCameraExternal(enabled);
	}

	public void ClampToValidGameCamera()
	{
		if (Input.MouseMode == Input.MouseModeEnum.Captured)
		{
			Input.MouseMode = Input.MouseModeEnum.Visible;
		}

		_isAltRightDragging = false;
		_isDraggingMouse = false;

		if (GameContext.Host != null && GameContext.SessionState.IsMapEditorMode)
		{
			GameContext.MapEditorHud?.Set3DInteractionActive_ViewLogic(false);
		}

		_targetPitch = _isTopDown ? -90.0f : -55.0f;
		_currentPitch = _targetPitch;
		_targetYaw = 0.0f;
		_currentYaw = 0.0f;
		_yawSwing = 0.0f;
		_pitchSwing = 0.0f;
		RotationDegrees = new Vector3(_currentPitch, _currentYaw, 0.0f);

		float terrainHeight = 0.0f;
		if (GameContext.Host?.GroundTerrain != null)
		{
			GameContext.Host.GroundTerrain.GetHeightAndNormal(Position.X, Position.Z, out terrainHeight, out _);
		}

		float minAllowedHeight = terrainHeight + MinZoom;
		float maxAllowedHeight = GetMaxZoom();

		TargetHeight = Mathf.Clamp(TargetHeight, minAllowedHeight, maxAllowedHeight);
		CurrentHeight = Mathf.Clamp(CurrentHeight, minAllowedHeight, maxAllowedHeight);

		Vector3 clampedPos = Position;
		clampedPos.Y = CurrentHeight;

		bool isEditor = GameContext.Host != null && GameContext.SessionState.IsMapEditorMode;
		ApplyCameraBounds(ref clampedPos, isEditor);

		Position = clampedPos;
	}

	public void ToggleTopDown()
	{
		_isTopDown = !_isTopDown;
		_targetPitch = _isTopDown ? -90.0f : -55.0f;
	}

	public bool IsTopDown()
	{
		return _isTopDown;
	}

	public void Rotate90Degrees()
	{
		_targetYaw = (_targetYaw + 90.0f) % 360.0f;
	}

	public void CycleZoom()
	{
		if (IsLocked) return;

		if (TargetHeight < 25.0f)
		{
			TargetHeight = 35.0f;
		}
		else if (TargetHeight < 45.0f)
		{
			TargetHeight = 55.0f;
		}
		else
		{
			TargetHeight = 15.0f;
		}
	}

	public void ResetRotationAndCycleZoom()
	{
		_targetYaw = 0.0f;
		CycleZoom();
	}

	private float GetMaxZoom()
	{
		if (IsFreeCamera)
		{
			return 2000.0f;
		}

		if (GameContext.Host != null && GameContext.SessionState.IsMapEditorMode)
		{
			return MaxZoom * 5.0f;
		}

		return MaxZoom;
	}

	private float GetMinZoom()
	{
		if (IsFreeCamera)
		{
			return 0.1f;
		}

		return MinZoom;
	}

	public void ZoomIn()
	{
		if (IsLocked) return;
		if (IsFreeCamera)
		{
			float yawRad = Mathf.DegToRad(_currentYaw);
			float pitchRad = Mathf.DegToRad(_currentPitch);
			Vector3 forward3D = new Vector3(
				-Mathf.Sin(yawRad) * Mathf.Cos(pitchRad),
				Mathf.Sin(pitchRad),
				-Mathf.Cos(yawRad) * Mathf.Cos(pitchRad)
			);
			float step = Mathf.Max(1.0f, Position.Y * 0.15f);
			Position += forward3D * step;
			TargetHeight = Position.Y;
			CurrentHeight = Position.Y;
			return;
		}

		TargetHeight = Mathf.Clamp(TargetHeight - ZoomStep, GetMinZoom(), GetMaxZoom());
	}

	public void ZoomOut()
	{
		if (IsLocked) return;
		if (IsFreeCamera)
		{
			float yawRad = Mathf.DegToRad(_currentYaw);
			float pitchRad = Mathf.DegToRad(_currentPitch);
			Vector3 forward3D = new Vector3(
				-Mathf.Sin(yawRad) * Mathf.Cos(pitchRad),
				Mathf.Sin(pitchRad),
				-Mathf.Cos(yawRad) * Mathf.Cos(pitchRad)
			);
			float step = Mathf.Max(1.0f, Position.Y * 0.15f);
			Position -= forward3D * step;
			TargetHeight = Position.Y;
			CurrentHeight = Position.Y;
			return;
		}

		TargetHeight = Mathf.Clamp(TargetHeight + ZoomStep, GetMinZoom(), GetMaxZoom());
	}

	private const float MapLimit = 95f;

	public void FocusOnPosition(Vector3 targetPos)
	{
		Vector3 forward = -GlobalTransform.Basis.Z;
		float horizontalLength = new Vector2(forward.X, forward.Z).Length();
		if (horizontalLength < 0.001f)
		{
			Position = new Vector3(targetPos.X, Position.Y, targetPos.Z);
			return;
		}

		Vector3 forwardXZ = new Vector3(forward.X / horizontalLength, 0.0f, forward.Z / horizontalLength);
		float heightAboveTarget = Mathf.Max(0.0f, Position.Y - targetPos.Y);
		float pitchTangent = Mathf.Max(0.001f, -forward.Y) / horizontalLength;
		float horizontalDistance = pitchTangent > 0.0001f ? heightAboveTarget / pitchTangent : 0.0f;
		Vector3 focusPosition = new Vector3(targetPos.X, Position.Y, targetPos.Z) - forwardXZ * horizontalDistance;
		Position = focusPosition;
	}

}
