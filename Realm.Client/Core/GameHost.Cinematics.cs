using System;
using Godot;
using Realm.Client.Services;
using Realm.Ecs;
using Realm.Shared.Network;

namespace Realm.Client.Core;

public partial class GameHost
{
	private CinematicOverlay? _cinematicOverlay;

	private CinematicOverlay Cinematic
	{
		get
		{
			if (GodotObject.IsInstanceValid(_cinematicOverlay)) return _cinematicOverlay!;

			var overlay = new CinematicOverlay
			{
				Name = "CinematicOverlay_CanvasLayer",
				Layer = 90
			};

			AddChild(overlay);
			_cinematicOverlay = overlay;
			return overlay;
		}
	}

	private CameraControl? CinematicCamera => MainCamera ?? GetTree().Root.GetNodeOrNull<CameraControl>("Main/Camera3D");

	public void HoldCinematicCameraInternal(bool held)
	{
		Callable.From(() => CinematicCamera?.SetScriptCameraHeld(held)).CallDeferred();
	}

	public void MoveCinematicCameraInternal(Vector3 position, Vector3 lookAt, float durationSeconds)
	{
		Callable.From(() => CinematicCamera?.BeginScriptCameraMoveTo(position, lookAt, durationSeconds)).CallDeferred();
	}

	public void FollowUnitCinematicCameraInternal(int serverUnitId, float distance, float height, float yawOffsetDegrees, bool alignToUnitFacing, float smoothingSeconds, float lookAtHeight)
	{
		Callable.From(() =>
		{
			CameraControl? camera = CinematicCamera;
			if (camera == null) return;

			if (!TryResolveCinematicFollowUnit(serverUnitId, out Unit3D? unit))
			{
				camera.SetPendingScriptFollow(serverUnitId, distance, height, yawOffsetDegrees, alignToUnitFacing, smoothingSeconds, lookAtHeight);
				return;
			}

			camera.BeginScriptCameraFollowUnit(unit, distance, height, yawOffsetDegrees, alignToUnitFacing, smoothingSeconds, lookAtHeight);
		}).CallDeferred();
	}

	public void StopCinematicCameraFollowInternal()
	{
		Callable.From(() => CinematicCamera?.StopScriptCameraFollow()).CallDeferred();
	}

	public void ReleaseCinematicCameraInternal()
	{
		Callable.From(() => CinematicCamera?.ReleaseScriptCamera()).CallDeferred();
	}

	public void SetCinematicBarsInternal(bool visible)
	{
		Callable.From(() => Cinematic.SetBarsVisible(visible)).CallDeferred();
	}

	public void ShowCinematicSubtitleInternal(string speaker, string line, float durationSeconds)
	{
		Callable.From(() => Cinematic.ShowSubtitle(speaker, line, durationSeconds)).CallDeferred();
	}

	public void SetCinematicFadeInternal(float alpha, float durationSeconds)
	{
		Callable.From(() => Cinematic.SetFade(alpha, durationSeconds)).CallDeferred();
	}

	public void ClearCinematicOverlayInternal()
	{
		Callable.From(() =>
		{
			if (!GodotObject.IsInstanceValid(_cinematicOverlay)) return;

			_cinematicOverlay!.ClearContent();
		}).CallDeferred();
	}

	private bool TryResolveCinematicFollowUnit(int serverUnitId, out Unit3D? unit)
	{
		unit = null;
		if (serverUnitId <= 0) return false;
		if (!TryGetLocalEntity(serverUnitId, out Entity localEntity)) return false;
		if (!TryGetUnit3D(localEntity, out Unit3D? resolved)) return false;
		if (!GodotObject.IsInstanceValid(resolved)) return false;

		unit = resolved;
		return true;
	}

	private void ApplyCinematicPresentation(in PresentationMessage message)
	{
		bool everyPlayer = message.PlayerIndex < 0;

		switch ((PresentationKind)message.Kind)
		{
			case PresentationKind.CameraScriptLockChanged:
				if (everyPlayer || GameContext.PerspectiveFilter.CanControl(message.PlayerIndex)) HoldCinematicCameraInternal(message.Flag);
				break;

			case PresentationKind.CameraScriptMoveTo:
			{
				var position = new Vector3(message.Position.X, message.Position.Y, message.Position.Z);
				var lookAt = new Vector3(message.Secondary.X, message.Secondary.Y, message.Secondary.Z);
				if (everyPlayer || GameContext.PerspectiveFilter.CanControl(message.PlayerIndex)) MoveCinematicCameraInternal(position, lookAt, message.Duration);
				break;
			}

			case PresentationKind.CameraScriptFollowUnit:
				if (everyPlayer || GameContext.PerspectiveFilter.CanControl(message.PlayerIndex))
				{
					FollowUnitCinematicCameraInternal(message.Handle, message.Position.X, message.Position.Y, message.Position.Z, message.Flag, message.Duration, message.Value);
				}

				break;

			case PresentationKind.CameraScriptFollowStopped:
				if (everyPlayer || GameContext.PerspectiveFilter.CanControl(message.PlayerIndex)) StopCinematicCameraFollowInternal();
				break;

			case PresentationKind.CameraScriptReleased:
				if (everyPlayer || GameContext.PerspectiveFilter.CanControl(message.PlayerIndex)) ReleaseCinematicCameraInternal();
				break;

			case PresentationKind.CinematicBarsVisibility:
				SetCinematicBarsInternal(message.Flag);
				break;

			case PresentationKind.CinematicSubtitle:
				ShowCinematicSubtitleInternal(message.Text, message.Text2, message.Duration);
				break;

			case PresentationKind.ScreenFadeSet:
				SetCinematicFadeInternal(message.Value, message.Duration);
				break;
		}
	}
}
