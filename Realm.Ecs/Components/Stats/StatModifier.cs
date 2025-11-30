using System.Runtime.InteropServices;
using Realm.Ecs.Common;

namespace Realm.Ecs.Components.Stats;

/// <summary>
///     A component that modifies a stat on an entity.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct StatModifier
{
	/// <summary>The stat the modifier changes.</summary>
	public StatId StatTypeId;
	/// <summary>How the value applies to the stat, flat or as a percentage.</summary>
	public ModifierType Type;
	/// <summary>The amount the modifier adds or scales by.</summary>
	public float Value;
	/// <summary>Seconds left before the modifier expires, or a value at or below zero for one that never does.</summary>
	public float Duration;
	/// <summary>The string registry id of the map function that decides the value each tick, or 0 when none does.</summary>
	public int WasmFuncStringId;
	/// <summary>The level of the source that applied the modifier, which a scaled value is read against.</summary>
	public int SourceLevel;
	/// <summary>The string registry id of the upgrade that applied the modifier, so removing that upgrade can be targeted.</summary>
	public int SourceUpgradeStringId;

	/// <summary>Builds a modifier for one stat.</summary>
	/// <param name="statTypeId">The stat the modifier changes.</param>
	/// <param name="type">How the value applies to the stat.</param>
	/// <param name="value">The amount the modifier adds or scales by.</param>
	/// <param name="duration">Seconds until the modifier expires, or a value at or below zero to never expire.</param>
	/// <param name="wasmFunctionName">The map function that decides the value each tick, or empty for a fixed value.</param>
	/// <param name="sourceLevel">The level of the source that applied the modifier.</param>
	/// <param name="sourceUpgradeId">The upgrade that applied the modifier, or empty for none.</param>
	public StatModifier(
		StatId statTypeId,
		ModifierType type,
		float value,
		float duration = -1f,
		string wasmFunctionName = "",
		int sourceLevel = 1,
		string sourceUpgradeId = "")
	{
		StatTypeId = statTypeId;
		Type = type;
		Value = value;
		Duration = duration;
		WasmFuncStringId = StringRegistry.GetOrAdd(wasmFunctionName);
		SourceLevel = sourceLevel;
		SourceUpgradeStringId = StringRegistry.GetOrAdd(sourceUpgradeId);
	}

	/// <summary>Builds a modifier whose value comes only from its fields, with no map function and no source upgrade.</summary>
	/// <param name="statTypeId">The stat the modifier changes.</param>
	/// <param name="type">How the value applies to the stat.</param>
	/// <param name="value">The amount the modifier adds or scales by.</param>
	/// <param name="duration">Seconds until the modifier expires, or a value at or below zero to never expire.</param>
	public StatModifier(StatId statTypeId, ModifierType type, float value, float duration)
		: this(statTypeId, type, value, duration, string.Empty, 1, string.Empty)
	{
	}

	/// <summary>The map function that decides the value each tick, resolved through the string registry.</summary>
	public string WASMFunctionName
	{
		get => StringRegistry.Get(WasmFuncStringId);
		set => WasmFuncStringId = StringRegistry.GetOrAdd(value);
	}

	/// <summary>The upgrade that applied the modifier, resolved through the string registry.</summary>
	public string SourceUpgradeId
	{
		get => StringRegistry.Get(SourceUpgradeStringId);
		set => SourceUpgradeStringId = StringRegistry.GetOrAdd(value);
	}
}
