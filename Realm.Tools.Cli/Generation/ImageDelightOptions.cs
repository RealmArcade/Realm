using CommandLine;

namespace Realm.Tools.Cli;

[Verb("image_delight", HelpText = "Relight an image into a neutral reference with Qwen-Image-2.1 Turbo.")]
public class ImageDelightOptions
{
	[Option('i', "input", Required = true, HelpText = "Input image path.")]
	public string Input { get; set; } = string.Empty;

	[Option('o', "output", Required = true, HelpText = "Output PNG path.")]
	public string Output { get; set; } = string.Empty;

	[Option('s', "seed", Required = false, Default = -1L, HelpText = "Seed; negative means random (default: -1).")]
	public long Seed { get; set; } = -1;

	[Option("steps", Required = false, Default = 8, HelpText = "Inference steps (default: 8).")]
	public int Steps { get; set; } = 8;
}
