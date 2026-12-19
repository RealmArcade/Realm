using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Client.Services;
using Realm.Client.UI;
using Realm.Client.VFX;
using Realm.Ecs;
using Realm.Ecs.Components.Core;
using Realm.Shared;
using Realm.Shared.Abilities;
using Realm.Shared.Metadata;

namespace Realm.Client.Testing;

public partial class MultiplayerSimulationHarness : Node
{
	private async Task<int> RunMapReviewAsync()
	{
		var report = new StringBuilder();
		bool passed = true;

		void Check(string name, bool condition, string detail = "")
		{
			if (!condition) passed = false;
			string line = $"{(condition ? "PASS" : "FAIL")} {name}{(string.IsNullOrEmpty(detail) ? string.Empty : $": {detail}")}";
			report.AppendLine(line);
			GameLog.LogToConsole($"[MAP_REVIEW] {line}");
		}

		void Note(string text)
		{
			report.AppendLine(text);
			GameLog.LogToConsole($"[MAP_REVIEW] {text}");
		}

		void Finish()
		{
			report.AppendLine($"result={(passed ? "PASS" : "FAIL")}");
			string reportPath = Path.Combine(_outputDirectory, "mapreview.txt");
			File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(false));
			GameLog.LogToConsole($"[MAP_REVIEW] result={(passed ? "PASS" : "FAIL")} report={reportPath}");
		}

		DismissSteamGate();

		LobbyManager lobby = GameContext.Lobby ?? throw new InvalidOperationException("LobbyManager autoload is unavailable.");
		GameContext.SessionState.IsTestMode = true;
		lobby.IsSinglePlayer = true;
		lobby.IsHost = true;
		lobby.IsGameStarted = true;
		lobby.ActiveMapName = _mapFolder;

		string? mapDirectory = GameHost.ResolveMapDirectory(_mapFolder);
		Check("map resolved", !string.IsNullOrEmpty(mapDirectory), mapDirectory ?? _mapFolder);
		if (string.IsNullOrEmpty(mapDirectory)) { Finish(); return 1; }

		ClientNetworkChannel channel = GetNodeOrNull<ClientNetworkChannel>("/root/RealmNetwork") ?? throw new InvalidOperationException("This build has no channel to an authority.");
		GameContext.ServerSession?.Dispose();
		var session = new ClientServerSession(channel);
		MatchRosterSeat[] roster =
		{
			new(1, 0, HostPlayerName, 1, "Team 1", false, Faction: _faction)
		};
		var start = new ServerMatchStart(mapDirectory, "Map Review", HarnessMatchSeed, Path.Combine(_outputDirectory, "listen_server"), _outputDirectory, LocalizationManager.GetCurrentLanguageCode(), Cheats: true, WasmDebug: true, Roster: roster, AuthorityRecordDirectory: _outputDirectory, LoopbackOnly: true);
		MatchStartResult started = await session.TryStartAsync(start, _port);
		Check("authority started", started.Started, started.Started ? $"port {session.Port}" : started.Failure);
		if (!started.Started) { Finish(); return 1; }

		GameContext.AttachServerSession(session);
		_session = session;

		PackedScene scene = GD.Load<PackedScene>("res://GameHost.tscn");
		Node gameHost = scene.Instantiate();
		gameHost.Name = "Main";
		GetTree().Root.AddChild(gameHost);

		bool ready = await WaitUntilAsync(() =>
		{
			GameHost? host = GameContext.Host;
			return host != null && GameContext.World != null && host.AllUnits.Count > 0;
		}, 60f);
		Check("replicated world ready", ready);
		if (!ready) { Finish(); return 1; }

		GameContext.UserInterface?.TransitionTo(GameScreen.InGameHUD);
		await ToSignal(GetTree().CreateTimer(3.0f), SceneTreeTimer.SignalName.Timeout);
		DismissSteamGate();

		GameHost? currentHost = GameContext.Host;
		Check("game host present", currentHost != null);
		if (currentHost == null) { Finish(); return 1; }

		// Start the review near the top of a forge phase, never near its end, so a round change cannot land in the middle of the casts.
		bool forgeStable = await WaitUntilAsync(() =>
		{
			if (GameContext.World is not { } forgeWorld || GameContext.Simulation.WorldEntity == Entity.Null) return false;
			Entity worldEntity = GameContext.Simulation.WorldEntity;
			if (!forgeWorld.IsAlive(worldEntity) || !forgeWorld.Has<CountdownState>(worldEntity)) return false;
			ref CountdownState countdown = ref forgeWorld.Get<CountdownState>(worldEntity);
			return countdown.Active && countdown.Duration >= 35f;
		}, 90f);
		Check("forge phase stable", forgeStable);
		if (!forgeStable) { Finish(); return 1; }

		Unit3D? hero = null;
		ulong heroDeadline = Time.GetTicksMsec() + 45000UL;
		while (Time.GetTicksMsec() < heroDeadline && hero == null)
		{
			hero = FindHero(currentHost, 1);
			if (hero != null) break;
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		}
		Check("hero present", hero != null, hero == null ? "no hero/ unit for player 1" : $"entity {hero.Entity.Id} at {hero.GlobalPosition}");
		if (hero == null) { Finish(); return 1; }

		bool goldSent = session.SendChat("-testgold", false);
		Check("test gold command sent", goldSent);
		await ToSignal(GetTree().CreateTimer(1.0f), SceneTreeTimer.SignalName.Timeout);

		foreach (string command in new[] { "-buy q1", "-buy w1", "-buy e1", "-buy r1", "-item 1" })
		{
			bool sent = session.SendChat(command, false);
			Check($"chat command sent: {command}", sent);
			await ToSignal(GetTree().CreateTimer(0.7f), SceneTreeTimer.SignalName.Timeout);
		}

		await ToSignal(GetTree().CreateTimer(1.0f), SceneTreeTimer.SignalName.Timeout);

		Vector3 shopCenter = new(0f, 2f, 4f);
		CameraControl? camera = currentHost.MainCamera ?? currentHost.GetViewport().GetCamera3D() as CameraControl;
		if (camera != null)
		{
			camera.FocusOnPosition(shopCenter);
			await ToSignal(GetTree().CreateTimer(0.8f), SceneTreeTimer.SignalName.Timeout);
		}
		SaveReviewScreenshot("shop_island.png", Note);

		currentHost.SelectUnitInternal(new UnitId(hero.Entity.Id));
		if (camera != null)
		{
			camera.FocusOnPosition(hero.GlobalPosition);
			await ToSignal(GetTree().CreateTimer(0.6f), SceneTreeTimer.SignalName.Timeout);
		}

		// Slag Rampart aim preview: the reach ring around the hero and the rectangular footprint the wall will claim.
		AbilityDefinition? rampartDefinition = currentHost.GetAbilityDefinition("ability/cinder_slag_rampart");
		Check("slag rampart definition available", rampartDefinition != null);
		if (rampartDefinition != null)
		{
			Check("slag rampart preview data", rampartDefinition.PreviewRange >= 10f && rampartDefinition.PreviewLength >= 9f && rampartDefinition.PreviewWidth >= 2f && rampartDefinition.TargetRange >= 10f,
				$"range={rampartDefinition.PreviewRange} length={rampartDefinition.PreviewLength} width={rampartDefinition.PreviewWidth} yaw={rampartDefinition.PreviewYawDegrees} min={rampartDefinition.PreviewMinDistance} max={rampartDefinition.PreviewMaxDistance} target={rampartDefinition.TargetRange}");
			// Let the purchase feedback text fade so it does not cover the footprint in the screenshot.
			await ToSignal(GetTree().CreateTimer(5.5f), SceneTreeTimer.SignalName.Timeout);
			AimPreview3D rampartPreview = AimPreview3D.Create(currentHost);
			Vector3 casterPoint = hero.GlobalPosition;
			Vector3 aimDirection = new(0f, 0f, -1f);
			if (camera != null)
			{
				aimDirection = camera.GlobalTransform.Basis.X;
				aimDirection.Y = 0f;
				if (aimDirection.LengthSquared() < 0.0001f) aimDirection = new Vector3(0f, 0f, -1f);
				aimDirection = aimDirection.Normalized();
			}
			Vector3 aimPoint = casterPoint + aimDirection * 7f;
			rampartPreview.Show(casterPoint, aimPoint, rampartDefinition);
			await ToSignal(GetTree().CreateTimer(0.4f), SceneTreeTimer.SignalName.Timeout);
			SaveReviewScreenshot("aim_slag_rampart.png", Note);
			rampartPreview.QueueFree();
		}

		var abilityIds = new List<string>();
		if (GameContext.World is { } world && world.IsAlive(hero.Entity) && world.Has<AbilityState>(hero.Entity))
		{
			ref AbilityState abilityState = ref world.Get<AbilityState>(hero.Entity);
			for (int slot = 0; slot < abilityState.Count; slot++)
			{
				string? abilityId = abilityState.Get(slot);
				if (string.IsNullOrEmpty(abilityId)) continue;
				if (GameContext.RegistryService?.IsAbilityHiddenForUnit(new UnitId(hero.Entity.Id), abilityId) == true) continue;
				AbilityDefinition? definition = currentHost.GetAbilityDefinition(abilityId);
				if (definition == null || definition.IsPassive) continue;
				if (!abilityIds.Contains(abilityId)) abilityIds.Add(abilityId);
			}
		}
		Check("castable abilities owned", abilityIds.Count >= 4, string.Join(",", abilityIds));
		Note($"abilities: {string.Join(",", abilityIds)}");

		int vfxBefore = CountVfxNodes();
		Note($"vfx nodes before casts: {vfxBefore}");
		int castIndex = 0;
		foreach (string abilityId in abilityIds)
		{
			castIndex++;
			session.SendChat("-testmana", false);
			await ToSignal(GetTree().CreateTimer(0.35f), SceneTreeTimer.SignalName.Timeout);
			if (hero == null || !GodotObject.IsInstanceValid(hero)) hero = FindHero(currentHost, 1);
			if (hero == null || !GodotObject.IsInstanceValid(hero))
			{
				Check($"vfx for {abilityId}", false, "hero is gone");
				break;
			}
			Vector3 target = hero.GlobalPosition + new Vector3(5f, 0f, 0f);
			currentHost.CastSpellAt(abilityId, target);

			// Some effects live for only 0.35 s, so wait until one shows up instead of a fixed delay.
			int vfxAfter = vfxBefore;
			ulong vfxDeadline = Time.GetTicksMsec() + 1500UL;
			while ((vfxAfter = CountVfxNodes()) <= vfxBefore && Time.GetTicksMsec() < vfxDeadline)
			{
				await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			}
			await ToSignal(GetTree().CreateTimer(0.1f), SceneTreeTimer.SignalName.Timeout);
			vfxAfter = CountVfxNodes();

			string safeId = abilityId.Replace('/', '_').Replace('.', '_');
			SaveReviewScreenshot($"vfx_{castIndex}_{safeId}.png", Note);
			Check($"vfx for {abilityId}", vfxAfter > vfxBefore, $"nodes {vfxBefore} -> {vfxAfter}");
			await ToSignal(GetTree().CreateTimer(0.9f), SceneTreeTimer.SignalName.Timeout);
		}

		Note($"vfx nodes after casts: {CountVfxNodes()}");
		Finish();
		return passed ? 0 : 1;
	}

	private static Unit3D? FindHero(GameHost host, int player)
	{
		foreach (Unit3D unit in host.AllUnits)
		{
			if (!GodotObject.IsInstanceValid(unit)) continue;
			if (unit.Player != player) continue;
			if (!unit.TemplateID.StartsWith("hero/", StringComparison.OrdinalIgnoreCase) && !unit.TemplateID.Equals("unit/arcane_scholar", StringComparison.OrdinalIgnoreCase)) continue;
			return unit;
		}

		return null;
	}

	private int CountVfxNodes()
	{
		int count = 0;
		foreach (Node node in GetTree().Root.FindChildren("*", nameof(WorldVfx3D), true, false)) count++;
		foreach (Node node in GetTree().Root.FindChildren("*", nameof(VfxSequenceInstance3D), true, false)) count++;
		foreach (Node node in GetTree().Root.FindChildren("*", nameof(GroundShockwave3D), true, false)) count++;
		foreach (Node node in GetTree().Root.FindChildren("*", nameof(SpellParticleInstance3D), true, false)) count++;
		return count;
	}

	private void DismissSteamGate()
	{
		if (GameContext.Steam.IsAvailable || GameContext.Steam.StartedWithoutSteam) return;

		Node? gate = GetTree().Root.FindChild("SteamStartupGate", true, false);
		if (gate is Control control)
		{
			Button? continueButton = control.FindChild("GateContinue_Button", true, false) as Button;
			if (continueButton != null)
			{
				continueButton.EmitSignal(Button.SignalName.Pressed);
				return;
			}
		}

		GameContext.Steam.ContinueWithoutSteam();
	}

	private void SaveReviewScreenshot(string fileName, Action<string> note)
	{
		if (DisplayServer.GetName() == "headless")
		{
			string skipped = $"{fileName} screenshot skipped: headless display has no viewport texture";
			note(skipped);
			return;
		}

		Image image = GetViewport().GetTexture().GetImage();
		string screenshotPath = Path.Combine(_outputDirectory, fileName);
		image.SavePng(screenshotPath);
		string line = $"{fileName} screenshot={screenshotPath} size={image.GetWidth()}x{image.GetHeight()}";
		note(line);
	}
}
