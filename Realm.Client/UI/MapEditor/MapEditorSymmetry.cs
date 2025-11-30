using System;
using Godot;
using Realm.Client.Services;
using Realm.Ecs.Components.Core;

namespace Realm.Client.UI.MapEditor;

public sealed record SymmetryHooks(
	Action RefreshMirrorDropdowns,
	Action RefreshSymmetrySubControls,
	Action RefreshSpokeLabel,
	Action RefreshRingLabel,
	Action ExpandViewportAccordion,
	Action<string> Feedback);

public sealed class MapEditorSymmetry
{
	private readonly SymmetryHooks _hooks;

	public MapEditorSymmetry(SymmetryHooks hooks)
	{
		_hooks = hooks;
	}

	public void SetMirrorMode(MirrorMode mode)
	{
		GameContext.EditorService.SetMirrorModeDomain(mode);
		_hooks.RefreshMirrorDropdowns();
		_hooks.RefreshSymmetrySubControls();
		_hooks.RefreshSpokeLabel();
		if (mode == MirrorMode.Rotational)
		{
			_hooks.ExpandViewportAccordion();
		}

		string modeName = mode == MirrorMode.Both ? "QUAD" : mode.ToString().ToUpperInvariant();
		_hooks.Feedback(string.Format(TranslationServer.Translate("Mirroring: {0}"), modeName));
	}

	public void SetSymmetrySpokes(int spokes)
	{
		GameContext.EditorService.SetSymmetrySpokesDomain(spokes);
		_hooks.RefreshSpokeLabel();
		_hooks.RefreshMirrorDropdowns();
		_hooks.Feedback(string.Format(TranslationServer.Translate("Symmetry Spokes: {0}-way"), spokes));
	}

	public void SetPolarRingSpacing(float spacing)
	{
		GameContext.EditorService.SetPolarRingSpacingDomain(spacing);
		_hooks.RefreshRingLabel();
		_hooks.Feedback(string.Format(TranslationServer.Translate("Polar Ring Spacing: {0:F0} tiles"), spacing));
	}

	public void SetPolarSpokesView(int spokes)
	{
		if (GameContext.Host == null) return;
		if (GameContext.Host.EditorMirrorMode == MirrorMode.Rotational)
		{
			SetSymmetrySpokes(spokes);
			return;
		}

		GameContext.EditorService.SetPolarSpokesDomain(spokes);
		_hooks.RefreshSpokeLabel();
		_hooks.Feedback(string.Format(TranslationServer.Translate("Polar Spokes: {0}-way"), spokes));
	}
}
