namespace Realm.MapGeneration;

public readonly record struct TerrainSwatch(
	int Index,
	string Name,
	TerrainSurfaceKind Kind,
	int DefaultPathingCode,
	float Red,
	float Green,
	float Blue,
	bool HasColour)
{
	public static TerrainSwatch Empty(int index)
	{
		return new TerrainSwatch(index, string.Empty, TerrainSurfaceKind.Unknown, 44, 0.5f, 0.5f, 0.5f, false);
	}

	public const float SquaredDistanceScale = 1f / 10000f;

	public float ColourDistance(float red, float green, float blue)
	{
		return LabColour.FromSrgb(Red, Green, Blue).SquaredDeltaE2000(LabColour.FromSrgb(red, green, blue)) * SquaredDistanceScale;
	}
}
