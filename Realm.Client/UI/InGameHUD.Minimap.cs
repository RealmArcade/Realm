
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Realm.Ecs;
using Godot;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Client.ReplaySystem;
using Realm.Client.Services;
using Realm.Client.UI.InGame;
using Realm.Client.Utils;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Terrain;
using Realm.Ecs.Services;
using Vector3 = Godot.Vector3;
using static Godot.Control;
using static Godot.CanvasItem;


namespace Realm.Client.UI;

public partial class InGameHUD
{
	private void UpdateShroudMinimapTimer(double delta)
	{
		_shroudMinimapRefreshTimer += (float)delta;
		if (_shroudMinimapRefreshTimer >= 0.1f)
		{
			_shroudMinimapRefreshTimer = 0f;
			QueueMinimapRedraw();
		}
	}

	public void QueueMinimapRedraw() => MinimapCapture.QueueRedraw();

	private const float FeedbackHoldSeconds = 0.5f;

	private const float FeedbackFadeSeconds = 1.5f;

	private const float MapMessageHoldSeconds = 6f;

	private const int FeedbackWarningOutlineSize = 6;

	private static readonly Color FeedbackWarningColor = new(1.0f, 0.25f, 0.2f);

	private static readonly Color FeedbackWarningOutlineColor = new(0.0f, 0.0f, 0.0f, 0.85f);

	private Tween? _feedbackTween;

	public void ShowFeedbackText(string text, Color color)
	{
		ShowFeedbackMessage(text, color, isWarning: false);
	}

	public void ShowMapMessageText(string text, Color color)
	{
		ShowFeedbackMessage(text, color, isWarning: false, MapMessageHoldSeconds);
	}

	public void ShowFeedbackWarning(string text)
	{
		ShowFeedbackMessage(text, FeedbackWarningColor, isWarning: true);
		GameContext.UserInterface?.PlayWarningSound();
	}

	private void ShowFeedbackMessage(string text, Color color, bool isWarning, float holdSeconds = FeedbackHoldSeconds)
	{
		_feedbackTween?.Kill();
		_feedbackTween = null;

		_feedbackLabel.Text = UIHelper.StripBbCode(TranslationServer.Translate(text));
		_feedbackLabel.AddThemeColorOverride("font_color", color);
		_feedbackLabel.AddThemeConstantOverride("outline_size", isWarning ? FeedbackWarningOutlineSize : 0);
		_feedbackLabel.AddThemeColorOverride("font_outline_color", FeedbackWarningOutlineColor);

		_feedbackLabel.Modulate = Colors.White;

		_feedbackTween = CreateTween();
		_feedbackTween.TweenProperty(_feedbackLabel, "modulate:a", 0.0f, FeedbackFadeSeconds).SetDelay(holdSeconds);
	}

	public void ToggleMinimapTerrain()
	{
		_viewModel.ShowMinimapTerrain = !_viewModel.ShowMinimapTerrain;
	}

	public void ToggleMinimapColorScheme()
	{
		_viewModel.MinimapColorScheme = _viewModel.MinimapColorScheme == MinimapColorScheme.TeamColors
			? MinimapColorScheme.PlayerColors
			: MinimapColorScheme.TeamColors;

		string schemeName = _viewModel.MinimapColorScheme == MinimapColorScheme.TeamColors
			? TranslationServer.Translate("Team Colors")
			: TranslationServer.Translate("Player Colors");

		ShowFeedbackText(string.Format(TranslationServer.Translate("Minimap Colors: {0}"), schemeName), UIStyle.ColorGold);
		QueueMinimapRedraw();
	}

	private void SetupPortrait() => PortraitFrameSetup.Prepare(this);

	private void CenterCameraOnSelectedUnit()
	{
		var selected = GameContext.Host?.SelectedUnits;
		if (selected != null && selected.Count > 0)
		{
			int idx = GameContext.Host != null ? GameContext.Host.CycleSelectionIndex : 0;
			if (idx >= 0 && idx < selected.Count)
				CenterCameraOnUnit(selected[idx]);
		}
	}

	private void CenterCameraOnUnit(Unit3D unit)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit)) return;
		if (_camera3D != null && GodotObject.IsInstanceValid(_camera3D))
		{
			_camera3D.GlobalPosition = new Vector3(unit.GlobalPosition.X, _camera3D.GlobalPosition.Y, unit.GlobalPosition.Z + 25f);
			ShowFeedbackText(string.Format(TranslationServer.Translate("Camera → {0}"), unit.UnitId.ToUpper()), new Color(0.9f, 0.8f, 0.5f));
		}
	}
}
