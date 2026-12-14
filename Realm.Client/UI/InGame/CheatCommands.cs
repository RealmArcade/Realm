using Godot;
using Realm.Client.Services;
using Realm.Shared.Simulation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Realm.Client.UI.InGame;

public sealed class CheatCommands
{
	public sealed record Hooks(
		Action<List<Unit3D>?> RefreshSelection,
		Action<string, Color> Feedback,
		Func<Task> RegenerateMinimap,
		Action RedrawMinimap);

	private readonly Hooks _hooks;

	public CheatCommands(Hooks hooks) => _hooks = hooks;

	public bool TryTrigger(string text)
	{
		if (GameContext.CheatService == null) return false;
		if (GameContext.PerspectiveFilter.IsSpectating) return false;

		List<Entity> selectedEntities = GameContext.Host?.SelectedUnits is { } selectedUnits
			? new List<Entity>(Enumerable.Select(selectedUnits, u => u.Entity))
			: new List<Entity>();

		MultiplayerApi? multiplayer = (Engine.GetMainLoop() as SceneTree)?.Root?.Multiplayer;
		bool isMultiplayer = GameContext.Lobby != null && !GameContext.Lobby.IsSinglePlayer
		                                                && multiplayer?.MultiplayerPeer != null && multiplayer.MultiplayerPeer is not OfflineMultiplayerPeer;

		(CheatResult result, _) = GameContext.CheatService.TryTriggerCheat(text, isMultiplayer, selectedEntities);
		if (result == CheatResult.None) return false;

		_hooks.Feedback(TranslationServer.Translate("Cheat Activated!"), new Color(0.1f, 0.9f, 0.2f));
		HandleResult(result);
		return true;
	}

	private void HandleResult(CheatResult result)
	{
		switch (result)
		{
			case CheatResult.Gigachad:
				_hooks.RefreshSelection(GameContext.Host?.SelectedUnits);
				break;
			case CheatResult.AbsoluteUnit:
			{
				if (GameContext.Host is not { } host) break;

				foreach (Unit3D unit in host.SelectedUnits)
				{
					if (GodotObject.IsInstanceValid(unit)) unit.Scale = new Vector3(3f, 3f, 3f);
				}

				_hooks.RefreshSelection(host.SelectedUnits);
				break;
			}
			case CheatResult.EzClap:
				GameContext.UserInterface?.PlayClickSound();
				GameContext.UserInterface?.TransitionTo(GameScreen.GameOver, true);
				break;
			case CheatResult.NoCap:
				_ = _hooks.RegenerateMinimap();
				_hooks.RedrawMinimap();
				break;
		}
	}
}
