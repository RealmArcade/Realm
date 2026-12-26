using CommandLine;

namespace Realm.Tools.Cli;

[Verb("texture_mesh", HelpText = "Paint a texture onto a mesh from a reference image with UltraTex.")]
public class TextureMeshOptions
{
	[Option("mesh", Required = true, HelpText = "Input untextured GLB mesh path.")]
	public string Mesh { get; set; } = string.Empty;

	[Option('i', "input", Required = true, HelpText = "Input reference image path.")]
	public string Input { get; set; } = string.Empty;

	[Option('o', "output", Required = true, HelpText = "Output textured GLB path.")]
	public string Output { get; set; } = string.Empty;

	[Option('s', "seed", Required = false, Default = -1L, HelpText = "Seed; negative means random (default: -1).")]
	public long Seed { get; set; } = -1;

	[Option("steps", Required = false, Default = 4, HelpText = "Inference steps (default: 4).")]
	public int Steps { get; set; } = 4;

	[Option("resolution", Required = false, Default = 1024, HelpText = "View resolution (default: 1024).")]
	public int Resolution { get; set; } = 1024;

	[Option("texture-size", Required = false, Default = 1024, HelpText = "Output texture size (default: 1024).")]
	public int TextureSize { get; set; } = 1024;
}
