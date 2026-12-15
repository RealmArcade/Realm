
using System;
using System.Collections.Generic;
using System.Text;
using Realm.Ecs;
using Godot;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Client.Services;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Services;
using Realm.Client.Utils;
using Realm.Shared.Abilities;


namespace Realm.Client.UI.InGame;

public partial class CommandPanel
{
	private bool IsAbilityHidden(GameHost? host, Unit_WasmRuntime? unitWrapper, string abilityId)
	{
		if (host == null) return false;
		return host.IsAbilityHiddenForUnit(unitWrapper, abilityId);
	}

	private string ResolveAbilityIcon(string abilityId, AbilityDefinition? abilityDef)
	{
		if (abilityDef != null && !string.IsNullOrEmpty(abilityDef.IconPath))
		{
			return abilityDef.IconPath;
		}

		return GetDefaultAbilityIcon(abilityId);
	}

	private string ResolveAbilityTooltip(string abilityId, AbilityDefinition? abilityDef, bool disabled, float manaCost, Entity casterEntity)
	{
		string body = abilityDef != null && !string.IsNullOrEmpty(abilityDef.TooltipTemplate)
			? MapText.TranslateTemplate(abilityDef.TooltipTemplate)
			: GetDefaultAbilityTooltip(abilityId);

		if (abilityDef?.AutoCastEnabled == true)
		{
			body = $"{body}\n\n" + TranslationServer.Translate("Right-click to toggle auto-cast.");
		}

		return UIHelper.PrependAbilityHeader(abilityId, abilityDef, body, manaCost, disabled, casterEntity);
	}

	private static bool IsAbilityStateDisabled(Entity casterEntity, string abilityId)
	{
		if (casterEntity == Entity.Null) return false;
		return GameContext.RegistryService.IsAbilityDisabledForUnit(new UnitId(casterEntity.Id), abilityId);
	}

	private Unit_WasmRuntime? GetUnitWrapperIfAlive(GameHost? host, Entity casterEntity)
	{
		if (host == null || casterEntity == Entity.Null) return null;
		return GameContext.World is { } world && world.IsAlive(casterEntity) ? GameContext.SimulationService.GetUnitWrapper(casterEntity) : null;
	}

	private float GetAbilityManaCost(GameHost? host, Unit_WasmRuntime? unitWrapper, AbilityDefinition? abilityDef, string abilityId)
	{
		return host != null ? host.GetAbilityManaCostForUnit(unitWrapper, abilityId) : (abilityDef?.ManaCost ?? 0f);
	}

	private HotkeySpec ParseHotkey(string? hotkeyString)
	{
		if (string.IsNullOrWhiteSpace(hotkeyString)) return HotkeySpec.None;

		if (HotkeySpec.TryParse(hotkeyString, out HotkeySpec hotkey, out string errorMessage))
		{
			return hotkey;
		}

		GameLog.LogError($"[CommandPanel] Rejected hotkey '{hotkeyString}': {errorMessage}");
		return HotkeySpec.None;
	}

	private Action GetAbilityCallback(string abilityId, AbilityDefinition? abilityDef)
	{
		if (!string.IsNullOrWhiteSpace(abilityDef?.PlacementTemplateId))
		{
			string placementTemplateId = abilityDef.PlacementTemplateId;
			return () => GameContext.Host?.EnterBuildingPlacement(placementTemplateId, needsBuilder: false);
		}

		if (abilityDef?.IsPassive ?? false) return static () => { };
		if (abilityDef?.IsInstant ?? false) return () => GameContext.Host?.CastInstantAbility(abilityId);
		return () => GameContext.Host?.EnterSpellTargeting(abilityId);
	}

	private bool IsAbilityDisabled(GameHost? host, Unit_WasmRuntime? unitWrapper, Entity casterEntity, string abilityId, float manaCost)
	{
		if (host == null) return false;

		if (GameContext.World != null && casterEntity != Entity.Null && GameContext.World.Has<PlayerOrdersLocked>(casterEntity)) return true;

		if (GameContext.RegistryService.IsAbilityDisabledForUnit(unitWrapper, abilityId)) return true;

		var world = GameContext.World;
		if (world == null || casterEntity == Entity.Null || !world.IsAlive(casterEntity)) return false;

		return IsAbilityOnCooldownOrOOM(world, casterEntity, abilityId, manaCost);
	}

	private bool IsAbilityOnCooldownOrOOM(EcsWorld world, Entity casterEntity, string abilityId, float manaCost)
	{
		if (world.Has<Mana>(casterEntity))
		{
			if (world.Get<Mana>(casterEntity).Current < manaCost) return true;
		}

		if (world.Has<Cooldowns>(casterEntity))
		{
			ref var cooldowns = ref world.Get<Cooldowns>(casterEntity);
			if (cooldowns.TryGetValue(abilityId, out float cooldown) && cooldown > 0f) return true;
		}

		if (world.Has<SpellCooldowns>(casterEntity))
		{
			ref var spellCooldowns = ref world.Get<SpellCooldowns>(casterEntity);
			if (spellCooldowns.TryGetValue(abilityId, out float spellCooldown) && spellCooldown > 0f) return true;
		}

		return false;
	}

	private static string GetUnitIcon(string unitId)
	{
		if (GameHost.TryGetUnitOrBuildingMetadata(unitId, out Realm.Shared.Metadata.UnitMetadata metadata) && !string.IsNullOrWhiteSpace(metadata.IconPath))
		{
			return metadata.IconPath;
		}

		return "res://Assets/UI/unit_placeholder.webp";
	}
}
