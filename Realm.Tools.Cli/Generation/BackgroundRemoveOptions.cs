using CommandLine;

namespace Realm.Tools.Cli;

[Verb("background_remove", HelpText = "Remove the background from an image with BEN3.")]
public class BackgroundRemoveOptions
{
	[Option('i', "input", Required = true, HelpText = "Input image path.")]
	public string Input { get; set; } = string.Empty;

	[Option('o', "output", Required = true, HelpText = "Output RGBA PNG path.")]
	public string Output { get; set; } = string.Empty;

	[Option("mask", Required = false, HelpText = "Optional grayscale mask PNG path.")]
	public string? MaskOutput { get; set; }
}
