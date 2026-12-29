using CommandLine;

namespace Realm.Tools.Cli;

[Verb("image_generate", HelpText = "Generate an image with FLUX.2 Klein 4B NVFP4 (ComfyUI).")]
public class ImageGenerateOptions
{
	[Option('p', "prompt", Required = true, HelpText = "Text prompt describing the image.")]
	public string Prompt { get; set; } = string.Empty;

	[Option('o', "output", Required = true, HelpText = "Output PNG path.")]
	public string Output { get; set; } = string.Empty;

	[Option('n', "negative", Required = false, HelpText = "Negative prompt.")]
	public string? NegativePrompt { get; set; }

	[Option("init-image", Required = false, HelpText = "Unused; use --ref-image for FLUX.2 latent edit.")]
	public string? InitImagePath { get; set; }

	[Option("ref-image", Required = false, HelpText = "Reference image for FLUX.2 latent edit.")]
	public string? ReferenceImagePath { get; set; }

	[Option('W', "width", Required = false, Default = 1024, HelpText = "Image width in pixels (default: 1024).")]
	public int Width { get; set; } = 1024;

	[Option('H', "height", Required = false, Default = 1024, HelpText = "Image height in pixels (default: 1024).")]
	public int Height { get; set; } = 1024;

	[Option("steps", Required = false, Default = 4, HelpText = "Sampling steps (default: 4 for FLUX.2 klein).")]
	public int Steps { get; set; } = 4;

	[Option("cfg-scale", Required = false, Default = 1.0, HelpText = "Guidance scale (default: 1.0).")]
	public double CfgScale { get; set; } = 1.0;

	[Option('s', "seed", Required = false, Default = -1L, HelpText = "Seed; negative means random (default: -1).")]
	public long Seed { get; set; } = -1;

	[Option("strength", Required = false, Default = 0.75, HelpText = "Unused; image-to-image is not supported.")]
	public double Strength { get; set; } = 0.75;

	[Option("backend", Required = false, HelpText = "Unused; kept for command compatibility.")]
	public string? Backend { get; set; }
}
