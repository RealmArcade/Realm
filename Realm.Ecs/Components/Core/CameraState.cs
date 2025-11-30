using System.Runtime.InteropServices;
using System.Numerics;

namespace Realm.Ecs.Components.Core;

/// <summary>
///     Holds the state and configuration of the game camera.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct CameraState
{
	/// <summary>How far the camera pans per second at full input.</summary>
	public float MoveSpeed;

	/// <summary>How fast the zoom settles on its target height.</summary>
	public float ZoomSpeed;

	/// <summary>The nearest the camera may come to the ground, as a height.</summary>
	public float MinZoom;

	/// <summary>The furthest the camera may pull back, as a height.</summary>
	public float MaxZoom;

	/// <summary>The height one zoom notch adds or removes.</summary>
	public float ZoomStep;

	/// <summary>How many pixels from the window edge the cursor must reach before the camera starts to pan.</summary>
	public float EdgePanMargin;

	/// <summary>The byte behind <see cref="EnableEdgePanning" />, so the struct stays blittable.</summary>
	public byte EnableEdgePanningByte;

	/// <summary>Whether moving the cursor to the window edge pans the camera.</summary>
	public bool EnableEdgePanning
	{
		get => EnableEdgePanningByte != 0;
		set => EnableEdgePanningByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>The byte behind <see cref="IsLocked" />, so the struct stays blittable.</summary>
	public byte IsLockedByte;

	/// <summary>
	///     Whether camera input is refused. A cinematic or a modal panel locks the camera instead of leaving it to react to
	///     keys the user meant for the panel.
	/// </summary>
	public bool IsLocked
	{
		get => IsLockedByte != 0;
		set => IsLockedByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>The byte behind <see cref="IsFreeCamera" />, so the struct stays blittable.</summary>
	public byte IsFreeCameraByte;

	/// <summary>
	///     Whether the camera flies free of the terrain: it may pitch and roll anywhere and has no map bounds. The editor uses
	///     it to inspect a map from any side.
	/// </summary>
	public bool IsFreeCamera
	{
		get => IsFreeCameraByte != 0;
		set => IsFreeCameraByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>The left edge the camera may pan to, or null to use the map's own bounds.</summary>
	public float? LimitLeft;

	/// <summary>The right edge the camera may pan to, or null to use the map's own bounds.</summary>
	public float? LimitRight;

	/// <summary>The far edge the camera may pan to, or null to use the map's own bounds.</summary>
	public float? LimitTop;

	/// <summary>The near edge the camera may pan to, or null to use the map's own bounds.</summary>
	public float? LimitBottom;

	/// <summary>The height the camera is zooming toward.</summary>
	public float TargetHeight;

	/// <summary>The height the camera holds now, eased toward <see cref="TargetHeight" /> so a zoom step looks smooth.</summary>
	public float CurrentHeight;

	/// <summary>The byte behind <see cref="IsDraggingMouse" />, so the struct stays blittable.</summary>
	public byte IsDraggingMouseByte;

	/// <summary>Whether the user is dragging the map with the mouse, which pans the camera with the drag.</summary>
	public bool IsDraggingMouse
	{
		get => IsDraggingMouseByte != 0;
		set => IsDraggingMouseByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>Where the mouse was on the previous frame of a drag, in screen space.</summary>
	public Vector2 LastMousePosition;

	/// <summary>The rotation around the vertical axis the camera turns toward, in degrees.</summary>
	public float TargetYaw;

	/// <summary>The rotation around the vertical axis the camera holds now, in degrees.</summary>
	public float CurrentYaw;

	/// <summary>The downward tilt the camera turns toward, in degrees.</summary>
	public float TargetPitch;

	/// <summary>The downward tilt the camera holds now, in degrees.</summary>
	public float CurrentPitch;

	/// <summary>The byte behind <see cref="IsTopDown" />, so the struct stays blittable.</summary>
	public byte IsTopDownByte;

	/// <summary>Whether the camera looks straight down, which the editor toggles between the angled and the map view.</summary>
	public bool IsTopDown
	{
		get => IsTopDownByte != 0;
		set => IsTopDownByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>A temporary turn added to <see cref="CurrentYaw" />, in degrees, so a nudge key swings the view and returns.</summary>
	public float YawSwing;

	/// <summary>A temporary tilt added to <see cref="CurrentPitch" />, in degrees, so a nudge key swings the view and returns.</summary>
	public float PitchSwing;

	/// <summary>The first saved camera location a hotkey can return to.</summary>
	public CameraLocationSlot LocationSlot1;

	/// <summary>The second saved camera location a hotkey can return to.</summary>
	public CameraLocationSlot LocationSlot2;

	/// <summary>The third saved camera location a hotkey can return to.</summary>
	public CameraLocationSlot LocationSlot3;

	/// <summary>The fourth saved camera location a hotkey can return to.</summary>
	public CameraLocationSlot LocationSlot4;
}