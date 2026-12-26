using CommandLine;

namespace Realm.Tools.Cli;

[Verb("mesh_generate", HelpText = "Generate an untextured GLB mesh from a reference image with Hunyuan3D-2mini Turbo.")]
public class MeshGenerateOptions
{
	[Option('i', "input", Required = true, HelpText = "Input reference image path.")]
	public string Input { get; set; } = string.Empty;

	[Option('o', "output", Required = true, HelpText = "Output GLB mesh path.")]
	public string Output { get; set; } = string.Empty;

	[Option('s', "seed", Required = false, Default = -1L, HelpText = "Seed; negative means random (default: -1).")]
	public long Seed { get; set; } = -1;

	[Option("steps", Required = false, Default = 5, HelpText = "Inference steps (default: 5).")]
	public int Steps { get; set; } = 5;

	[Option("guidance-scale", Required = false, Default = 5.5, HelpText = "Guidance scale (default: 5.5).")]
	public double GuidanceScale { get; set; } = 5.5;

	[Option("octree-resolution", Required = false, Default = 512, HelpText = "VAE octree resolution (default: 512).")]
	public int OctreeResolution { get; set; } = 512;

	[Option("target-face-count", Required = false, Default = 30000, HelpText = "Maximum output face count; 0 disables decimation (default: 30000).")]
	public int TargetFaceCount { get; set; } = 30000;
}
