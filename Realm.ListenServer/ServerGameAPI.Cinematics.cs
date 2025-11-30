using System;
using System.Numerics;
using Realm.Ecs;
using Realm.MapAPI;
using Realm.Shared.Network;

namespace Realm.ListenServer;

public partial class ServerGameAPI
{
	public void LockPlayerCamera(int playerIndex, bool locked)
	{
		if (!CanAddressCamera(playerIndex, "hold the camera")) return;

		_presentation.Write(PresentationKind.CameraScriptLockChanged, playerIndex, 0, string.Empty, string.Empty, string.Empty, string.Empty,
			null, Vector3.Zero, Vector3.Zero, Vector3.Zero, 0, 0, 0f, 0f, 0f, locked);
	}

	public void MovePlayerCameraTo(int playerIndex, Vector3 position, Vector3 lookAt, float durationSeconds)
	{
		if (!CanAddressCamera(playerIndex, "move the camera")) return;
		if (!IsFinite(position) || !IsFinite(lookAt))
		{
			_log.Write($"player {playerIndex} was sent a camera shot to a position that is not a place on the board");
			return;
		}

		_presentation.Write(PresentationKind.CameraScriptMoveTo, playerIndex, 0, string.Empty, string.Empty, string.Empty, string.Empty,
			null, position, lookAt, Vector3.Zero, 0, 0, 0f, 0f, MathF.Max(durationSeconds, 0f), false);
	}

	public void FollowUnitWithPlayerCamera(int playerIndex, UnitId unit, float distance, float height, float yawOffsetDegrees, bool alignToUnitFacing, float smoothingSeconds, float lookAtHeight = 1.5f)
	{
		if (!CanAddressCamera(playerIndex, "follow a unit with the camera")) return;

		Entity followTarget = unit.IsValid ? ResolveUnit(unit) : Entity.Null;
		if (followTarget == Entity.Null)
		{
			StopPlayerCameraFollow(playerIndex);
			return;
		}

		_presentation.Write(PresentationKind.CameraScriptFollowUnit, playerIndex, followTarget.Id, string.Empty, string.Empty, string.Empty, string.Empty,
			null, new Vector3(MathF.Max(distance, 0f), height, yawOffsetDegrees), Vector3.Zero, Vector3.Zero, 0, 0, lookAtHeight, 0f,
			MathF.Max(smoothingSeconds, 0f), alignToUnitFacing);
	}

	public void StopPlayerCameraFollow(int playerIndex)
	{
		if (!CanAddressCamera(playerIndex, "stop following with the camera")) return;

		_presentation.Write(PresentationKind.CameraScriptFollowStopped, playerIndex, 0, string.Empty, string.Empty, string.Empty, string.Empty,
			null, Vector3.Zero, Vector3.Zero, Vector3.Zero, 0, 0, 0f, 0f, 0f, false);
	}

	public void ReleasePlayerCamera(int playerIndex)
	{
		if (!CanAddressCamera(playerIndex, "release the camera")) return;

		_presentation.Write(PresentationKind.CameraScriptReleased, playerIndex, 0, string.Empty, string.Empty, string.Empty, string.Empty,
			null, Vector3.Zero, Vector3.Zero, Vector3.Zero, 0, 0, 0f, 0f, 0f, false);
	}

	public void SetCinematicBarsVisible(int playerIndex, bool visible)
	{
		if (!CanAddressPresentation(playerIndex, "frame the screen")) return;

		_presentation.Write(PresentationKind.CinematicBarsVisibility, playerIndex, 0, string.Empty, string.Empty, string.Empty, string.Empty,
			null, Vector3.Zero, Vector3.Zero, Vector3.Zero, 0, 0, 0f, 0f, 0f, visible);
	}

	public void ShowCinematicSubtitle(int playerIndex, string speaker, string line, float durationSeconds)
	{
		if (!CanAddressPresentation(playerIndex, "show a subtitle")) return;

		_presentation.Write(PresentationKind.CinematicSubtitle, playerIndex, 0, string.Empty, speaker ?? string.Empty, line ?? string.Empty,
			string.Empty, null, Vector3.Zero, Vector3.Zero, Vector3.Zero, 0, 0, 0f, 0f, MathF.Max(durationSeconds, 0f), false);
	}

	public void SetScreenFade(int playerIndex, float alpha, float durationSeconds)
	{
		if (!CanAddressPresentation(playerIndex, "fade the screen")) return;

		float clampedAlpha = float.IsFinite(alpha) ? Math.Clamp(alpha, 0f, 1f) : 0f;
		_presentation.Write(PresentationKind.ScreenFadeSet, playerIndex, 0, string.Empty, string.Empty, string.Empty, string.Empty,
			null, Vector3.Zero, Vector3.Zero, Vector3.Zero, 0, 0, clampedAlpha, 0f, MathF.Max(durationSeconds, 0f), false);
	}

	private bool CanAddressCamera(int playerIndex, string description) => CanAddressSeat(playerIndex, description);

	private bool CanAddressPresentation(int playerIndex, string description) => CanAddressSeat(playerIndex, description);

	private bool CanAddressSeat(int playerIndex, string description)
	{
		if (playerIndex == IGameAPI.EveryPlayer) return true;
		if (playerIndex > 0 && playerIndex < EcsSharedMemory.MAX_PLAYERS) return true;

		_log.Write($"a map asked player {playerIndex} to {description}, which is not a seat a match can have");
		return false;
	}

	private static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
