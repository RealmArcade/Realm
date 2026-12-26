using CommandLine;

namespace Realm.Tools.Cli;

[Verb("voice_generate", HelpText = "Generate speech with Qwen3-TTS 1.7B GGUF (audio.cpp).")]
public class VoiceGenerateOptions
{
	[Option('t', "text", Required = true, HelpText = "Text to speak.")]
	public string Text { get; set; } = string.Empty;

	[Option('o', "output", Required = true, HelpText = "Output WAV path.")]
	public string Output { get; set; } = string.Empty;

	[Option("kind", Required = false, Default = "voicedesign", HelpText = "Model kind: voicedesign or base (default: voicedesign).")]
	public string Kind { get; set; } = "voicedesign";

	[Option("instruct", Required = false, HelpText = "Voice design instruction, used by the voicedesign model.")]
	public string? Instruction { get; set; }

	[Option("voice-ref", Required = false, HelpText = "Reference WAV for the base model.")]
	public string? VoiceReferencePath { get; set; }

	[Option("reference-text", Required = false, HelpText = "Transcript of the reference WAV for the base model.")]
	public string? ReferenceText { get; set; }

	[Option("language", Required = false, Default = "English", HelpText = "Language of the text (default: English).")]
	public string Language { get; set; } = "English";

	[Option('s', "seed", Required = false, Default = -1L, HelpText = "Seed; negative means random (default: -1).")]
	public long Seed { get; set; } = -1;

	[Option("backend", Required = false, HelpText = "Backend override: cuda, vulkan, cpu or metal (default: platform default).")]
	public string? Backend { get; set; }
}
