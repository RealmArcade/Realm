using System.Globalization;
using System.Text;

namespace Realm.Ecs.AI.Affordances;

/// <summary>
/// Describes what a named feature measures, which is what makes a weight interpretable and transferable.
/// </summary>
public enum FeatureKind
{
	Continuous,
	Ratio,
	Cost,
	Distance,
	Probability,
	Boolean
}

/// <summary>
/// One named feature of a candidate action, with the range its value is normalised into.
/// </summary>
public readonly record struct FeatureDescriptor(string Name, FeatureKind Kind, float Minimum, float Maximum)
{
	public float Normalize(float value)
	{
		float span = Maximum - Minimum;
		if (span <= 0.000001f) return 0.0f;
		return Math.Clamp((value - Minimum) / span, 0.0f, 1.0f);
	}
}

/// <summary>
/// The ordered set of named features a candidate vector is written against, with a stable hash a profile records so
/// a weight file can never be read against a different meaning. Names are the contract; positions are only a
/// transport detail of the fixed-length vector the ECS still carries.
/// </summary>
public class FeatureSchema
{
	public const string PositionalAdapterVersion = "1.0.0";

	private readonly FeatureDescriptor[] _features;
	private readonly string[] _names;
	private readonly Dictionary<string, int> _indexByName;

	public FeatureSchema(string version, IReadOnlyList<FeatureDescriptor> features)
	{
		if (features == null || features.Count == 0) throw new ArgumentException("a feature schema needs at least one feature", nameof(features));

		Version = string.IsNullOrWhiteSpace(version) ? PositionalAdapterVersion : version;
		_features = new FeatureDescriptor[features.Count];
		_names = new string[features.Count];
		_indexByName = new Dictionary<string, int>(features.Count, StringComparer.OrdinalIgnoreCase);

		for (int index = 0; index < features.Count; index++)
		{
			FeatureDescriptor feature = features[index];
			if (string.IsNullOrWhiteSpace(feature.Name)) throw new ArgumentException($"feature {index} has no name", nameof(features));
			if (_indexByName.ContainsKey(feature.Name)) throw new ArgumentException($"feature '{feature.Name}' appears twice", nameof(features));

			_features[index] = feature;
			_names[index] = feature.Name;
			_indexByName[feature.Name] = index;
		}

		Hash = ComputeHash(Version, _features);
	}

	public string Version { get; }

	public string Hash { get; }

	public int Count => _features.Length;

	public IReadOnlyList<FeatureDescriptor> Features => _features;

	public IReadOnlyList<string> Names => _names;

	public bool TryIndexOf(string? name, out int index)
	{
		if (string.IsNullOrWhiteSpace(name))
		{
			index = -1;
			return false;
		}

		return _indexByName.TryGetValue(name, out index);
	}

	public int IndexOf(string name)
	{
		return TryIndexOf(name, out int index) ? index : -1;
	}

	public bool Contains(string name)
	{
		return TryIndexOf(name, out _);
	}

	public float ValueOf(IReadOnlyList<float>? vector, string name)
	{
		if (vector == null) return 0.0f;
		if (!TryIndexOf(name, out int index) || index >= vector.Count) return 0.0f;
		return vector[index];
	}

	public float[] ToVector(IReadOnlyDictionary<string, float>? namedValues)
	{
		var vector = new float[Count];
		if (namedValues == null) return vector;

		for (int index = 0; index < Count; index++)
		{
			if (namedValues.TryGetValue(_names[index], out float value)) vector[index] = value;
		}

		return vector;
	}

	public Dictionary<string, float> Describe(IReadOnlyList<float>? vector)
	{
		var namedValues = new Dictionary<string, float>(Count, StringComparer.Ordinal);
		if (vector == null) return namedValues;

		for (int index = 0; index < Count && index < vector.Count; index++) namedValues[_names[index]] = vector[index];
		return namedValues;
	}

	public static FeatureSchema FromNames(string version, IReadOnlyList<string> names, FeatureKind kind = FeatureKind.Continuous, float minimum = 0.0f, float maximum = 1.0f)
	{
		if (names == null) throw new ArgumentNullException(nameof(names));

		var features = new FeatureDescriptor[names.Count];
		for (int index = 0; index < names.Count; index++) features[index] = new FeatureDescriptor(names[index], kind, minimum, maximum);
		return new FeatureSchema(version, features);
	}

	private static string ComputeHash(string version, IReadOnlyList<FeatureDescriptor> features)
	{
		var builder = new StringBuilder(256);
		builder.Append(version).Append('|');

		for (int index = 0; index < features.Count; index++)
		{
			FeatureDescriptor feature = features[index];
			builder.Append(feature.Name).Append(':')
				.Append(feature.Kind).Append(':')
				.Append(feature.Minimum.ToString("R", CultureInfo.InvariantCulture)).Append(':')
				.Append(feature.Maximum.ToString("R", CultureInfo.InvariantCulture)).Append(';');
		}

		uint hash = 2166136261u;
		foreach (char character in builder.ToString())
		{
			hash ^= (byte)character;
			hash *= 16777619u;
			hash ^= (byte)(character >> 8);
			hash *= 16777619u;
		}

		return hash.ToString("x8", CultureInfo.InvariantCulture);
	}

	public override string ToString()
	{
		return $"{Version}:{Hash}({Count})";
	}
}
