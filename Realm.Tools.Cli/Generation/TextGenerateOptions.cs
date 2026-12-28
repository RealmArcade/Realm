using CommandLine;

namespace Realm.Tools.Cli;

[Verb("text_generate", HelpText = "Generate text with the local Gemma 4 model through ComfyUI (prompt augmentation, translation, tagging, image analysis).")]
public class TextGenerateOptions
{
	[Option('p', "prompt", Required = true, HelpText = "Prompt to send to the model.")]
	public string Prompt { get; set; } = string.Empty;

	[Option("image", Required = false, HelpText = "Optional image path for vision requests.")]
	public string? ImagePath { get; set; }

	[Option("think", Required = false, Default = false, HelpText = "Enable model thinking mode (default: false).")]
	public bool Think { get; set; } = false;

	[Option("output", Required = false, HelpText = "Optional file path to write the response to.")]
	public string? OutputPath { get; set; }
}
