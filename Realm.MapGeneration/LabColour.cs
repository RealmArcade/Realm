using System;

namespace Realm.MapGeneration;

/// <summary>
/// CIELAB colour used to compare minimap pixels against terrain textures.
/// Euclidean distance in this space tracks perceived colour difference, so a dark olive
/// pixel is far from dark purple even though both are equally dark in RGB.
/// </summary>
public readonly record struct LabColour(float L, float A, float B)
{
	private const float Epsilon = 0.008856f;
	private const float Kappa = 7.787f;
	private const float WhiteX = 0.95047f;
	private const float WhiteZ = 1.08883f;

	public static LabColour FromSrgb(float red, float green, float blue)
	{
		float linearRed = ToLinear(red);
		float linearGreen = ToLinear(green);
		float linearBlue = ToLinear(blue);

		float x = 0.4124f * linearRed + 0.3576f * linearGreen + 0.1805f * linearBlue;
		float y = 0.2126f * linearRed + 0.7152f * linearGreen + 0.0722f * linearBlue;
		float z = 0.0193f * linearRed + 0.1192f * linearGreen + 0.9505f * linearBlue;

		float fx = Pivot(x / WhiteX);
		float fy = Pivot(y);
		float fz = Pivot(z / WhiteZ);

		return new LabColour(116f * fy - 16f, 500f * (fx - fy), 200f * (fy - fz));
	}

	public float SquaredDeltaE2000(LabColour other)
	{
		float deltaE = DeltaE2000(other);
		return deltaE * deltaE;
	}

	public float Hue => HueAngle(B, A);

	public float HueDistance(LabColour other)
	{
		float chroma = MathF.Sqrt(A * A + B * B);
		float otherChroma = MathF.Sqrt(other.A * other.A + other.B * other.B);
		if (chroma < 2f || otherChroma < 2f)
		{
			return 90f;
		}

		float delta = MathF.Abs(HueAngle(B, A) - HueAngle(other.B, other.A));
		return delta > 180f ? 360f - delta : delta;
	}

	/// <summary>
	/// CIEDE2000 colour difference (Sharma, Wu and Dalal). Unlike plain XYZ distance it judges
	/// hue, chroma and lightness independently, so a dark olive pixel keeps matching olive
	/// textures instead of drifting to whichever texture happens to share its brightness.
	/// </summary>
	public float DeltaE2000(LabColour other)
	{
		const float power25To7 = 6103515625f;
		const float toDegrees = 180f / MathF.PI;
		const float toRadians = MathF.PI / 180f;

		float chromaA = MathF.Sqrt(A * A + B * B);
		float chromaB = MathF.Sqrt(other.A * other.A + other.B * other.B);
		float meanChroma = (chromaA + chromaB) * 0.5f;
		float meanChroma7 = MathF.Pow(meanChroma, 7f);
		float g = 0.5f * (1f - MathF.Sqrt(meanChroma7 / (meanChroma7 + power25To7)));

		float adjustedA = (1f + g) * A;
		float adjustedB = (1f + g) * other.A;
		float primeChromaA = MathF.Sqrt(adjustedA * adjustedA + B * B);
		float primeChromaB = MathF.Sqrt(adjustedB * adjustedB + other.B * other.B);
		float primeHueA = HueAngle(B, adjustedA);
		float primeHueB = HueAngle(other.B, adjustedB);

		float deltaL = other.L - L;
		float deltaChroma = primeChromaB - primeChromaA;
		float deltaHueDegrees = 0f;
		if (primeChromaA * primeChromaB > 0f)
		{
			deltaHueDegrees = primeHueB - primeHueA;
			if (deltaHueDegrees > 180f)
			{
				deltaHueDegrees -= 360f;
			}
			else if (deltaHueDegrees < -180f)
			{
				deltaHueDegrees += 360f;
			}
		}

		float deltaHue = 2f * MathF.Sqrt(primeChromaA * primeChromaB) * MathF.Sin(deltaHueDegrees * 0.5f * toRadians);

		float meanL = (L + other.L) * 0.5f;
		float meanPrimeChroma = (primeChromaA + primeChromaB) * 0.5f;
		float meanPrimeHue;
		if (primeChromaA * primeChromaB > 0f)
		{
			float sum = primeHueA + primeHueB;
			meanPrimeHue = MathF.Abs(primeHueA - primeHueB) <= 180f
				? sum * 0.5f
				: sum < 360f ? (sum + 360f) * 0.5f : (sum - 360f) * 0.5f;
		}
		else
		{
			meanPrimeHue = primeHueA + primeHueB;
		}

		float lightnessTerm = meanL - 50f;
		float lightnessTermSquared = lightnessTerm * lightnessTerm;
		float lightnessScale = 1f + 0.015f * lightnessTermSquared / MathF.Sqrt(20f + lightnessTermSquared);
		float chromaScale = 1f + 0.045f * meanPrimeChroma;
		float hueFactor = 1f
			- 0.17f * MathF.Cos((meanPrimeHue - 30f) * toRadians)
			+ 0.24f * MathF.Cos(2f * meanPrimeHue * toRadians)
			+ 0.32f * MathF.Cos((3f * meanPrimeHue + 6f) * toRadians)
			- 0.20f * MathF.Cos((4f * meanPrimeHue - 63f) * toRadians);
		float hueScale = 1f + 0.015f * meanPrimeChroma * hueFactor;

		float rotationHue = (meanPrimeHue - 275f) / 25f;
		float rotation = 30f * MathF.Exp(-rotationHue * rotationHue);
		float meanPrimeChroma7 = MathF.Pow(meanPrimeChroma, 7f);
		float rotationChroma = 2f * MathF.Sqrt(meanPrimeChroma7 / (meanPrimeChroma7 + power25To7));
		float rotationTerm = -MathF.Sin(2f * rotation * toRadians) * rotationChroma;

		float normalisedL = deltaL / lightnessScale;
		float normalisedChroma = deltaChroma / chromaScale;
		float normalisedHue = deltaHue / hueScale;
		return MathF.Sqrt(
			normalisedL * normalisedL
			+ normalisedChroma * normalisedChroma
			+ normalisedHue * normalisedHue
			+ rotationTerm * normalisedChroma * normalisedHue);
	}

	private static float HueAngle(float b, float a)
	{
		if (MathF.Abs(a) < 1e-6f && MathF.Abs(b) < 1e-6f)
		{
			return 0f;
		}

		float degrees = MathF.Atan2(b, a) * (180f / MathF.PI);
		return degrees < 0f ? degrees + 360f : degrees;
	}

	private static float ToLinear(float channel)
	{
		float clamped = Math.Clamp(channel, 0f, 1f);
		return clamped <= 0.04045f ? clamped / 12.92f : MathF.Pow((clamped + 0.055f) / 1.055f, 2.4f);
	}

	private static float Pivot(float value)
	{
		return value > Epsilon ? MathF.Cbrt(value) : Kappa * value + 16f / 116f;
	}
}
