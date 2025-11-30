using Godot;

namespace Realm.Client.UI.InGame;

public partial class ButtonPressFeedback : Node
{
	private const float PressedScale = 0.92f;
	private const float ClickPulseScale = 1.06f;
	private const float PressDuration = 0.06f;
	private const float ReleaseDuration = 0.09f;
	private const float PulseUpDuration = 0.05f;
	private const float PulseDownDuration = 0.1f;

	private Button _button = null!;
	private Tween? _tween;
	private bool _isDown;
	private bool _clicked;

	public static void Attach(Button button)
	{
		if (button.HasNode("PressFeedback")) return;
		button.AddChild(new ButtonPressFeedback { Name = "PressFeedback" });
	}

	public override void _Ready()
	{
		if (GetParent() is not Button button) return;

		_button = button;
		_button.ButtonDown += OnButtonDown;
		_button.ButtonUp += OnButtonUp;
		_button.Pressed += OnPressed;
		_button.MouseExited += OnMouseExited;
		_button.VisibilityChanged += OnVisibilityChanged;
	}

	private void OnButtonDown()
	{
		if (_button.Disabled) return;

		_isDown = true;
		_clicked = false;
		_button.PivotOffset = _button.Size * 0.5f;
		AnimateScale(PressedScale, PressDuration);
	}

	private void OnPressed()
	{
		if (_isDown)
		{
			_clicked = true;
			return;
		}

		PlayClickPulse();
	}

	private void OnButtonUp()
	{
		_isDown = false;
		if (_clicked)
		{
			_clicked = false;
			PlayClickPulse();
			return;
		}

		AnimateScale(1f, ReleaseDuration);
	}

	private void OnMouseExited()
	{
		if (!_isDown) return;

		_isDown = false;
		_clicked = false;
		AnimateScale(1f, ReleaseDuration);
	}

	private void OnVisibilityChanged()
	{
		if (_button.Visible) return;

		_isDown = false;
		_clicked = false;
		ResetScale();
	}

	private void PlayClickPulse()
	{
		_button.PivotOffset = _button.Size * 0.5f;
		KillTween();
		_tween = _button.CreateTween();
		_tween.TweenProperty(_button, "scale", new Vector2(ClickPulseScale, ClickPulseScale), PulseUpDuration)
			.SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
		_tween.TweenProperty(_button, "scale", Vector2.One, PulseDownDuration)
			.SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.InOut);
	}

	private void AnimateScale(float target, float duration)
	{
		KillTween();
		_tween = _button.CreateTween();
		_tween.TweenProperty(_button, "scale", new Vector2(target, target), duration)
			.SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
	}

	private void ResetScale()
	{
		KillTween();
		_button.Scale = Vector2.One;
	}

	private void KillTween()
	{
		if (_tween != null && _tween.IsValid()) _tween.Kill();
		_tween = null;
	}
}
