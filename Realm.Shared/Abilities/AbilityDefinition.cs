using System.Collections.Generic;
using Realm.Shared.Metadata;

namespace Realm.Shared.Abilities;

public class AbilityDefinition
{
	public List<AbilityEffectDefinition> Effects { get; set; } = new();


	public string Id { get; set; } = "";
	public string DisplayName { get; set; } = "";
	public string TooltipTemplate { get; set; } = "";
	public string IconPath { get; set; } = "";
	public bool IsInstant { get; set; }

	public bool IsPassive { get; set; }

	public Metadata.TargetType TargetType { get; set; } = Metadata.TargetType.None;
	public string Hotkey { get; set; } = "";
	public int GridX { get; set; } = -1;
	public int GridY { get; set; } = -1;
	public float ManaCost { get; set; } = 0f;
	public float CostGold { get; set; } = 0f;
	public float CostWood { get; set; } = 0f;
	public float CostStone { get; set; } = 0f;
	public float Cooldown { get; set; } = 0f;
	public float TargetRange { get; set; } = 0f;
	public float AreaOfEffectRadius { get; set; } = 0f;

	/// <summary>
	///     How far the client draws this ability's reach while it is aimed. It is presentation only and unrelated to
	///     <see cref="TargetRange"/>, which is the range the authority refuses a cast beyond.
	/// </summary>
	public float PreviewRange { get; set; }

	public float PreviewLength { get; set; }
	public float PreviewWidth { get; set; }
	public float PreviewYawDegrees { get; set; }
	public float PreviewMaxDistance { get; set; }
	public float PreviewMinDistance { get; set; }

	public float Damage { get; set; } = 0f;

	public float Healing { get; set; } = 0f;
	public bool AutoCastEnabled { get; set; }
	public AutoCastTargetRule AutoCastTargetRule { get; set; } = AutoCastTargetRule.NearestEnemy;
	public float AutoCastAllyHealthPercentBelow { get; set; } = 1f;
	public float AutoCastManaReserve { get; set; }
	public float AutoCastMinManaPercent { get; set; }
	public string? VisualEffect { get; set; }

	public string? ProjectileId { get; set; }

	public string? PlacementTemplateId { get; set; }
	public string? CastSound { get; set; }
}