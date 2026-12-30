namespace Realm.Shared.Animation;

public class GlbAutoRiggerOptions
{
	public int Seed { get; set; } = 0;
	public int NumBeams { get; set; } = 10;
	public int TopK { get; set; } = 5;
	public double TopP { get; set; } = 0.95;
	public double Temperature { get; set; } = 1.0;
	public double RepetitionPenalty { get; set; } = 2.0;
	public bool UseSkeleton { get; set; } = false;
	public bool Postprocess { get; set; } = false;
	public bool CreatureMode { get; set; } = false;
	public Action<string>? LogCallback { get; set; }
}
