using CommandLine;

namespace Realm.Tools.Cli;

[Verb("rig_humanoid", HelpText = "Auto-rig a humanoid 3D model with a Mixamo-compatible skeleton using the SkinTokens model and optimize into .rmesh.")]
public class RigHumanoidOptions : ModelCliOptionsBase
{
	[Option("seed", Required = false, Default = 0, HelpText = "Seed for point and token sampling (default: 0).")]
	public int Seed { get; set; } = 0;

	[Option("num-beams", Required = false, Default = 10, HelpText = "Beam sampling width (default: 10).")]
	public int NumBeams { get; set; } = 10;

	[Option("top-k", Required = false, Default = 5, HelpText = "Top-k sampling (default: 5).")]
	public int TopK { get; set; } = 5;

	[Option("top-p", Required = false, Default = 0.95, HelpText = "Nucleus sampling probability (default: 0.95).")]
	public double TopP { get; set; } = 0.95;

	[Option("temperature", Required = false, Default = 1.0, HelpText = "Sampling temperature (default: 1.0).")]
	public double Temperature { get; set; } = 1.0;

	[Option("repetition-penalty", Required = false, Default = 2.0, HelpText = "Penalty on repeated tokens (default: 2.0).")]
	public double RepetitionPenalty { get; set; } = 2.0;

	[Option("use-skeleton", Required = false, Default = false, HelpText = "Keep the skeleton of an already skinned model and predict only skin weights (default: false).")]
	public bool UseSkeleton { get; set; } = false;

	[Option("postprocess", Required = false, Default = false, HelpText = "Multiply weights by inverse geodesic distance to each joint (default: false).")]
	public bool Postprocess { get; set; } = false;

	[Option("skintokens-dir", Required = false, HelpText = "Install directory for SkinTokens. Falls back to the SKINTOKENS_DIR environment variable, then the AppData default.")]
	public string? SkinTokensDir { get; set; }

	[Option("chroma_key", Required = false, HelpText = "Apply player color mask using this chroma key color (e.g. #FF00FF).")]
	public string? ChromaKey { get; set; }

	[Option("source_image", Required = false, HelpText = "Path to the source reference image to embed in the produced .rmesh.")]
	public string? SourceImage { get; set; }

	[Option("canonical_size", Required = false, Default = false, HelpText = "Normalize the finalized model to the canonical target size.")]
	public bool CanonicalSize { get; set; }
}
