using System;
using System.Text;
using System.Text.RegularExpressions;
using Godot;
using Realm.Client.Core;
using Realm.Client.UI;
using Realm.Client.Services;
using Realm.Shared.Abilities;

namespace Realm.Client.Utils;

public static class UIHelper
{
	public const string GoldIconPath = "res://Assets/UI/gold_coin.webp";
	public const string WoodIconPath = "res://Assets/UI/wood_logs.webp";
	public const string StoneIconPath = "res://Assets/UI/stone.webp";
	public const string SupplyIconPath = "res://Assets/UI/Supplies.webp";

	private const int CostIconSizePixels = 16;

	private static readonly Regex BbCodeTagRegex = new(@"\[/?[^\]]*\]", RegexOptions.Compiled);

	public static string StripBbCode(string? text)
	{
		return string.IsNullOrEmpty(text) ? string.Empty : BbCodeTagRegex.Replace(text, string.Empty);
	}

	public static void SetupPillarButton(Button btn, string text, Action onClick)
	{
		btn.Flat = false;
		btn.Text = text;
		btn.AddThemeConstantOverride("icon_max_width", 0);
		btn.AddThemeFontSizeOverride("font_size", 24);
		btn.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		btn.AddThemeColorOverride("font_hover_color", UIStyle.ColorGold);
		btn.AddThemeColorOverride("font_pressed_color", UIStyle.ColorCyanGlow);

		UIStyle.ApplyButtonStyleBoxesClearingFocus(btn);

		btn.Pressed += () =>
		{
			GameContext.UserInterface?.PlayClickSound();
			onClick?.Invoke();
		};
		btn.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();
	}

	public static string BuildHeader(string? name, float gold, float wood, float stone, float mana = 0f, int pop = 0)
	{
		var builder = new StringBuilder(64);
		builder.Append("[b]");
		builder.Append(string.IsNullOrWhiteSpace(name) ? "?" : name);
		builder.Append("[/b]");

		AppendCost(builder, gold, GoldIconPath);
		AppendCost(builder, wood, WoodIconPath);
		AppendCost(builder, stone, StoneIconPath);
		AppendCost(builder, mana, PlaceholderIcons.ManaPath);

		if (pop > 0)
		{
			AppendCost(builder, pop, SupplyIconPath);
			builder.Append(" Pop");
		}

		return builder.ToString();
	}

	public static string PrependAbilityHeader(string? abilityId, AbilityDefinition? definition, string? body, float manaCost = -1f, bool disabled = false)
	{
		string name = MapText.TranslateName(definition?.DisplayName);
		if (string.IsNullOrWhiteSpace(name)) return body ?? string.Empty;

		string header = BuildHeader(
			name,
			definition!.CostGold,
			definition.CostWood,
			definition.CostStone,
			manaCost >= 0f ? manaCost : definition.ManaCost);

		if (disabled)
		{
			header += " [Disabled]";
		}

		if (string.IsNullOrWhiteSpace(body)) return header;
		return $"{header}\n{body}";
	}

	private static void AppendCost(StringBuilder builder, float amount, string iconPath)
	{
		if (amount <= 0f) return;

		builder.Append("  [img=");
		builder.Append(CostIconSizePixels);
		builder.Append('x');
		builder.Append(CostIconSizePixels);
		builder.Append(']');
		builder.Append(iconPath);
		builder.Append("[/img] ");
		builder.Append(amount.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
	}

	public static string GetUnitCostTooltip(string unitId, HotkeySpec hotkey, string actionPrefix)
	{
		string name = unitId.ToUpper();
		float gold = 0, wood = 0, stone = 0;
		int pop = 0;
		string desc = "";
		if (Realm.Client.Core.GameHost.TryGetUnitOrBuildingMetadata(unitId, out var meta))
		{
			if (!string.IsNullOrEmpty(meta.Name)) name = MapText.TranslateName(meta.Name);
			gold = meta.CostGold;
			wood = meta.CostWood;
			stone = meta.CostStone;
			pop = meta.PopCost;
			desc = MapText.Translate(meta.Description);
		}

		string translatedActionPrefix = TranslationServer.Translate(actionPrefix);
		string hotkeyPrefix = hotkey.IsNone ? string.Empty : $"[{hotkey}] ";
		string header = $"{hotkeyPrefix}{translatedActionPrefix} {BuildHeader(name, gold, wood, stone, 0f, pop)}";

		return string.IsNullOrEmpty(desc) ? header : $"{header}\n{desc}";
	}
}
