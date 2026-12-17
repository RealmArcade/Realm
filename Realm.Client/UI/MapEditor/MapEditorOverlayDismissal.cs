using System;
using Godot;
using Realm.Client.Services;
using Realm.Client.UI;

namespace Realm.Client.UI.MapEditor;

public sealed record OverlayDismissalHooks(
	Node Owner,
	Control? ScaleMapDialog,
	Action CloseScaleMapDialog,
	Func<bool> CloseHelpPanel);

public sealed class MapEditorOverlayDismissal
{
	private readonly OverlayDismissalHooks _hooks;

	public MapEditorOverlayDismissal(OverlayDismissalHooks hooks) => _hooks = hooks;

	public bool CloseTopmost()
	{
		if (TryCloseConfirmationOverlay()) return true;
		if (TryCloseNodeOverlay("GenerationOverlay")) return true;
		if (TryCloseScaleMapDialog()) return true;
		if (TryCloseNodeOverlay("PublishInstructionsOverlay")) return true;
		if (TryCloseNodeOverlay("CreatorRegistrationOverlay")) return true;
		if (TryCloseAgreementOverlay()) return true;
		if (_hooks.CloseHelpPanel()) return true;

		if (FloatingDialogBase.HasAnyDialogOpen)
		{
			return FloatingDialogBase.CloseTopmostDialog();
		}

		return false;
	}

	private bool TryCloseConfirmationOverlay()
	{
		var confirmOverlay = _hooks.Owner.GetNodeOrNull<Control>("ConfirmationOverlay")
			?? GameContext.UserInterface?.GetNodeOrNull<Control>("ConfirmationOverlay");

		if (confirmOverlay is { } overlay && IsValidOverlay(overlay))
		{
			if (overlay.HasMeta("CancelAction"))
			{
				var action = overlay.GetMeta("CancelAction").AsCallable();
				action.Call();
			}
			else
			{
				confirmOverlay.QueueFree();
			}

			return true;
		}

		return false;
	}

	private bool TryCloseNodeOverlay(string nodeName)
	{
		var overlay = _hooks.Owner.GetNodeOrNull<Control>(nodeName);
		if (!IsValidOverlay(overlay)) return false;

		overlay!.QueueFree();
		return true;
	}

	private bool TryCloseScaleMapDialog()
	{
		if (!IsValidOverlay(_hooks.ScaleMapDialog)) return false;

		_hooks.CloseScaleMapDialog();
		return true;
	}

	private bool TryCloseAgreementOverlay()
	{
		var agreementOverlay = _hooks.Owner.GetNodeOrNull<Control>("AgreementOverlay");
		if (!IsValidOverlay(agreementOverlay)) return false;

		agreementOverlay!.QueueFree();
		GameContext.UserInterface?.TransitionTo(GameScreen.MainMenu);
		return true;
	}

	private static bool IsValidOverlay(Node? overlay)
	{
		return overlay != null && GodotObject.IsInstanceValid(overlay) && overlay.IsInsideTree() && !overlay.IsQueuedForDeletion();
	}
}
