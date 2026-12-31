using System;
using Godot;
using Realm.Client.Utils;

namespace Realm.Client.UI.MapEditor;

public class AssetPreviewViewportConfig
{
	public float DefaultYawDegrees { get; set; } = ModelPreviewFraming.DefaultYawDegrees;
	public float DefaultPitchDegrees { get; set; } = ModelPreviewFraming.DefaultPitchDegrees;
	public Vector3 DefaultTargetPosition { get; set; } = Vector3.Zero;
	public float FallbackDistance { get; set; } = ModelPreviewFraming.DefaultFallbackDistance;
	public float FieldOfViewDegrees { get; set; } = 75.0f;
	public bool EnableGrid { get; set; } = true;
}

[GlobalClass]
public partial class AssetPreviewViewport : VBoxContainer
{
	private const float OrbitSensitivity = 0.01f;
	private const float PanSensitivity = 0.0025f;
	private const float ZoomStepFactor = 1.15f;
	private const float MinimumZoomFactor = 0.15f;
	private const float MaximumZoomFactor = 6.0f;
	private const float CameraNearPlane = 0.005f;
	private const float CameraFarPlane = 1000.0f;
	private const float MinimumSpeed = 0.1f;
	private const float MaximumSpeed = 3.0f;
	private const float DefaultSpeed = 1.0f;
	private const float GridSize = 24.0f;

	private static readonly Vector3[] LightPresetRotations =
	{
		new Vector3(-30, 30, 0),
		new Vector3(-45, -60, 0),
		new Vector3(-60, 120, 0),
		new Vector3(-15, -150, 0)
	};

	private SubViewportContainer _viewportContainer = null!;
	private SubViewport _subViewport = null!;
	private Camera3D _camera = null!;
	private DirectionalLight3D _light = null!;
	private Node3D _sceneRoot = null!;
	private MeshInstance3D _groundGrid = null!;
	private HFlowContainer _toolbar = null!;
	private HBoxContainer _playerColorRow = null!;
	private OptionButton _playerColorSelect = null!;
	private Button _playButton = null!;
	private Button _pauseButton = null!;
	private Button _stopButton = null!;
	private Button _stepBackwardButton = null!;
	private Button _stepForwardButton = null!;
	private OptionButton _animationSelect = null!;
	private HSlider _speedSlider = null!;
	private Label _speedLabel = null!;
	private Label _speedValueLabel = null!;

	private Font? _iconFont;
	private bool _isUpdatingSpeed;
	private int _lightPresetIndex;
	private int _playerColorIndex = PlayerColorConfig.NEUTRAL_PLAYER_INDEX;

	private float _defaultYaw = Mathf.DegToRad(ModelPreviewFraming.DefaultYawDegrees);
	private float _defaultPitch = Mathf.DegToRad(ModelPreviewFraming.DefaultPitchDegrees);
	private Vector3 _defaultTargetPosition = Vector3.Zero;
	private float _fallbackDistance = ModelPreviewFraming.DefaultFallbackDistance;

	private float _cameraYaw = Mathf.DegToRad(ModelPreviewFraming.DefaultYawDegrees);
	private float _cameraPitch = Mathf.DegToRad(ModelPreviewFraming.DefaultPitchDegrees);
	private Vector3 _targetPosition = Vector3.Zero;
	private float _cameraDistance = ModelPreviewFraming.DefaultFallbackDistance;
	private bool _isOrbiting;
	private bool _isPanning;
	private Vector2 _lastMousePosition;

	private Node3D? _assetRoot;
	private AnimationPlayer? _autoAnimationPlayer;
	private string _selectedAnimationName = string.Empty;

	private bool _hasCustomPlayback;
	private Action? _customPlay;
	private Action? _customPause;
	private Action? _customStop;
	private Action? _customStepBackward;
	private Action? _customStepForward;
	private Action<float>? _customSetSpeed;

	public SubViewportContainer ViewportContainer => _viewportContainer;
	public SubViewport SubViewport => _subViewport;
	public Camera3D Camera => _camera;
	public DirectionalLight3D Light => _light;
	public Node3D SceneRoot => _sceneRoot;
	public Aabb FramedBounds { get; private set; }
	public bool HasUserAdjustedCamera { get; private set; }
	public Func<InputEvent, bool>? InputInterceptor { get; set; }

	public AssetPreviewViewport()
	{
		Name = "AssetPreviewViewport_VBoxContainer";
		AddThemeConstantOverride("separation", 4);
		SizeFlagsHorizontal = SizeFlags.ExpandFill;
		BuildViewport();
		BuildToolbar();
		UpdateCameraTransform();
	}

	public void Configure(AssetPreviewViewportConfig? config, Font? iconFont)
	{
		AssetPreviewViewportConfig effectiveConfig = config ?? new AssetPreviewViewportConfig();
		_iconFont = iconFont;
		ApplyToolbarFont();

		_defaultYaw = Mathf.DegToRad(effectiveConfig.DefaultYawDegrees);
		_defaultPitch = Mathf.DegToRad(effectiveConfig.DefaultPitchDegrees);
		_defaultTargetPosition = effectiveConfig.DefaultTargetPosition;
		_fallbackDistance = Mathf.Max(0.1f, effectiveConfig.FallbackDistance);
		_camera.Fov = Mathf.Clamp(effectiveConfig.FieldOfViewDegrees, 1.0f, 179.0f);
		_groundGrid.Visible = effectiveConfig.EnableGrid;

		ResetCameraDefault();
	}

	public void SetMinimumPreviewSize(Vector2 minimumSize)
	{
		CustomMinimumSize = minimumSize;
		_viewportContainer.CustomMinimumSize = new Vector2(0.0f, Mathf.Max(120.0f, minimumSize.Y));
		if (minimumSize.X > 0.0f && minimumSize.Y > 0.0f)
		{
			_subViewport.Size = new Vector2I((int)minimumSize.X, (int)minimumSize.Y);
		}
	}

	public void SetDefaultCamera(float yawDegrees, float pitchDegrees, Vector3 targetPosition, float fallbackDistance)
	{
		_defaultYaw = Mathf.DegToRad(yawDegrees);
		_defaultPitch = Mathf.DegToRad(pitchDegrees);
		_defaultTargetPosition = targetPosition;
		_fallbackDistance = Mathf.Max(0.1f, fallbackDistance);
		FramedBounds = new Aabb();
		_targetPosition = targetPosition;
		HasUserAdjustedCamera = false;
	}

	public void SetViewportVisible(bool visible)
	{
		Visible = visible;
	}

	public Button AddToolbarButton(
		string nodeName,
		string text,
		string tooltipText,
		Action onPressed,
		int fontSize = 10,
		Vector2? minimumSize = null)
	{
		var button = UIStyle.CreateBareButton(nodeName);
		button.Text = text;
		if (_iconFont != null)
		{
			button.AddThemeFontOverride("font", _iconFont);
		}

		button.AddThemeFontSizeOverride("font_size", fontSize);
		button.FocusMode = FocusModeEnum.None;
		if (minimumSize.HasValue)
		{
			button.CustomMinimumSize = minimumSize.Value;
		}

		if (!string.IsNullOrEmpty(tooltipText))
		{
			button.TooltipText = tooltipText;
		}

		button.Pressed += onPressed;
		_toolbar.AddChild(button);
		return button;
	}

	public void SetPlaybackCallbacks(
		Action play,
		Action pause,
		Action? stop = null,
		Action? stepBackward = null,
		Action? stepForward = null,
		Action<float>? setSpeed = null,
		float initialSpeed = DefaultSpeed)
	{
		_hasCustomPlayback = true;
		_customPlay = play;
		_customPause = pause;
		_customStop = stop;
		_customStepBackward = stepBackward;
		_customStepForward = stepForward;
		_customSetSpeed = setSpeed;

		_autoAnimationPlayer = null;
		_animationSelect.Clear();
		_selectedAnimationName = string.Empty;

		SetSpeedSliderValue(initialSpeed);
		UpdatePlaybackControlsVisibility();
	}

	public void ClearPlaybackCallbacks()
	{
		_hasCustomPlayback = false;
		_customPlay = null;
		_customPause = null;
		_customStop = null;
		_customStepBackward = null;
		_customStepForward = null;
		_customSetSpeed = null;
		RefreshAssetCapabilities(IsValidAssetRoot(_assetRoot) ? _assetRoot : null);
	}

	public void ClearPreviewAssetState()
	{
		_assetRoot = null;
		_autoAnimationPlayer = null;
		_selectedAnimationName = string.Empty;
		FramedBounds = new Aabb();
		_targetPosition = _defaultTargetPosition;
		HasUserAdjustedCamera = false;
		_animationSelect.Clear();
		_playerColorRow.Visible = false;
		UpdatePlaybackControlsVisibility();
	}

	public void FrameCameraOnNode(Node3D? rootNode)
	{
		if (rootNode == null || !IsValidAssetRoot(rootNode) || !GodotObject.IsInstanceValid(_camera))
		{
			return;
		}

		RefreshAssetCapabilities(rootNode);

		Aabb modelBounds = ModelPreviewFraming.ComputeVisibleBounds(rootNode);
		if (ModelPreviewFraming.HasUsableBounds(modelBounds))
		{
			FramedBounds = modelBounds;
			_targetPosition = ModelPreviewFraming.ComputeFramedCenter(modelBounds);
			_cameraDistance = ComputeFramedDistance(_cameraYaw, _cameraPitch);
		}
		else
		{
			FramedBounds = new Aabb();
			_targetPosition = _defaultTargetPosition;
			_cameraDistance = ComputeFramedDistance(_cameraYaw, _cameraPitch);
		}

		HasUserAdjustedCamera = false;
		UpdateCameraTransform();
	}

	public void SetCameraPreset(float yawDegrees, float pitchDegrees)
	{
		_cameraYaw = Mathf.DegToRad(yawDegrees);
		_cameraPitch = Mathf.DegToRad(pitchDegrees);
		HasUserAdjustedCamera = false;
		_cameraDistance = ComputeFramedDistance(_cameraYaw, _cameraPitch);
		UpdateCameraTransform();
	}

	public void ResetCameraDefault()
	{
		_targetPosition = ModelPreviewFraming.HasUsableBounds(FramedBounds)
			? ModelPreviewFraming.ComputeFramedCenter(FramedBounds)
			: _defaultTargetPosition;
		_cameraDistance = ComputeFramedDistance(_defaultYaw, _defaultPitch);
		_cameraYaw = _defaultYaw;
		_cameraPitch = _defaultPitch;
		HasUserAdjustedCamera = false;
		UpdateCameraTransform();
	}

	public void ZoomCamera(float direction)
	{
		HasUserAdjustedCamera = true;
		float factor = direction > 0.0f ? ZoomStepFactor : 1.0f / ZoomStepFactor;
		float referenceDistance = ComputeFramedDistance(_defaultYaw, _defaultPitch);
		float minimumDistance = Mathf.Max(ModelPreviewFraming.MinimumCameraDistance, referenceDistance * MinimumZoomFactor);
		float maximumDistance = Mathf.Min(ModelPreviewFraming.MaximumCameraDistance, referenceDistance * MaximumZoomFactor);
		_cameraDistance = Mathf.Clamp(_cameraDistance * factor, minimumDistance, maximumDistance);
		UpdateCameraTransform();
	}

	public void UpdateCameraTransform()
	{
		if (_camera == null || !GodotObject.IsInstanceValid(_camera))
		{
			return;
		}

		_cameraPitch = Mathf.Clamp(_cameraPitch, -1.45f, 1.45f);
		Vector3 offset = ModelPreviewFraming.ComputeCameraOffset(_cameraDistance, _cameraYaw, _cameraPitch);
		Vector3 newPosition = _targetPosition + offset;
		_camera.Position = newPosition;

		if (newPosition.DistanceSquaredTo(_targetPosition) > 0.0001f)
		{
			Vector3 direction = (_targetPosition - newPosition).Normalized();
			Vector3 up = Mathf.Abs(direction.Dot(Vector3.Up)) > 0.99f ? Vector3.Forward : Vector3.Up;
			_camera.LookAtFromPosition(newPosition, _targetPosition, up);
		}
	}

	public void TogglePreviewLight()
	{
		if (_light == null || !GodotObject.IsInstanceValid(_light))
		{
			return;
		}

		_lightPresetIndex = (_lightPresetIndex + 1) % LightPresetRotations.Length;
		_light.RotationDegrees = LightPresetRotations[_lightPresetIndex];
	}

	private void BuildViewport()
	{
		_viewportContainer = new SubViewportContainer();
		_viewportContainer.Name = "PreviewViewportContainer_SubViewportContainer";
		_viewportContainer.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_viewportContainer.SizeFlagsVertical = SizeFlags.ExpandFill;
		_viewportContainer.Stretch = true;
		_viewportContainer.MouseDefaultCursorShape = CursorShape.Cross;
		_viewportContainer.GuiInput += OnViewportContainerGuiInput;
		AddChild(_viewportContainer);

		_subViewport = new SubViewport();
		_subViewport.Name = "PreviewSubViewport_SubViewport";
		_subViewport.Size = new Vector2I(480, 220);
		_subViewport.TransparentBg = false;
		_subViewport.OwnWorld3D = true;
		_subViewport.SizeChanged += OnSubViewportSizeChanged;
		_viewportContainer.AddChild(_subViewport);

		var world = new World3D();
		var environment = new Godot.Environment
		{
			BackgroundMode = Godot.Environment.BGMode.Color,
			BackgroundColor = new Color(0.11f, 0.13f, 0.17f),
			AmbientLightSource = Godot.Environment.AmbientSource.Color,
			AmbientLightColor = new Color(0.60f, 0.60f, 0.65f),
			AmbientLightEnergy = 0.75f
		};
		world.Environment = environment;
		_subViewport.World3D = world;

		_light = new DirectionalLight3D();
		_light.Name = "PreviewLight_DirectionalLight3D";
		_light.RotationDegrees = LightPresetRotations[0];
		_light.LightEnergy = 0.75f;
		_subViewport.AddChild(_light);

		_camera = new Camera3D();
		_camera.Name = "PreviewCamera_Camera3D";
		_camera.Current = true;
		_camera.Fov = 75.0f;
		_camera.Near = CameraNearPlane;
		_camera.Far = CameraFarPlane;
		_subViewport.AddChild(_camera);

		_sceneRoot = new Node3D();
		_sceneRoot.Name = "PreviewSceneRoot_Node3D";
		_subViewport.AddChild(_sceneRoot);

		_groundGrid = CreateGroundGrid();
		_subViewport.AddChild(_groundGrid);
	}

	private static MeshInstance3D CreateGroundGrid()
	{
		var groundGrid = new MeshInstance3D();
		groundGrid.Name = "PreviewGroundGrid_MeshInstance3D";
		groundGrid.Mesh = new PlaneMesh
		{
			Size = new Vector2(GridSize, GridSize),
			SubdivideWidth = (int)GridSize,
			SubdivideDepth = (int)GridSize
		};
		groundGrid.MaterialOverride = new StandardMaterial3D
		{
			AlbedoColor = new Color(0.12f, 0.14f, 0.18f, 0.85f),
			Roughness = 0.8f,
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha
		};
		groundGrid.Position = new Vector3(0.0f, -0.01f, 0.0f);
		groundGrid.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
		return groundGrid;
	}

	private void BuildToolbar()
	{
		_toolbar = new HFlowContainer();
		_toolbar.Name = "PreviewToolbar_HFlowContainer";
		_toolbar.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_toolbar.AddThemeConstantOverride("h_separation", 4);
		_toolbar.AddThemeConstantOverride("v_separation", 4);
		AddChild(_toolbar);

		AddToolbarButton("BtnCameraFront_Button", TranslationServer.Translate("Front"), TranslationServer.Translate("View front"), () => SetCameraPreset(0.0f, 0.0f), 10, new Vector2(0, 22));
		AddToolbarButton("BtnCameraSide_Button", TranslationServer.Translate("Side"), TranslationServer.Translate("View side"), () => SetCameraPreset(90.0f, 0.0f), 10, new Vector2(0, 22));
		AddToolbarButton("BtnCameraBack_Button", TranslationServer.Translate("Back"), TranslationServer.Translate("View back"), () => SetCameraPreset(180.0f, 0.0f), 10, new Vector2(0, 22));
		AddToolbarButton("BtnCameraIso_Button", TranslationServer.Translate("Iso"), TranslationServer.Translate("Isometric view"), () => SetCameraPreset(45.0f, 25.0f), 10, new Vector2(0, 22));
		AddToolbarButton("BtnCameraTop_Button", TranslationServer.Translate("Top"), TranslationServer.Translate("Top-down view"), () => SetCameraPreset(0.0f, 85.0f), 10, new Vector2(0, 22));
		AddToolbarButton("BtnCameraReset_Button", TranslationServer.Translate("⟲ Reset"), TranslationServer.Translate("Reset camera zoom and position"), ResetCameraDefault, 10, new Vector2(0, 22));
		AddToolbarButton("BtnCameraZoomIn_Button", UnicodeIcons.ZOOM_IN, TranslationServer.Translate("Zoom in"), () => ZoomCamera(-1.0f), 10, new Vector2(24, 22));
		AddToolbarButton("BtnCameraZoomOut_Button", UnicodeIcons.ZOOM_OUT, TranslationServer.Translate("Zoom out"), () => ZoomCamera(1.0f), 10, new Vector2(24, 22));
		AddToolbarButton("BtnCameraLight_Button", UnicodeIcons.SUN, TranslationServer.Translate("Toggle light angle"), TogglePreviewLight, 10, new Vector2(24, 22));

		BuildPlayerColorControls();
		BuildPlaybackControls();
	}

	private void BuildPlayerColorControls()
	{
		_playerColorRow = new HBoxContainer();
		_playerColorRow.Name = "PreviewPlayerColorRow_HBoxContainer";
		_playerColorRow.Visible = false;
		_playerColorRow.AddThemeConstantOverride("separation", 4);
		_toolbar.AddChild(_playerColorRow);

		var playerLabel = new Label();
		playerLabel.Name = "PreviewPlayerColorLabel_Label";
		playerLabel.Text = TranslationServer.Translate("Player");
		playerLabel.AddThemeFontSizeOverride("font_size", 10);
		playerLabel.VerticalAlignment = VerticalAlignment.Center;
		_playerColorRow.AddChild(playerLabel);

		_playerColorSelect = new OptionButton();
		_playerColorSelect.Name = "PreviewPlayerColorSelect_OptionButton";
		_playerColorSelect.CustomMinimumSize = new Vector2(0, 24);
		_playerColorSelect.FocusMode = FocusModeEnum.None;
		_playerColorSelect.Set("icon_max_width", 0);
		_playerColorSelect.AddThemeFontSizeOverride("font_size", 10);
		_playerColorSelect.TooltipText = TranslationServer.Translate("Preview the model with a player color mask");
		for (int index = 0; index < PlayerColorConfig.Palette.Length; index++)
		{
			_playerColorSelect.AddItem(PlayerColorConfig.GetPaletteLabel(index), index);
		}

		_playerColorSelect.Selected = _playerColorIndex;
		_playerColorSelect.ItemSelected += OnPlayerColorSelected;
		_playerColorRow.AddChild(_playerColorSelect);
	}

	private void BuildPlaybackControls()
	{
		_playButton = AddToolbarButton("BtnPreviewPlay_Button", UnicodeIcons.PLAY, TranslationServer.Translate("Play Animation"), OnPlayPressed, 10, new Vector2(26, 22));
		_pauseButton = AddToolbarButton("BtnPreviewPause_Button", UnicodeIcons.PAUSE, TranslationServer.Translate("Pause Animation"), OnPausePressed, 10, new Vector2(26, 22));
		_stopButton = AddToolbarButton("BtnPreviewStop_Button", UnicodeIcons.SQUARE, TranslationServer.Translate("Stop Animation"), OnStopPressed, 10, new Vector2(26, 22));
		_stepBackwardButton = AddToolbarButton("BtnPreviewStepBackward_Button", TranslationServer.Translate("-1F"), TranslationServer.Translate("Step 1 frame backward (1/30s)"), OnStepBackwardPressed, 10, new Vector2(0, 22));
		_stepForwardButton = AddToolbarButton("BtnPreviewStepForward_Button", TranslationServer.Translate("+1F"), TranslationServer.Translate("Step 1 frame forward (1/30s)"), OnStepForwardPressed, 10, new Vector2(0, 22));

		_animationSelect = new OptionButton();
		_animationSelect.Name = "PreviewAnimationSelect_OptionButton";
		_animationSelect.CustomMinimumSize = new Vector2(110, 24);
		_animationSelect.FocusMode = FocusModeEnum.None;
		_animationSelect.Set("icon_max_width", 0);
		_animationSelect.AddThemeFontSizeOverride("font_size", 10);
		_animationSelect.TooltipText = TranslationServer.Translate("Preview animation");
		_animationSelect.ItemSelected += OnAnimationSelected;
		_toolbar.AddChild(_animationSelect);

		_speedLabel = new Label();
		_speedLabel.Name = "PreviewSpeedLabel_Label";
		_speedLabel.Text = TranslationServer.Translate("Speed:");
		_speedLabel.AddThemeFontSizeOverride("font_size", 10);
		_speedLabel.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		_speedLabel.VerticalAlignment = VerticalAlignment.Center;
		_toolbar.AddChild(_speedLabel);

		_speedSlider = new HSlider();
		_speedSlider.Name = "PreviewSpeedSlider_HSlider";
		_speedSlider.MinValue = MinimumSpeed;
		_speedSlider.MaxValue = MaximumSpeed;
		_speedSlider.Step = 0.05;
		_speedSlider.Value = DefaultSpeed;
		_speedSlider.CustomMinimumSize = new Vector2(80, 0);
		_speedSlider.SizeFlagsVertical = SizeFlags.ShrinkCenter;
		_speedSlider.TooltipText = TranslationServer.Translate("Playback speed");
		_speedSlider.ValueChanged += OnSpeedChanged;
		_toolbar.AddChild(_speedSlider);

		_speedValueLabel = new Label();
		_speedValueLabel.Name = "PreviewSpeedValueLabel_Label";
		_speedValueLabel.Text = $"{DefaultSpeed:0.00}x";
		_speedValueLabel.CustomMinimumSize = new Vector2(38, 0);
		_speedValueLabel.AddThemeFontSizeOverride("font_size", 10);
		_speedValueLabel.VerticalAlignment = VerticalAlignment.Center;
		_toolbar.AddChild(_speedValueLabel);

		SetPlaybackControlsVisible(false);
	}

	private void ApplyToolbarFont()
	{
		if (_iconFont == null)
		{
			return;
		}

		ApplyToolbarFontRecursive(_toolbar);
	}

	private void ApplyToolbarFontRecursive(Node node)
	{
		if (node is Button button)
		{
			button.AddThemeFontOverride("font", _iconFont);
		}

		int childCount = node.GetChildCount();
		for (int index = 0; index < childCount; index++)
		{
			ApplyToolbarFontRecursive(node.GetChild(index));
		}
	}

	private void OnViewportContainerGuiInput(InputEvent @event)
	{
		if (InputInterceptor != null && InputInterceptor(@event))
		{
			return;
		}

		if (@event is InputEventMouseButton mouseButton)
		{
			HandleMouseButton(mouseButton);
		}
		else if (@event is InputEventMouseMotion mouseMotion)
		{
			HandleMouseMotion(mouseMotion);
		}
	}

	private void HandleMouseButton(InputEventMouseButton mouseButton)
	{
		if (mouseButton.ButtonIndex == MouseButton.Left || mouseButton.ButtonIndex == MouseButton.Right)
		{
			if (mouseButton.ButtonIndex == MouseButton.Right && (Input.IsKeyPressed(Key.Shift) || Input.IsKeyPressed(Key.Ctrl)))
			{
				_isPanning = mouseButton.Pressed;
			}
			else
			{
				_isOrbiting = mouseButton.Pressed;
			}

			_lastMousePosition = mouseButton.Position;
		}
		else if (mouseButton.ButtonIndex == MouseButton.Middle)
		{
			_isPanning = mouseButton.Pressed;
			_lastMousePosition = mouseButton.Position;
		}
		else if (mouseButton.ButtonIndex == MouseButton.WheelUp)
		{
			ZoomCamera(-1.0f);
		}
		else if (mouseButton.ButtonIndex == MouseButton.WheelDown)
		{
			ZoomCamera(1.0f);
		}
	}

	private void HandleMouseMotion(InputEventMouseMotion mouseMotion)
	{
		Vector2 delta = mouseMotion.Position - _lastMousePosition;
		_lastMousePosition = mouseMotion.Position;

		if (_isOrbiting)
		{
			HasUserAdjustedCamera = true;
			_cameraYaw -= delta.X * OrbitSensitivity;
			_cameraPitch -= delta.Y * OrbitSensitivity;
			UpdateCameraTransform();
		}
		else if (_isPanning && _camera != null && GodotObject.IsInstanceValid(_camera))
		{
			HasUserAdjustedCamera = true;
			Vector3 cameraRight = _camera.GlobalTransform.Basis.X;
			Vector3 cameraUp = _camera.GlobalTransform.Basis.Y;
			float panSpeed = _cameraDistance * PanSensitivity;
			_targetPosition -= (cameraRight * delta.X - cameraUp * delta.Y) * panSpeed;
			UpdateCameraTransform();
		}
	}

	private void OnSubViewportSizeChanged()
	{
		if (!ModelPreviewFraming.HasUsableBounds(FramedBounds))
		{
			return;
		}

		if (HasUserAdjustedCamera)
		{
			return;
		}

		_cameraDistance = ComputeFramedDistance(_cameraYaw, _cameraPitch);
		UpdateCameraTransform();
	}

	private float ComputeFramedDistance(float yawRadians, float pitchRadians)
	{
		if (!ModelPreviewFraming.HasUsableBounds(FramedBounds))
		{
			return _fallbackDistance;
		}

		float verticalFovDegrees = _camera != null && GodotObject.IsInstanceValid(_camera) ? _camera.Fov : 75.0f;
		float aspectRatio = GetViewportAspectRatio();
		return ModelPreviewFraming.ComputeCameraDistance(FramedBounds, verticalFovDegrees, aspectRatio, yawRadians, pitchRadians);
	}

	private float GetViewportAspectRatio()
	{
		if (_subViewport == null || !GodotObject.IsInstanceValid(_subViewport))
		{
			return 1.0f;
		}

		Vector2I viewportSize = _subViewport.Size;
		return viewportSize.Y > 0 ? (float)viewportSize.X / viewportSize.Y : 1.0f;
	}

	private void RefreshAssetCapabilities(Node3D? assetRoot)
	{
		_assetRoot = IsValidAssetRoot(assetRoot) ? assetRoot : null;

		if (_assetRoot == null)
		{
			_playerColorRow.Visible = false;
			if (!_hasCustomPlayback)
			{
				_autoAnimationPlayer = null;
				_selectedAnimationName = string.Empty;
				_animationSelect.Clear();
			}

			UpdatePlaybackControlsVisibility();
			return;
		}

		bool hasPlayerColorMask = ModelShaderManager.ModelHasPlayerMask(_assetRoot);
		_playerColorRow.Visible = hasPlayerColorMask;
		if (hasPlayerColorMask)
		{
			ApplyPlayerColor();
		}

		if (_hasCustomPlayback)
		{
			_autoAnimationPlayer = null;
			_animationSelect.Clear();
			_selectedAnimationName = string.Empty;
			UpdatePlaybackControlsVisibility();
			return;
		}

		AnimationPlayer? animationPlayer = FindAnimationPlayer(_assetRoot);
		SetupAutoAnimation(animationPlayer);
		UpdatePlaybackControlsVisibility();
	}

	private void SetupAutoAnimation(AnimationPlayer? animationPlayer)
	{
		_autoAnimationPlayer = animationPlayer;
		_selectedAnimationName = string.Empty;
		_animationSelect.Clear();

		if (animationPlayer == null || !GodotObject.IsInstanceValid(animationPlayer))
		{
			_autoAnimationPlayer = null;
			return;
		}

		string[] animationNames = animationPlayer.GetAnimationList();
		if (animationNames == null || animationNames.Length == 0)
		{
			_autoAnimationPlayer = null;
			return;
		}

		int selectedIndex = 0;
		for (int index = 0; index < animationNames.Length; index++)
		{
			string animationName = animationNames[index];
			_animationSelect.AddItem(animationName, index);
			if (animationName.Equals("Idle", StringComparison.OrdinalIgnoreCase))
			{
				selectedIndex = index;
			}
		}

		if (selectedIndex == 0)
		{
			for (int index = 0; index < animationNames.Length; index++)
			{
				if (animationNames[index].Contains("idle", StringComparison.OrdinalIgnoreCase))
				{
					selectedIndex = index;
					break;
				}
			}
		}

		_animationSelect.Selected = selectedIndex;
		_selectedAnimationName = animationNames[selectedIndex];
		PlayAutoAnimation(_selectedAnimationName);
	}

	private void PlayAutoAnimation(string animationName)
	{
		if (_autoAnimationPlayer == null || !GodotObject.IsInstanceValid(_autoAnimationPlayer) || string.IsNullOrEmpty(animationName))
		{
			return;
		}

		Godot.Animation? animation = _autoAnimationPlayer.GetAnimation(animationName);
		if (animation != null)
		{
			animation.LoopMode = Godot.Animation.LoopModeEnum.Linear;
		}

		_autoAnimationPlayer.SpeedScale = (float)_speedSlider.Value;
		_autoAnimationPlayer.Play(animationName);
	}

	private void UpdatePlaybackControlsVisibility()
	{
		bool hasAutoAnimation = !_hasCustomPlayback && _autoAnimationPlayer != null && GodotObject.IsInstanceValid(_autoAnimationPlayer);
		bool hasPlayback = _hasCustomPlayback || hasAutoAnimation;
		if (!hasPlayback)
		{
			SetPlaybackControlsVisible(false);
			return;
		}

		_playButton.Visible = true;
		_pauseButton.Visible = true;
		_stopButton.Visible = _hasCustomPlayback ? _customStop != null : hasAutoAnimation;
		_stepBackwardButton.Visible = _hasCustomPlayback && _customStepBackward != null;
		_stepForwardButton.Visible = _hasCustomPlayback && _customStepForward != null;
		_animationSelect.Visible = hasAutoAnimation && _animationSelect.ItemCount > 0;

		bool showSpeed = _hasCustomPlayback ? _customSetSpeed != null : hasAutoAnimation;
		_speedLabel.Visible = showSpeed;
		_speedSlider.Visible = showSpeed;
		_speedValueLabel.Visible = showSpeed;
	}

	private void SetPlaybackControlsVisible(bool visible)
	{
		_playButton.Visible = visible;
		_pauseButton.Visible = visible;
		_stopButton.Visible = visible;
		_stepBackwardButton.Visible = visible;
		_stepForwardButton.Visible = visible;
		_animationSelect.Visible = visible;
		_speedLabel.Visible = visible;
		_speedSlider.Visible = visible;
		_speedValueLabel.Visible = visible;
	}

	private void OnPlayPressed()
	{
		if (_hasCustomPlayback)
		{
			_customPlay?.Invoke();
			return;
		}

		if (_autoAnimationPlayer == null || !GodotObject.IsInstanceValid(_autoAnimationPlayer))
		{
			return;
		}

		if (!string.IsNullOrEmpty(_autoAnimationPlayer.CurrentAnimation) && _autoAnimationPlayer.CurrentAnimation == _selectedAnimationName)
		{
			_autoAnimationPlayer.Play();
		}
		else
		{
			PlayAutoAnimation(_selectedAnimationName);
		}
	}

	private void OnPausePressed()
	{
		if (_hasCustomPlayback)
		{
			_customPause?.Invoke();
			return;
		}

		if (_autoAnimationPlayer != null && GodotObject.IsInstanceValid(_autoAnimationPlayer))
		{
			_autoAnimationPlayer.Pause();
		}
	}

	private void OnStopPressed()
	{
		if (_hasCustomPlayback)
		{
			_customStop?.Invoke();
			return;
		}

		if (_autoAnimationPlayer != null && GodotObject.IsInstanceValid(_autoAnimationPlayer))
		{
			_autoAnimationPlayer.Stop(true);
		}
	}

	private void OnStepBackwardPressed()
	{
		if (_hasCustomPlayback)
		{
			_customStepBackward?.Invoke();
		}
	}

	private void OnStepForwardPressed()
	{
		if (_hasCustomPlayback)
		{
			_customStepForward?.Invoke();
		}
	}

	private void OnAnimationSelected(long index)
	{
		if (_autoAnimationPlayer == null || !GodotObject.IsInstanceValid(_autoAnimationPlayer))
		{
			return;
		}

		if (index < 0 || index >= _animationSelect.ItemCount)
		{
			return;
		}

		_selectedAnimationName = _animationSelect.GetItemText((int)index);
		PlayAutoAnimation(_selectedAnimationName);
	}

	private void OnSpeedChanged(double value)
	{
		if (_isUpdatingSpeed)
		{
			return;
		}

		_speedValueLabel.Text = $"{(float)value:0.00}x";
		if (_hasCustomPlayback)
		{
			_customSetSpeed?.Invoke((float)value);
			return;
		}

		if (_autoAnimationPlayer != null && GodotObject.IsInstanceValid(_autoAnimationPlayer))
		{
			_autoAnimationPlayer.SpeedScale = (float)value;
		}
	}

	private void SetSpeedSliderValue(float speed)
	{
		float clampedSpeed = Mathf.Clamp(speed, MinimumSpeed, MaximumSpeed);
		_isUpdatingSpeed = true;
		_speedSlider.Value = clampedSpeed;
		_speedValueLabel.Text = $"{clampedSpeed:0.00}x";
		_isUpdatingSpeed = false;
	}

	private void OnPlayerColorSelected(long index)
	{
		_playerColorIndex = Mathf.Clamp((int)index, 0, PlayerColorConfig.Palette.Length - 1);
		ApplyPlayerColor();
	}

	private void ApplyPlayerColor()
	{
		if (_assetRoot == null || !IsValidAssetRoot(_assetRoot))
		{
			return;
		}

		ModelShaderManager.ApplyPlayerColorShader(_assetRoot, PlayerColorConfig.GetColor(_playerColorIndex));
	}

	private static AnimationPlayer? FindAnimationPlayer(Node node)
	{
		if (node is AnimationPlayer animationPlayer)
		{
			return animationPlayer;
		}

		int childCount = node.GetChildCount();
		for (int index = 0; index < childCount; index++)
		{
			AnimationPlayer? found = FindAnimationPlayer(node.GetChild(index));
			if (found != null)
			{
				return found;
			}
		}

		return null;
	}

	private static bool IsValidAssetRoot(Node3D? node)
	{
		return node != null && GodotObject.IsInstanceValid(node);
	}
}
