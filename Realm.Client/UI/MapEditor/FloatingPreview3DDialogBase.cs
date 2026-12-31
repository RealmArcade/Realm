using System;
using Godot;

namespace Realm.Client.UI.MapEditor;

[GlobalClass]
public partial class FloatingPreview3DDialogBase : FloatingDialogBase
{
	public FloatingPreview3DDialogBase() { }

	protected AssetPreviewViewport PreviewViewport = null!;

	protected SubViewportContainer PreviewViewportContainer => PreviewViewport.ViewportContainer;
	protected SubViewport PreviewSubViewport => PreviewViewport?.SubViewport!;
	protected Camera3D PreviewCamera => PreviewViewport?.Camera!;
	protected DirectionalLight3D PreviewLight => PreviewViewport?.Light!;
	protected Node3D PreviewSceneRoot => PreviewViewport?.SceneRoot!;

	public SubViewport SubViewport => PreviewViewport.SubViewport;
	public Camera3D Camera => PreviewViewport.Camera;
	public DirectionalLight3D Light => PreviewViewport.Light;

	public FloatingPreview3DDialogBase(MapEditorHUD hud, string titleText, Vector2 minSize)
		: base(hud, titleText, minSize)
	{
	}

	public AssetPreviewViewport Add3DPreviewViewport(
		Control parent,
		Vector2 minSize,
		AssetPreviewViewportConfig? config = null)
	{
		PreviewViewport = new AssetPreviewViewport();
		PreviewViewport.SetMinimumPreviewSize(minSize);
		PreviewViewport.InputInterceptor = OnViewportGuiInput;
		parent.AddChild(PreviewViewport);
		PreviewViewport.Configure(config ?? new AssetPreviewViewportConfig(), Hud?.GetFontAwesomeFont());
		return PreviewViewport;
	}

	protected virtual bool OnViewportGuiInput(InputEvent @event)
	{
		return false;
	}

	public void SetCameraPreset(float yawDegrees, float pitchDegrees)
	{
		PreviewViewport.SetCameraPreset(yawDegrees, pitchDegrees);
	}

	public void ResetCameraDefault()
	{
		PreviewViewport.ResetCameraDefault();
	}

	public void ZoomCamera(float direction)
	{
		PreviewViewport.ZoomCamera(direction);
	}

	public void UpdateCameraTransform()
	{
		PreviewViewport.UpdateCameraTransform();
	}

	public void FrameCameraOnNode(Node3D rootNode)
	{
		PreviewViewport.FrameCameraOnNode(rootNode);
	}

	protected void CenterAndFrameNode(Node3D targetNode)
	{
		PreviewViewport.FrameCameraOnNode(targetNode);
	}

	public void TogglePreviewLight()
	{
		PreviewViewport.TogglePreviewLight();
	}
}
