using CommandLine;

namespace Realm.Tools.Cli;

[Verb("map_terrain", HelpText = "Edit or inspect map terrain binaries with the Realm codecs.")]
public class MapTerrainOptions
{
	[Value(0, MetaName = "command", Required = true, HelpText = "Command to run. Currently: island.")]
	public string Command { get; set; } = string.Empty;

	[Option("map", Required = true, HelpText = "Map folder that holds terrain.json and the terrain files.")]
	public string Map { get; set; } = string.Empty;

	[Option("center-x", Required = false, Default = 0f, HelpText = "Island center X in world meters.")]
	public float CenterX { get; set; }

	[Option("center-z", Required = false, Default = 4f, HelpText = "Island center Z in world meters.")]
	public float CenterZ { get; set; }

	[Option("radius", Required = false, Default = 11f, HelpText = "Outer island radius in world meters.")]
	public float Radius { get; set; } = 11f;

	[Option("flat-radius", Required = false, Default = 9f, HelpText = "Flat center radius in world meters.")]
	public float FlatRadius { get; set; } = 9f;

	[Option("height", Required = false, HelpText = "Flat island height in world meters. Omit to use the nearest land height.")]
	public float? Height { get; set; }

	[Option("shore-height", Required = false, Default = 0.5f, HelpText = "Height at the outer island edge in world meters.")]
	public float ShoreHeight { get; set; } = 0.5f;

	[Option("quad-size", Required = false, Default = 2f, HelpText = "World meters per terrain cell.")]
	public float QuadSize { get; set; } = 2f;

	[Option("ref-x", Required = false, HelpText = "Reference land X in world meters for height and texture.")]
	public float? ReferenceX { get; set; }

	[Option("ref-z", Required = false, HelpText = "Reference land Z in world meters for height and texture.")]
	public float? ReferenceZ { get; set; }

	[Option("backup", Required = false, HelpText = "Backup directory. Defaults to the system temp folder.")]
	public string? Backup { get; set; }

	[Option("report", Required = false, HelpText = "Path for the JSON report. Defaults to the backup directory.")]
	public string? Report { get; set; }
}
