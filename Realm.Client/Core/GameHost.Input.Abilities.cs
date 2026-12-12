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

	/// <summary>
	///     Casts an ability at a point while naming the unit or building the player aimed at, which the map hears as the
	///     target of the order instead of having to guess it from where the ground was hit.
	/// </summary>
	/// <param name="spellId">The ability being cast.</param>
	/// <param name="position">The point the ability was aimed at.</param>
	/// <param name="targetEntityId">The server entity id under the cursor, or zero when the ability was aimed at open ground.</param>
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
			Hud.ShowFeedbackText($"Casting: Select Location for {spellId.ToUpper()}", new Color(1f, 0.7f, 0.1f));
		}
	}

	/// <summary>The ring drawn around the unit the armed ability is pointed at, blue when it accepts it and red when it does not.</summary>
	private Node3D? _spellTargetRing;

	private static readonly Color SpellTargetValidColor = new(0.25f, 0.75f, 1f, 0.85f);
	private static readonly Color SpellTargetInvalidColor = new(1f, 0.3f, 0.25f, 0.85f);

	/// <summary>
	///     Marks the unit or building under the cursor while an ability that accepts a target is armed, so a player reads
	///     whether the click will land before making it instead of learning it from the refusal afterwards. An ability
	///     aimed at open ground draws nothing, because there is no unit it could accept.
	/// </summary>
	private void UpdateSpellTargetHighlight()
	{
		string? armed = ActiveSpellTargeting;
		AbilityDefinition? def = string.IsNullOrEmpty(armed) ? null : GetAbilityDefinition(armed);
		if (def == null || def.TargetType == Realm.Shared.Metadata.TargetType.None || GameContext.PerspectiveFilter.IsSpectating)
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

	/// <summary>
	///     Whether the unit belongs to a side the ability accepts. A player always counts as allied to itself, and the
	///     relationship table answers for every other seat, so a co-op ally's tower reads as valid for a swap and an
	///     opponent's reads as invalid.
	/// </summary>
	private bool IsValidSpellTarget(Realm.Shared.Metadata.TargetType targetType, int playerIndex)
	{
		if (playerIndex <= 0) return false;

		bool allied = playerIndex == LocalPlayerIndex || GameContext.SimulationService.ArePlayersAllied(LocalPlayerIndex, playerIndex);
		return targetType switch
		{
			Realm.Shared.Metadata.TargetType.Ally => allied,
			Realm.Shared.Metadata.TargetType.Enemy => !allied,
			Realm.Shared.Metadata.TargetType.Any => true,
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

	private void ExecuteSpellCast(string spellId, Vector3 position, int targetEntityId)
	{
		if (GameContext.PerspectiveFilter.IsSpectating) return;

		// A card that sells a consumable is not a spell to resolve: it is a purchase order aimed at the unit under the
		// cursor, which only the authority can price and attach. Offered here so a client buys it too, not just a host.
		if (ExecuteConsumablePurchase(GetFocusedSelectedUnitId(), spellId, position)) return;

		var def = GetAbilityDefinition(spellId);

		// A screen that renders a match running in another process has no Godot peer of its own, so the peer check
		// alone left every cast to resolve locally and the authority never heard it. The session is what names a
		// match this screen does not simulate, and it is the stream the command has to travel on.
		if ((_multiplayerActive && !Multiplayer.IsServer()) || GameContext.ServerSession != null)
		{
			ExecuteClientMultiplayerSpellCast(spellId, def, position, targetEntityId);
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

	private void ExecuteClientMultiplayerSpellCast(string spellId, AbilityDefinition? def, Vector3 position, int targetEntityId)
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

		SubmitRemoteCommand("spell", targetIds, position, targetEntityId, spellId);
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

		// Affordability and cooldown are settled before the script hears about the cast, matching the authoritative server
		// path. Raising OnSpellCast first let a refused cast still run its map-side effects and left a cooldown behind.
		if (IsSpellOnCooldown(spellId, def, casterEntity)) return;

		if (!GameContext.InputService.TryExecuteSpellCast(casterEntity, spellId, out float maxCd))
		{
			ShowInsufficientManaFeedback(spellId, def);
			return;
		}

		if (hasCaster && focusedUnit != null)
		{
			GameContext.AudioService?.PlayUnitSound(focusedUnit.UnitId, UnitSoundEvent.SpellCast, position, 0f, AudioPriorityTier.Critical);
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

	/// <summary>
	///     Binds one key this screen reads to the pair of abilities a map named, replacing whatever that key was bound to
	///     before. The key is a name a player would read, such as A, D or Space, and a name this screen does not know is
	///     refused rather than guessed at, so a map's control never lands on a key the player did not expect.
	/// </summary>
	/// <param name="serverUnitId">The unit the bound abilities are cast on.</param>
	/// <param name="keyName">The key by the name printed on it.</param>
	/// <param name="pressAbilityId">The ability cast while the key goes down.</param>
	/// <param name="releaseAbilityId">The ability cast when the key comes back up.</param>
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

	/// <summary>
	///     Reads a key name as the key it names. A single digit is the key printed with that digit rather than the
	///     character code the enum happens to hold, a longer number is not a key name at all, and a name the enum does not
	///     define is refused rather than read as a raw keycode.
	/// </summary>
	/// <param name="keyName">The trimmed name a map bound.</param>
	/// <param name="key">The key the name reads as, or <see cref="Key.None" />.</param>
	/// <returns>True when the name is a key this screen knows.</returns>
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

	/// <summary>Gives the player's own commands back every key a map bound on this screen.</summary>
	public void ClearScriptKeyBindings()
	{
		_scriptKeyBindings.Clear();
	}

	/// <summary>
	///     Casts the abilities a map bound to a key, if this screen holds that key. It answers whether the key belongs to a
	///     binding, and it is read before the player's own commands, because a key a map bound is a control that map asked
	///     for; a combination beginning with Ctrl or Alt is left to those commands.
	/// </summary>
	/// <param name="keyEvent">The key event being handled.</param>
	/// <returns>True when the event belongs to a binding and the caller should stop handling it.</returns>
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

	/// <summary>
	///     Turns one ability's auto-cast on or off for every selected unit that carries it. The authority owns the state,
	///     so this is an order like any other: a match running in another process hears it as a command and the card's
	///     marquee follows the replicated state rather than the click. The toggle reads the state of the first unit it can
	///     act for, so a mixed selection is brought to the same state in one click.
	/// </summary>
	/// <param name="abilityId">The ability the selected units should auto-cast, or stop auto-casting.</param>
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
