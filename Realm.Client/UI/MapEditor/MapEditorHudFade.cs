using System;
using System.Collections.Generic;
using Godot;
using static Godot.Control;

namespace Realm.Client.UI.MapEditor;

public sealed record HudFadeHooks(
	Node Owner,
	Control? TopLeftBox,
	Control? PanelLeft,
	Control? PanelRight,
	Control? TopBar,
	Control? MeasurementPanel,
	Control? ScreenFrame,
	IReadOnlyCollection<Control> Cards,
	Func<bool> HideHudDuringToolUsage);

public sealed class MapEditorHudFade
{
	private readonly HudFadeHooks _hooks;
	private readonly Dictionary<Control, MouseFilterEnum> _savedFilters = new();
	private Tween? _tween;

	public MapEditorHudFade(HudFadeHooks hooks) => _hooks = hooks;

	public bool IsActive { get; private set; }

	public void SetInteractionActive(bool active)
	{
		if (IsActive == active) return;
		IsActive = active;

		if (!_hooks.HideHudDuringToolUsage() && active)
		{
			return;
		}

		UpdateMouseFilters(active);
		Animate(active);
	}

	public void Release()
	{
		if (_tween != null && _tween.IsValid())
		{
			_tween.Kill();
		}

		RestoreFilters();
	}

	private void UpdateMouseFilters(bool active)
	{
		if (active)
		{
			_savedFilters.Clear();
			IgnoreRecursive(_hooks.PanelLeft);
			IgnoreRecursive(_hooks.PanelRight);
			IgnoreRecursive(_hooks.TopLeftBox);
			IgnoreRecursive(_hooks.TopBar);

			foreach (var card in _hooks.Cards)
			{
				IgnoreRecursive(card);
			}
		}
		else
		{
			RestoreFilters();
		}
	}

	private void RestoreFilters()
	{
		foreach (var (ctrl, filter) in _savedFilters)
		{
			if (GodotObject.IsInstanceValid(ctrl))
			{
				ctrl.MouseFilter = filter;
			}
		}

		_savedFilters.Clear();
	}

	private void IgnoreRecursive(Node? node)
	{
		if (node == null || !GodotObject.IsInstanceValid(node)) return;

		if (node is Control ctrl && ctrl.MouseFilter != MouseFilterEnum.Ignore)
		{
			_savedFilters[ctrl] = ctrl.MouseFilter;
			ctrl.MouseFilter = MouseFilterEnum.Ignore;
		}

		foreach (Node child in node.GetChildren())
		{
			IgnoreRecursive(child);
		}
	}

	private void Animate(bool active)
	{
		if (_tween != null && _tween.IsValid())
		{
			_tween.Kill();
		}

		_tween = _hooks.Owner.CreateTween();
		_tween.SetParallel(true);
		float targetAlpha = (active && _hooks.HideHudDuringToolUsage()) ? 0.0f : 1.0f;
		float duration = 0.35f;

		TweenElement(_hooks.TopLeftBox, targetAlpha, duration);
		TweenElement(_hooks.PanelLeft, targetAlpha, duration);
		TweenElement(_hooks.PanelRight, targetAlpha, duration);
		TweenElement(_hooks.TopBar, targetAlpha, duration);
		TweenElement(_hooks.MeasurementPanel, targetAlpha, duration);
		TweenElement(_hooks.ScreenFrame, targetAlpha, duration);

		foreach (var card in _hooks.Cards)
		{
			TweenElement(card, targetAlpha, duration);
		}
	}

	private void TweenElement(Control? element, float targetAlpha, float duration)
	{
		if (!GodotObject.IsInstanceValid(element) || _tween == null) return;

		_tween.TweenProperty(element, "modulate:a", targetAlpha, duration)
			.SetTrans(Tween.TransitionType.Cubic)
			.SetEase(Tween.EaseType.Out);
	}
}
