using CommandLine;

namespace Realm.Tools.Cli;

[Verb("texture_mesh", HelpText = "Paint a texture onto a mesh from a reference image with GameAsset-Tex 4B.")]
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

	[Option("steps", Required = false, Default = 20, HelpText = "Inference steps (default: 20).")]
	public int Steps { get; set; } = 20;

	[Option("resolution", Required = false, Default = 1024, HelpText = "Albedo view resolution (default: 1024).")]
	public int Resolution { get; set; } = 1024;

	[Option("texture-size", Required = false, Default = 2048, HelpText = "Output texture size (default: 2048).")]
	public int TextureSize { get; set; } = 2048;

	[Option("pbr-reference-image", Required = false, HelpText = "Optional PBR reference image for the material bake branch.")]
	public string? PbrReferenceImagePath { get; set; }

	[Option("pbr-resolution", Required = false, Default = 512, HelpText = "PBR view resolution before upscaling to the albedo view size (default: 512).")]
	public int PbrResolution { get; set; } = 512;
}
