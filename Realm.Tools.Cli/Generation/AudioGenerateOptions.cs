using CommandLine;

namespace Realm.Tools.Cli;

[Verb("audio_generate", HelpText = "Generate music or sound effects with Stable Audio 3 GGUF (audio.cpp).")]
public class AudioGenerateOptions
{
	[Option('p', "prompt", Required = true, HelpText = "Text prompt describing the audio.")]
	public string Prompt { get; set; } = string.Empty;

	[Option('o', "output", Required = true, HelpText = "Output WAV path.")]
	public string Output { get; set; } = string.Empty;

	[Option('k', "kind", Required = false, Default = "sfx", HelpText = "Model kind: sfx or music (default: sfx).")]
	public string Kind { get; set; } = "sfx";

	[Option('d', "duration", Required = false, Default = 5.0, HelpText = "Duration in seconds (default: 5).")]
	public double DurationSeconds { get; set; } = 5.0;

	[Option("steps", Required = false, Default = 8, HelpText = "Inference steps (default: 8).")]
	public int Steps { get; set; } = 8;

	[Option("guidance-scale", Required = false, Default = 1.0, HelpText = "Guidance scale (default: 1.0).")]
	public double GuidanceScale { get; set; } = 1.0;

	[Option('s', "seed", Required = false, Default = -1L, HelpText = "Seed; negative means random (default: -1).")]
	public long Seed { get; set; } = -1;

	[Option("negative", Required = false, HelpText = "Negative prompt.")]
	public string? NegativePrompt { get; set; }

	[Option("backend", Required = false, HelpText = "Backend override: cuda, vulkan, cpu or metal (default: platform default).")]
	public string? Backend { get; set; }
}
