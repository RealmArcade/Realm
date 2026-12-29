using CommandLine;

namespace Realm.Tools.Cli;

[Verb("mesh_generate", HelpText = "Generate an untextured GLB mesh from a reference image with TRELLIS.2 Turbo.")]
public class MeshGenerateOptions
{
	[Option('i', "input", Required = true, HelpText = "Input reference image path.")]
	public string Input { get; set; } = string.Empty;

	[Option('o', "output", Required = true, HelpText = "Output GLB mesh path.")]
	public string Output { get; set; } = string.Empty;

	[Option('s', "seed", Required = false, Default = -1L, HelpText = "Seed; negative means random (default: -1).")]
	public long Seed { get; set; } = -1;

	[Option("structure-steps", Required = false, Default = 12, HelpText = "Sparse structure inference steps (default: 12).")]
	public int StructureSteps { get; set; } = 12;

	[Option("structure-guidance-scale", Required = false, Default = 7.5, HelpText = "Sparse structure guidance scale (default: 7.5).")]
	public double StructureGuidanceScale { get; set; } = 7.5;

	[Option("shape-steps", Required = false, Default = 4, HelpText = "Shape inference steps (default: 4).")]
	public int ShapeSteps { get; set; } = 4;

	[Option("target-resolution", Required = false, Default = 1024, HelpText = "Shape target resolution (default: 1024).")]
	public int TargetResolution { get; set; } = 1024;

	[Option("target-face-count", Required = false, Default = 10000, HelpText = "Output face count for mesh post-processing (default: 10000).")]
	public int TargetFaceCount { get; set; } = 10000;
}
