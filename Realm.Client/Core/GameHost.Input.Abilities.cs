using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Realm.Ecs;
using Godot;
using Godot.Collections;
using Realm.Client.Network;
using Realm.Client.ReplaySystem;
using Realm.Client.Services;
using Realm.Client.UI;
using Realm.Client.UI.MapEditor;
using Realm.Client.VFX;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Meta;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Components.Terrain;
using Realm.Ecs.Services;
using Array = System.Array;
using Realm.Shared.Abilities;

namespace Realm.Client.Core;
public partial class GameHost
{
	public void CastSpellAt(string spellId, Vector3 position)
	{
		ExecuteSpellCast(spellId, position, 0);
	}

	public void CastSpellAt(string spellId, Vector3 position, int targetEntityId)
	{
		ExecuteSpellCast(spellId, position, targetEntityId);
	}

	public void PlaceBuildingAt(string type, Vector3 position)
	{
		ExecuteBuildingPlacement(type, position);
	}

	public void EnterSpellTargeting(string spellId)
	{
		if (GameContext.PerspectiveFilter.IsSpectating) return;
		ActiveSpellTargeting = spellId;
		Input.SetDefaultCursorShape(Input.CursorShape.Cross);

		if (GameContext.InGameHud != null)
		{
			AbilityDefinition? def = GetAbilityDefinition(spellId);
			string prompt = def != null && def.TargetType == Realm.Shared.Metadata.TargetType.Item
				? $"Casting: Select Inventory Slot for {spellId.ToUpper()}"
				: $"Casting: Select Location for {spellId.ToUpper()}";
			Hud.ShowFeedbackText(prompt, new Color(1f, 0.7f, 0.1f));
		}
	}

	private Node3D? _spellTargetRing;

	private static readonly Color SpellTargetValidColor = new(0.25f, 0.75f, 1f, 0.85f);
	private static readonly Color SpellTargetInvalidColor = new(1f, 0.3f, 0.25f, 0.85f);

	private void UpdateSpellTargetHighlight()
	{
		string? armed = ActiveSpellTargeting;
		AbilityDefinition? def = string.IsNullOrEmpty(armed) ? null : GetAbilityDefinition(armed);
		if (def == null || def.TargetType is Realm.Shared.Metadata.TargetType.None or Realm.Shared.Metadata.TargetType.Item || GameContext.PerspectiveFilter.IsSpectating)
		{
			HideSpellTargetRing();
			return;
		}

		Unit3D? hovered = UnitUnderCursor();
		if (hovered == null || !GodotObject.IsInstanceValid(hovered) || !World.IsAlive(hovered.Entity))
		{
			HideSpellTargetRing();
			return;
		}

		ShowSpellTargetRing(hovered, IsValidSpellTarget(def.TargetType, hovered.Player));
	}

	private Unit3D? UnitUnderCursor()
	{
		Viewport? viewport = GetViewport();
		if (viewport == null) return null;

		Dictionary? hit = RaycastFromMouse(viewport.GetMousePosition());
		if (hit == null || !hit.ContainsKey("collider")) return null;

		return FindUnit3DInParentChain(hit["collider"].As<Node>());
	}

	private bool IsValidSpellTarget(Realm.Shared.Metadata.TargetType targetType, int playerIndex)
	{
		if (playerIndex <= 0) return false;

		bool allied = playerIndex == LocalPlayerIndex || GameContext.SimulationService.ArePlayersAllied(LocalPlayerIndex, playerIndex);
		return targetType switch
		{
			Realm.Shared.Metadata.TargetType.Ally => allied,
			Realm.Shared.Metadata.TargetType.Enemy => !allied,
			Realm.Shared.Metadata.TargetType.Any => true,
			Realm.Shared.Metadata.TargetType.Item => false,
			_ => false,
		};
	}

	private void ShowSpellTargetRing(Unit3D hovered, bool valid)
	{
		if (_spellTargetRing == null || !GodotObject.IsInstanceValid(_spellTargetRing))
		{
			_spellTargetRing = CreateRingNode(SpellTargetValidColor);
			_spellTargetRing.Name = "SpellTargetRing";
			AddChild(_spellTargetRing);
		}

		Vector3 at = hovered.GlobalPosition;
		float scale = World.Has<ModelScale>(hovered.Entity) ? World.Get<ModelScale>(hovered.Entity).Value : 1f;
		_spellTargetRing.Position = new Vector3(at.X, at.Y + 0.05f, at.Z);
		_spellTargetRing.Scale = Vector3.One * Mathf.Max(1f, scale * 1.35f);
		_spellTargetRing.Visible = true;

		Color color = valid ? SpellTargetValidColor : SpellTargetInvalidColor;
		if (_spellTargetRing is MeshInstance3D mesh && mesh.MaterialOverride is StandardMaterial3D material)
		{
			material.AlbedoColor = color;
			material.Emission = color * 0.5f;
		}
	}

	private void HideSpellTargetRing()
	{
		if (_spellTargetRing != null && GodotObject.IsInstanceValid(_spellTargetRing)) _spellTargetRing.Visible = false;
	}

	public void CastSpellOnInventorySlot(string spellId, int slotIndex)
	{
		if (GameContext.PerspectiveFilter.IsSpectating) return;
		AbilityDefinition? def = GetAbilityDefinition(spellId);
		if (def == null || def.TargetType != Realm.Shared.Metadata.TargetType.Item) return;

		Unit3D? focused = GetFocusedSelectedUnit();
		if (focused == null || !GodotObject.IsInstanceValid(focused) || !World.IsAlive(focused.Entity)) return;
		if (!GameContext.PerspectiveFilter.CanControl(focused.Player)) return;

		Vector3 position = focused.GlobalPosition;
		ActiveSpellTargeting = null;
		Input.SetCustomMouseCursor(null);
		Input.SetDefaultCursorShape(Input.CursorShape.Arrow);
		ExecuteSpellCast(spellId, position, 0, slotIndex);
	}

	private void ExecuteSpellCast(string spellId, Vector3 position, int targetEntityId, int targetInventorySlot = -1)
	{
		if (GameContext.PerspectiveFilter.IsSpectating) return;

		if (ExecuteConsumablePurchase(GetFocusedSelectedUnitId(), spellId, position)) return;

		var def = GetAbilityDefinition(spellId);

		if ((_multiplayerActive && !Multiplayer.IsServer()) || GameContext.ServerSession != null)
		{
			ExecuteClientMultiplayerSpellCast(spellId, def, position, targetEntityId, targetInventorySlot);
			return;
		}

		ExecuteLocalSpellCast(spellId, def, position, targetEntityId);
	}

	private Unit3D? GetFocusedSelectedUnit()
	{
		int focusedIdx = Math.Clamp(CycleSelectionIndex, 0, Math.Max(0, SelectedUnits.Count - 1));
		return SelectedUnits.Count > focusedIdx ? SelectedUnits[focusedIdx] : null;
	}

	private UnitId GetFocusedSelectedUnitId()
	{
		Unit3D? focusedUnit = GetFocusedSelectedUnit();
		return focusedUnit != null && World.IsAlive(focusedUnit.Entity)
			? (UnitId)focusedUnit.Entity.Id
			: UnitId.Invalid;
	}

	private void ExecuteClientMultiplayerSpellCast(string spellId, AbilityDefinition? def, Vector3 position, int targetEntityId, int targetInventorySlot)
	{
		if (def != null)
		{
			GameContext.FXService.SpawnAbilityEffect(this, def, position);
		}

		var targetIds = new List<int>();
		if (SelectedUnits.Count > 0 && GameContext.PerspectiveFilter.CanControl(SelectedUnits[0].Player))
		{
			targetIds.Add(GetServerEntityId(SelectedUnits[0].Entity));
		}

		SubmitRemoteCommand("spell", targetIds, position, targetEntityId, spellId, targetInventorySlot: targetInventorySlot);
	}

	private void ExecuteLocalSpellCast(string spellId, AbilityDefinition? def, Vector3 position, int targetEntityId)
	{
		Unit3D? focusedUnit = GetFocusedSelectedUnit();

		if (_multiplayerActive && focusedUnit != null && !GameContext.PerspectiveFilter.CanControl(focusedUnit.Player)) return;

		bool hasCaster = focusedUnit != null && World.IsAlive(focusedUnit.Entity);
		UnitId caster = UnitId.Invalid;
		Entity casterEntity = Entity.Null;
		if (hasCaster && focusedUnit != null)
		{
			caster = (UnitId)focusedUnit.Entity.Id;
			casterEntity = focusedUnit.Entity;
		}

		if (IsSpellOnCooldown(spellId, def, casterEntity)) return;

		if (!GameContext.InputService.TryExecuteSpellCast(casterEntity, spellId, out float maxCd))
		{
			ShowInsufficientManaFeedback(spellId, def);
			return;
		}

		if (hasCaster && focusedUnit != null)
		{
			GameContext.AudioService?.PlayUnitSound(focusedUnit.Entity.Id, focusedUnit.UnitId, UnitSoundEvent.SpellCast, position, 0f, AudioPriorityTier.Critical);
		}

		OnSpellCast?.Invoke(caster, spellId, new System.Numerics.Vector3(position.X, position.Y, position.Z), targetEntityId > 0 ? new UnitId(targetEntityId) : UnitId.Invalid);

		HandleSpellCastSuccess(spellId, def, position);
	}

	private void ShowInsufficientManaFeedback(string spellId, AbilityDefinition? def)
	{
		float cost = def?.ManaCost ?? 0f;
		if (cost <= 0f) return;

		string displayName = def?.DisplayName ?? spellId;
		GameContext.InGameHud?.ShowFeedbackWarning($"{displayName} requires {(int)cost} mana");
	}

	private bool IsSpellOnCooldown(string spellId, AbilityDefinition? def, Entity casterEntity)
	{
		float cd = casterEntity != Entity.Null && World.IsAlive(casterEntity)
			? UnitOrderService.GetAbilityCooldownRemaining(World, casterEntity, spellId)
			: 0f;
		if (cd <= 0f) return false;

		string displayName = def?.DisplayName ?? spellId;
		GameContext.InGameHud?.ShowFeedbackWarning($"{displayName} on cooldown: {cd:F1}s remaining");
		return true;
	}

	private void HandleSpellCastSuccess(string spellId, AbilityDefinition? def, Vector3 position)
	{
		string displayName = def?.DisplayName ?? spellId;
		if (GameContext.InGameHud != null)
		{
			Hud.ShowFeedbackText($"Cast: {displayName}", new Color(0.9f, 0.3f, 0.1f));
			GameContext.UserInterface?.PlayClickSound();
		}

		if (def != null)
		{
			GameContext.FXService.SpawnAbilityEffect(this, def, position);
			var simPos = new System.Numerics.Vector3(position.X, position.Y, position.Z);
			Entity target = SelectedUnits.Count > 0 ? SelectedUnits[0].Entity : Entity.Null;
			GameContext.InputService.ApplySpellEffect(def, simPos, target);
		}

		GameContext.InGameHud?.RefreshUI(SelectedUnits);
	}


	public void CastInstantAbility(string abilityId)
	{
		if (GameContext.PerspectiveFilter.IsSpectating) return;
		if (SelectedUnits.Count == 0 || !World.IsAlive(SelectedUnits[0].Entity)) return;
		if (!GameContext.PerspectiveFilter.CanControl(SelectedUnits[0].Player)) return;

		if (GameContext.InputService.TryGetCasterPosition(SelectedUnits[0].Entity, out var pos))
		{
			ExecuteSpellCast(abilityId, new Vector3(pos.X, pos.Y, pos.Z), 0);
		}
	}

	private readonly List<ScriptKeyBinding> _scriptKeyBindings = new();

	public void BindScriptKeyToAbility(int serverUnitId, string keyName, string pressAbilityId, string releaseAbilityId)
	{
		if (string.IsNullOrWhiteSpace(keyName)) return;

		if (!TryResolveBoundKey(keyName.Trim(), out Key boundKey))
		{
			GameLog.LogError($"[GameHost] A map bound '{keyName}', which is not a key name this screen knows.");
			return;
		}

		for (int index = _scriptKeyBindings.Count - 1; index >= 0; index--)
		{
			if (_scriptKeyBindings[index].BoundKey == boundKey) _scriptKeyBindings.RemoveAt(index);
		}

		_scriptKeyBindings.Add(new ScriptKeyBinding(serverUnitId, boundKey, pressAbilityId ?? string.Empty, releaseAbilityId ?? string.Empty));
	}

	private static bool TryResolveBoundKey(string keyName, out Key key)
	{
		key = Key.None;
		if (keyName.Length == 0) return false;

		if (keyName.Length == 1 && char.IsAsciiDigit(keyName[0]))
		{
			key = keyName[0] switch
			{
				'0' => Key.Key0,
				'1' => Key.Key1,
				'2' => Key.Key2,
				'3' => Key.Key3,
				'4' => Key.Key4,
				'5' => Key.Key5,
				'6' => Key.Key6,
				'7' => Key.Key7,
				'8' => Key.Key8,
				'9' => Key.Key9,
				_ => Key.None
			};

			return key != Key.None;
		}

		if (char.IsAsciiDigit(keyName[0])) return false;
		if (!Enum.TryParse(keyName, ignoreCase: true, out key)) return false;
		if (key == Key.None || !Enum.IsDefined(key)) return false;

		return true;
	}

	public void ClearScriptKeyBindings()
	{
		_scriptKeyBindings.Clear();
	}

	private bool TryHandleScriptKeyBinding(InputEventKey keyEvent)
	{
		if (_scriptKeyBindings.Count == 0) return false;
		if (GameContext.PerspectiveFilter.IsSpectating) return false;
		if (Input.IsKeyPressed(Key.Ctrl) || Input.IsKeyPressed(Key.Alt)) return false;
		if (GetViewport()?.GuiGetFocusOwner() is LineEdit or TextEdit) return false;
		if (GameContext.InGameHud != null && GameContext.InGameHud.IsChatActive) return false;

		for (int index = 0; index < _scriptKeyBindings.Count; index++)
		{
			ScriptKeyBinding binding = _scriptKeyBindings[index];
			if (binding.BoundKey != keyEvent.Keycode) continue;

			if (keyEvent.Pressed && keyEvent.Echo) return true;

			string abilityId = keyEvent.Pressed ? binding.PressAbilityId : binding.ReleaseAbilityId;
			if (!string.IsNullOrWhiteSpace(abilityId)) CastScriptBoundAbility(binding.ServerUnitId, abilityId);

			return true;
		}

		return false;
	}

	private void CastScriptBoundAbility(int serverUnitId, string abilityId)
	{
		if (!TryGetUnit3DByServerId(serverUnitId, out Unit3D? unit)) return;
		if (!World.IsAlive(unit.Entity)) return;
		if (!GameContext.PerspectiveFilter.CanControl(unit.Player)) return;

		var targetIds = new List<int> { GetServerEntityId(unit.Entity) };
		SubmitRemoteCommand("spell", targetIds, unit.GlobalPosition, 0, abilityId);
	}

	private readonly struct ScriptKeyBinding
	{
		public ScriptKeyBinding(int serverUnitId, Key boundKey, string pressAbilityId, string releaseAbilityId)
		{
			ServerUnitId = serverUnitId;
			BoundKey = boundKey;
			PressAbilityId = pressAbilityId;
			ReleaseAbilityId = releaseAbilityId;
		}

		public int ServerUnitId { get; }
		public Key BoundKey { get; }
		public string PressAbilityId { get; }
		public string ReleaseAbilityId { get; }
	}

	public void ToggleAbilityAutoCast(string abilityId)
	{
		if (GameContext.PerspectiveFilter.IsSpectating) return;
		if (string.IsNullOrWhiteSpace(abilityId)) return;
		if (SelectedUnits.Count == 0) return;

		var localEntities = new List<Entity>();
		var serverEntityIds = new List<int>();
		bool active = false;
		bool readState = false;

		for (int index = 0; index < SelectedUnits.Count; index++)
		{
			Unit3D? unit = SelectedUnits[index];
			if (unit == null || !GodotObject.IsInstanceValid(unit)) continue;
			if (!World.IsAlive(unit.Entity)) continue;
			if (!GameContext.PerspectiveFilter.CanControl(unit.Player)) continue;
			if (World.Has<PlayerOrdersLocked>(unit.Entity)) continue;

			if (!readState)
			{
				active = !GameContext.SimulationService.IsAbilityAutoCast((UnitId)unit.Entity.Id, abilityId);
				readState = true;
			}

			localEntities.Add(unit.Entity);
			serverEntityIds.Add(GetServerEntityId(unit.Entity));
		}

		if (!readState || localEntities.Count == 0) return;

		if ((_multiplayerActive && !Multiplayer.IsServer()) || GameContext.ServerSession != null)
		{
			SubmitRemoteCommand(active ? "autocast_on" : "autocast_off", serverEntityIds, Vector3.Zero, 0, abilityId);
		}
		else
		{
			for (int index = 0; index < localEntities.Count; index++)
			{
				GameContext.SimulationService.SetAbilityAutoCast((UnitId)localEntities[index].Id, abilityId, active);
			}
		}

		GameContext.UserInterface?.PlayClickSound();
		GameContext.InGameHud?.RefreshUI(SelectedUnits);
	}

	public void BuyItem(string itemId, Entity buildingEntity)
	{
		if (GameContext.PerspectiveFilter.IsSpectating) return;
		ResolveItemInfo(itemId, out string itemName, out float costGold);

		if (GameContext.InGameHud == null) return;

		if (Hud.Gold < costGold)
		{
			Hud.ShowFeedbackWarning("Cannot buy item: Insufficient gold!");
			return;
		}

		if (buildingEntity == Entity.Null && SelectedUnits.Count > 0)
		{
			buildingEntity = SelectedUnits[0].Entity;
		}

		if (!TryGetUnit3D(buildingEntity, out var building3D)) return;

		var selectedEntity = SelectedUnits.Count > 0 ? SelectedUnits[0].Entity : Entity.Null;
		var pos = new System.Numerics.Vector3(building3D.GlobalPosition.X, building3D.GlobalPosition.Y, building3D.GlobalPosition.Z);

		if (GameContext.InputService.BuyItem(itemId, GetPlayerEntityForPlayerIndex(GameContext.PerspectiveFilter.ControlledPlayerIndex), pos, selectedEntity, out Entity targetUnitEntity))
		{
			CompleteItemPurchase(itemId, itemName, costGold, targetUnitEntity);
		}
		else
		{
			Hud.ShowFeedbackWarning("Cannot buy item: No friendly combat units nearby!");
		}
	}

	private void ResolveItemInfo(string itemId, out string itemName, out float costGold)
	{
		itemName = itemId;
		costGold = 50f;
		if (ItemRegistry.TryGetValue(itemId, out var itemMeta))
		{
			if (!string.IsNullOrEmpty(itemMeta.Name)) itemName = itemMeta.Name;
			if (itemMeta.CostGold > 0) costGold = itemMeta.CostGold;
		}
	}

	private void CompleteItemPurchase(string itemId, string itemName, float costGold, Entity targetUnitEntity)
	{
		var targetUnit = (GameContext.InputService.IsUnitAlive(targetUnitEntity)) ? GameContext.SimulationService.GetUnitWrapper(targetUnitEntity) : null;
		
		if (GameContext.InGameHud != null)
		{
			Hud.Gold -= costGold;
		}

		if (targetUnit != null)
		{
			OnItemSold?.Invoke((UnitId)targetUnit.Entity.Id, itemId);
		}

		GameContext.InGameHud?.ShowFeedbackText($"Bought {itemName} for {targetUnit?.TemplateID.ToUpper()}!", new Color(0.3f, 0.9f, 0.4f));
		GameContext.UserInterface?.PlayClickSound();
		GameContext.InGameHud?.RefreshUI(SelectedUnits);
	}

	public void UseItem(Unit3D unit, string itemId)
	{
		ResolveItemName(itemId, out string itemName, out var itemMeta);

		if (GameContext.InputService.UseItem(unit.Entity, itemId, out float healedAmount))
		{
			ProcessSuccessfulItemUse(unit, itemName, itemMeta, healedAmount);
		}
		else
		{
			ProcessFailedItemUse(unit);
		}
	}

	private void ResolveItemName(string itemId, out string itemName, out ItemMetadata? itemMeta)
	{
		itemName = itemId;
		if (GameContext.InputService.TryGetItemMeta(itemId, out itemMeta) && !string.IsNullOrEmpty(itemMeta.Name))
		{
			itemName = itemMeta.Name;
		}
	}

	private void ProcessSuccessfulItemUse(Unit3D unit, string itemName, ItemMetadata? itemMeta, float healedAmount)
	{
		GameContext.InGameHud?.ShowFeedbackText($"{unit.UnitId.ToUpper()} used {itemName} (+{healedAmount:F0} HP)!", new Color(0.3f, 0.9f, 0.4f));

		if (itemMeta != null && !string.IsNullOrEmpty(itemMeta.UseAbility) && GameContext.InputService.GetAbilityDefinition(itemMeta.UseAbility) is AbilityDefinition abDef)
		{
			GameContext.FXService.SpawnAbilityEffect(this, abDef, unit.GlobalPosition);
		}

		FlashHealUnit(unit);
		GameContext.FXService.SpawnHealNumber(this, unit.GlobalPosition, healedAmount);

		GameContext.UserInterface?.PlayClickSound();
		GameContext.InGameHud?.RefreshUI(SelectedUnits);
	}

	private void ProcessFailedItemUse(Unit3D unit)
	{
		if (GameContext.InputService.IsUnitAtFullHealth(unit.Entity))
		{
			GameContext.InGameHud?.ShowFeedbackText(TranslationServer.Translate("Unit is already at full health!"), new Color(0.8f, 0.8f, 0.8f));
			GameContext.UserInterface?.PlayWarningSound();
		}
	}
}
