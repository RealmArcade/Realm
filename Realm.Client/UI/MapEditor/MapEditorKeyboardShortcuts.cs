using System;
using Godot;
using Realm.Client.Services;

namespace Realm.Client.UI.MapEditor;

public sealed record KeyboardShortcutHooks(
	Node Owner,
	Func<bool> CloseTopmostOverlay);

public sealed class MapEditorKeyboardShortcuts
{
	private readonly KeyboardShortcutHooks _hooks;

	public MapEditorKeyboardShortcuts(KeyboardShortcutHooks hooks) => _hooks = hooks;

	public void Handle(InputEventKey keyEvent)
	{
		if (HandleEscapeKey(keyEvent)) return;
		if (HandleTabKey(keyEvent)) return;
		if (HandleConsoleKey(keyEvent)) return;
		HandleArrowKeys(keyEvent);
	}

	private bool HandleEscapeKey(InputEventKey keyEvent)
	{
		if (keyEvent.Echo || keyEvent.Keycode != Godot.Key.Escape) return false;
		if (GameContext.IsSettingsMenuOpen) return true;

		if (!_hooks.CloseTopmostOverlay()) return false;

		_hooks.Owner.GetViewport().SetInputAsHandled();
		return true;
	}

	private bool HandleTabKey(InputEventKey keyEvent)
	{
		if (keyEvent.Keycode != Godot.Key.Tab) return false;

		if (FloatingDialogBase.HasAnyDialogOpen)
		{
			return true;
		}

		_hooks.Owner.GetViewport().SetInputAsHandled();
		return true;
	}

	private bool HandleConsoleKey(InputEventKey keyEvent)
	{
		if (keyEvent.Echo || keyEvent.Keycode != Godot.Key.Quoteleft) return false;
		if (IsFocusOwnerTextInput()) return true;
		if (!WasmConsoleWindow.IsSinglePlayerOrTestMode()) return false;

		GameContext.WasmConsole.ToggleVisibility();
		_hooks.Owner.GetViewport().SetInputAsHandled();
		return true;
	}

	private void HandleArrowKeys(InputEventKey keyEvent)
	{
		bool isArrow = keyEvent.Keycode == Godot.Key.Up || keyEvent.Keycode == Godot.Key.Down ||
		               keyEvent.Keycode == Godot.Key.Left || keyEvent.Keycode == Godot.Key.Right;
		if (!isArrow || IsFocusOwnerTextInput()) return;

		_hooks.Owner.GetViewport().SetInputAsHandled();
	}

	private bool IsFocusOwnerTextInput()
	{
		var focusOwner = _hooks.Owner.GetViewport().GuiGetFocusOwner();
		return focusOwner != null && (focusOwner is LineEdit || focusOwner is TextEdit);
	}
}
