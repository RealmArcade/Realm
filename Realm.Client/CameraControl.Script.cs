using System;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Ecs.Components.Core;

namespace Realm.Client;

public partial class CameraControl : Camera3D
{
	private const float ScriptCameraMinimumGroundClearance = 1.5f;

	private enum ScriptCameraMode
	{
		None,

		MoveTo,

		FollowUnit
	}

	private ScriptCameraMode _scriptCameraMode = ScriptCameraMode.None;
	private bool _scriptCameraHeld;

	private Vector3 _scriptMoveStartPosition;
	private Vector3 _scriptMoveEndPosition;
	private Vector3 _scriptMoveStartLookAt;
	private Vector3 _scriptMoveEndLookAt;
	private float _scriptMoveElapsed;
	private float _scriptMoveDuration;
	private Vector3 _scriptMoveLookAt;

	private int _pendingFollowServerUnitId;
	private float _pendingFollowDistance;
	private float _pendingFollowHeight;
	private float _pendingFollowYawOffsetDegrees;
	private float _pendingFollowSmoothingSeconds;
	private float _pendingFollowLookAtHeight;
	private bool _pendingFollowAlignsToFacing;

	private Unit3D? _scriptFollowTarget;
	private float _scriptFollowDistance;
	private float _scriptFollowHeight;
	private float _scriptFollowYawOffsetDegrees;
	private float _scriptFollowSmoothingSeconds;
	private float _scriptFollowLookAtHeight;
	private bool _scriptFollowAlignsToFacing;

	public bool IsScriptControlled => _scriptCameraMode != ScriptCameraMode.None || _scriptCameraHeld || _pendingFollowServerUnitId > 0;

	public bool IsScriptCameraControlled() => IsScriptControlled;

	public void SetScriptCameraHeld(bool held)
	{
		_scriptCameraHeld = held;
		if (held) return;

		if (_scriptCameraMode == ScriptCameraMode.None) AdoptCurrentCameraReading();
	}

	public void BeginScriptCameraMoveTo(Vector3 position, Vector3 lookAt, float durationSeconds)
	{
		_scriptCameraHeld = true;
		_scriptFollowTarget = null;
		_scriptCameraMode = ScriptCameraMode.MoveTo;

		_scriptMoveStartPosition = Position;
		_scriptMoveEndPosition = KeepCameraAboveGround(position);
		_scriptMoveStartLookAt = _scriptMoveLookAt;
		bool hasCurrentShot = _scriptMoveStartLookAt != Vector3.Zero;
		_scriptMoveStartLookAt = hasCurrentShot ? _scriptMoveStartLookAt : lookAt;
		_scriptMoveEndLookAt = lookAt;
		_scriptMoveElapsed = 0f;
		_scriptMoveDuration = Mathf.Max(durationSeconds, 0f);

		if (_scriptMoveDuration <= 0.0001f)
		{
			Position = _scriptMoveEndPosition;
			_scriptMoveLookAt = lookAt;
			LookAt(_scriptMoveLookAt, Vector3.Up);
			AdoptCurrentCameraReading();
			_scriptCameraMode = ScriptCameraMode.None;
			return;
		}

		_scriptMoveLookAt = _scriptMoveStartLookAt;
		LookAt(_scriptMoveLookAt, Vector3.Up);
	}

	public void BeginScriptCameraFollowUnit(Unit3D followTarget, float distance, float height, float yawOffsetDegrees, bool alignToUnitFacing, float smoothingSeconds, float lookAtHeight)
	{
		_pendingFollowServerUnitId = 0;
		_scriptCameraHeld = true;
		_scriptCameraMode = ScriptCameraMode.FollowUnit;
		_scriptFollowTarget = followTarget;
		_scriptFollowDistance = Mathf.Max(distance, 0.5f);
		_scriptFollowHeight = height;
		_scriptFollowYawOffsetDegrees = yawOffsetDegrees;
		_scriptFollowAlignsToFacing = alignToUnitFacing;
		_scriptFollowSmoothingSeconds = Mathf.Max(smoothingSeconds, 0f);
		_scriptFollowLookAtHeight = lookAtHeight;

		UpdateScriptFollowCamera(0f, snapToTarget: true);
	}

	public void SetPendingScriptFollow(int serverUnitId, float distance, float height, float yawOffsetDegrees, bool alignToUnitFacing, float smoothingSeconds, float lookAtHeight)
	{
		_scriptCameraHeld = true;
		_scriptCameraMode = ScriptCameraMode.None;
		_scriptFollowTarget = null;
		_pendingFollowServerUnitId = serverUnitId;
		_pendingFollowDistance = distance;
		_pendingFollowHeight = height;
		_pendingFollowYawOffsetDegrees = yawOffsetDegrees;
		_pendingFollowAlignsToFacing = alignToUnitFacing;
		_pendingFollowSmoothingSeconds = smoothingSeconds;
		_pendingFollowLookAtHeight = lookAtHeight;
	}

	private bool TryStartPendingFollow()
	{
		if (_pendingFollowServerUnitId <= 0) return false;
		if (GameContext.Host == null) return false;
		if (!GameContext.Host.TryGetLocalEntity(_pendingFollowServerUnitId, out Realm.Ecs.Entity localEntity)) return false;
		if (!GameHost.TryGetUnit3D(localEntity, out Unit3D? unit) || !GodotObject.IsInstanceValid(unit)) return false;

		int serverUnitId = _pendingFollowServerUnitId;
		_pendingFollowServerUnitId = 0;

		float distance = _pendingFollowDistance;
		float height = _pendingFollowHeight;
		float yawOffsetDegrees = _pendingFollowYawOffsetDegrees;
		bool alignToUnitFacing = _pendingFollowAlignsToFacing;
		float smoothingSeconds = _pendingFollowSmoothingSeconds;
		float lookAtHeight = _pendingFollowLookAtHeight;

		BeginScriptCameraFollowUnit(unit, distance, height, yawOffsetDegrees, alignToUnitFacing, smoothingSeconds, lookAtHeight);
		GameLog.LogToConsole($"[Cinematic] the camera is following unit {serverUnitId}, which reached this screen");
		return true;
	}

	public void StopScriptCameraFollow()
	{
		if (_scriptCameraMode != ScriptCameraMode.FollowUnit) return;

		_scriptCameraMode = ScriptCameraMode.None;
		_scriptFollowTarget = null;
		_pendingFollowServerUnitId = 0;
		AdoptCurrentCameraReading();
	}

	public void ReleaseScriptCamera()
	{
		_scriptCameraMode = ScriptCameraMode.None;
		_scriptCameraHeld = false;
		_scriptFollowTarget = null;
		_pendingFollowServerUnitId = 0;
		AdoptCurrentCameraReading();
	}

	private bool UpdateScriptCamera(float deltaSeconds)
	{
		if (TryStartPendingFollow()) return true;

		switch (_scriptCameraMode)
		{
			case ScriptCameraMode.MoveTo:
				UpdateScriptMoveCamera(deltaSeconds);
				return true;

			case ScriptCameraMode.FollowUnit:
				UpdateScriptFollowCamera(deltaSeconds, snapToTarget: false);
				return true;

			default:
				return _scriptCameraHeld;
		}
	}

	private void UpdateScriptMoveCamera(float deltaSeconds)
	{
		_scriptMoveElapsed += deltaSeconds;
		float progress = _scriptMoveDuration <= 0.0001f ? 1f : Mathf.Clamp(_scriptMoveElapsed / _scriptMoveDuration, 0f, 1f);

		float eased = progress * progress * (3f - 2f * progress);
		Position = KeepCameraAboveGround(_scriptMoveStartPosition.Lerp(_scriptMoveEndPosition, eased));
		_scriptMoveLookAt = _scriptMoveStartLookAt.Lerp(_scriptMoveEndLookAt, eased);
		LookAt(_scriptMoveLookAt, Vector3.Up);
		AdoptCurrentCameraReading();

		if (progress < 1f) return;

		_scriptCameraMode = ScriptCameraMode.None;
	}

	private void UpdateScriptFollowCamera(float deltaSeconds, bool snapToTarget)
	{
		Unit3D? target = _scriptFollowTarget;
		if (target == null || !GodotObject.IsInstanceValid(target) || !GameContext.World.IsAlive(target.Entity))
		{
			_scriptCameraMode = ScriptCameraMode.None;
			_scriptFollowTarget = null;
			AdoptCurrentCameraReading();
			return;
		}

		float bearingDegrees = _scriptFollowYawOffsetDegrees;
		if (_scriptFollowAlignsToFacing)
		{
			float unitYawDegrees = Mathf.RadToDeg(target.Rotation.Y);
			bearingDegrees += unitYawDegrees + 180f;
		}

		float bearingRadians = Mathf.DegToRad(bearingDegrees);
		Vector3 behind = new Vector3(-Mathf.Sin(bearingRadians), 0f, -Mathf.Cos(bearingRadians));
		Vector3 desiredPosition = KeepCameraAboveGround(target.Position - behind * _scriptFollowDistance + Vector3.Up * _scriptFollowHeight);

		if (!snapToTarget && _scriptFollowSmoothingSeconds > 0.0001f)
		{
			float followRate = 1f - Mathf.Exp(-deltaSeconds / Mathf.Max(_scriptFollowSmoothingSeconds, 0.0001f));
			Position = Position.Lerp(desiredPosition, followRate);
		}
		else
		{
			Position = desiredPosition;
		}

		Vector3 lookAt = target.Position + Vector3.Up * _scriptFollowLookAtHeight;
		LookAt(lookAt, Vector3.Up);
		AdoptCurrentCameraReading();
	}

	private Vector3 KeepCameraAboveGround(Vector3 position)
	{
		RuntimeTerrain? terrain = GameContext.Host?.GroundTerrain;
		if (terrain == null) return position;

		terrain.GetHeightAndNormal(position.X, position.Z, out float groundHeight, out _);
		float floor = groundHeight + ScriptCameraMinimumGroundClearance;
		if (position.Y >= floor) return position;

		position.Y = floor;
		return position;
	}

	private void AdoptCurrentCameraReading()
	{
		if (!HasCameraState) return;

		ref CameraState state = ref World.Get<CameraState>(GameContext.Simulation.WorldEntity);
		state.CurrentYaw = Mathf.PosMod(RotationDegrees.Y, 360f);
		state.TargetYaw = state.CurrentYaw;
		state.CurrentPitch = Mathf.Clamp(RotationDegrees.X, -89f, 89f);
		state.TargetPitch = state.CurrentPitch;
		state.CurrentHeight = Position.Y;
		state.TargetHeight = Position.Y;
		state.YawSwing = 0f;
		state.PitchSwing = 0f;
	}
}
