using CommandLine;

namespace Realm.Tools.Cli;

[Verb("image_generate", HelpText = "Generate or edit an image with FLUX.2 klein 9B GGUF (stable-diffusion.cpp).")]
public class ImageGenerateOptions
{
	[Option('p', "prompt", Required = true, HelpText = "Text prompt describing the image.")]
	public string Prompt { get; set; } = string.Empty;

	[Option('o', "output", Required = true, HelpText = "Output PNG path.")]
	public string Output { get; set; } = string.Empty;

	[Option('n', "negative", Required = false, HelpText = "Negative prompt.")]
	public string? NegativePrompt { get; set; }

	[Option("init-image", Required = false, HelpText = "Image for image-to-image generation.")]
	public string? InitImagePath { get; set; }

	[Option("ref-image", Required = false, HelpText = "Reference image for editing.")]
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

	[Option("strength", Required = false, Default = 0.75, HelpText = "Image-to-image denoise strength (default: 0.75).")]
	public double Strength { get; set; } = 0.75;

	[Option("backend", Required = false, HelpText = "Backend override, e.g. cuda0, vulkan0 (default: auto).")]
	public string? Backend { get; set; }
}
