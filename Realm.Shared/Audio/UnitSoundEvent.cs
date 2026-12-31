namespace Realm.Shared.Audio;

public enum UnitSoundEvent
{
	Select,
	MoveOrder,
	AttackOrder,
	AttackImpact,
	Wounded,
	Death,
	Ready,
	SpellCast
}

public static class UnitSoundEvents
{
	public static readonly UnitSoundEvent[] All =
	[
		UnitSoundEvent.Select,
		UnitSoundEvent.MoveOrder,
		UnitSoundEvent.AttackOrder,
		UnitSoundEvent.AttackImpact,
		UnitSoundEvent.Wounded,
		UnitSoundEvent.Death,
		UnitSoundEvent.Ready,
		UnitSoundEvent.SpellCast
	];

	public static string ToTag(UnitSoundEvent value) => value.ToString();

	public static bool TryParse(string? value, out UnitSoundEvent result)
	{
		result = default;
		if (string.IsNullOrWhiteSpace(value)) return false;
		return Enum.TryParse(value.Trim(), ignoreCase: true, out result) && Enum.IsDefined(result);
	}

	public static int Priority(UnitSoundEvent value)
	{
		return value switch
		{
			UnitSoundEvent.Death => 100,
			UnitSoundEvent.Wounded => 80,
			UnitSoundEvent.SpellCast => 70,
			UnitSoundEvent.AttackImpact => 45,
			UnitSoundEvent.Ready => 40,
			UnitSoundEvent.Select => 25,
			UnitSoundEvent.MoveOrder => 20,
			UnitSoundEvent.AttackOrder => 20,
			_ => 10
		};
	}

	public static bool IsImportant(UnitSoundEvent value) => Priority(value) >= 70;
}
