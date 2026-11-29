namespace Realm.MapGeneration;

public class MinimapImageFilterSettings
{
	public int DenoiseRadius { get; set; }

	public float BlurRadius { get; set; }

	public bool AutoLevels { get; set; } = true;

	public float BlackPoint { get; set; }

	public float WhitePoint { get; set; } = 1f;

	public float ExposureStops { get; set; }

	public float Contrast { get; set; } = 1f;

	public float Gamma { get; set; } = 1f;

	public float Saturation { get; set; } = 1f;

	public float Vibrance { get; set; }

	public float HueShiftDegrees { get; set; }

	public float Temperature { get; set; }

	public float Tint { get; set; }

	public float LocalContrast { get; set; }

	public float Sharpness { get; set; }

	public float ChromaDetail { get; set; }

	public int PosterizeLevels { get; set; }

	public bool IsNeutral =>
		DenoiseRadius <= 0 &&
		BlurRadius <= 0.001f &&
		!AutoLevels &&
		BlackPoint <= 0.0001f &&
		WhitePoint >= 0.9999f &&
		ExposureStops == 0f &&
		Contrast == 1f &&
		Gamma == 1f &&
		Saturation == 1f &&
		Vibrance == 0f &&
		HueShiftDegrees == 0f &&
		Temperature == 0f &&
		Tint == 0f &&
		LocalContrast == 0f &&
		Sharpness == 0f &&
		ChromaDetail == 0f &&
		PosterizeLevels <= 1;

	public void Reset()
	{
		DenoiseRadius = 0;
		BlurRadius = 0f;
		AutoLevels = true;
		BlackPoint = 0f;
		WhitePoint = 1f;
		ExposureStops = 0f;
		Contrast = 1f;
		Gamma = 1f;
		Saturation = 1f;
		Vibrance = 0f;
		HueShiftDegrees = 0f;
		Temperature = 0f;
		Tint = 0f;
		LocalContrast = 0f;
		Sharpness = 0f;
		ChromaDetail = 0f;
		PosterizeLevels = 0;
	}
}
