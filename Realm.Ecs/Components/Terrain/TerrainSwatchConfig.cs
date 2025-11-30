using System.Runtime.InteropServices;
namespace Realm.Ecs.Components.Terrain
{
	/// <summary>
	/// Stores procedural height-blending calibration parameters for a terrain texture swatch.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public struct TerrainSwatchConfig
	{
		/// <summary>How strongly the calibrated height drives the blend against the neighbouring swatches.</summary>
		public float HeightScale;

		/// <summary>Shifts the calibrated height, so a swatch can sit above or below its neighbours.</summary>
		public float HeightOffset;

		/// <summary>Hardens or softens the crevices the blend darkens, where a higher power keeps the dirt in the cracks.</summary>
		public float CrevicePower;

		/// <summary>How much the edge noise breaks up the border between two swatches.</summary>
		public float EdgeNoiseInfluence;

		/// <summary>States the calibration of one swatch, every value defaulting to a neutral blend.</summary>
		/// <param name="heightScale">How strongly the calibrated height drives the blend.</param>
		/// <param name="heightOffset">Shifts the calibrated height.</param>
		/// <param name="crevicePower">Hardens or softens the crevices the blend darkens.</param>
		/// <param name="edgeNoiseInfluence">How much the edge noise breaks up the border.</param>
		public TerrainSwatchConfig(float heightScale = 1.0f, float heightOffset = 0.0f, float crevicePower = 1.0f, float edgeNoiseInfluence = 1.0f)
		{
			HeightScale = heightScale;
			HeightOffset = heightOffset;
			CrevicePower = crevicePower;
			EdgeNoiseInfluence = edgeNoiseInfluence;
		}
	}
}