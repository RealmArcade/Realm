using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Realm.Ecs;

namespace Realm.Shared.Simulation;

public readonly record struct LobbySettingValue(int SettingId, int Value);

public class LobbyMatchSetting
{
	public int SettingId { get; set; }

	public string Label { get; set; } = string.Empty;

	public string Tooltip  { get; set; } = string.Empty;

	public LobbySettingControl Control { get; set; }

	public int Value { get; set; }

	public int Minimum { get; set; }

	public int Maximum { get; set; } = 1;

	public string[] Options { get; set; } = Array.Empty<string>();

	public bool IsOn => Value != 0;
}

public class LobbySettingSet
{
	private readonly SortedDictionary<int, int> _values = new();

	public bool IsEmpty => _values.Count == 0;

	public int Count => _values.Count;

	public void Set(int settingId, int value)
	{
		_values[settingId] = value;
	}

	public int Get(int settingId)
	{
		return _values.TryGetValue(settingId, out int value) ? value : 0;
	}

	public bool Contains(int settingId)
	{
		return _values.ContainsKey(settingId);
	}

	public void CopyFrom(LobbySettingSet source)
	{
		_values.Clear();
		foreach (KeyValuePair<int, int> pair in source._values) _values[pair.Key] = pair.Value;
	}

	public void CopyFrom(IReadOnlyList<LobbySettingValue> values)
	{
		_values.Clear();
		if (values == null) return;

		for (int index = 0; index < values.Count; index++) Set(values[index].SettingId, values[index].Value);
	}

	public LobbySettingValue[] ToValues()
	{
		var values = new LobbySettingValue[_values.Count];
		int index = 0;
		foreach (KeyValuePair<int, int> pair in _values) values[index++] = new LobbySettingValue(pair.Key, pair.Value);

		return values;
	}

	public string Describe()
	{
		if (_values.Count == 0) return "standard";

		var builder = new StringBuilder();
		foreach (KeyValuePair<int, int> pair in _values)
		{
			if (builder.Length > 0) builder.Append(", ");
			builder.Append(pair.Key.ToString(CultureInfo.InvariantCulture)).Append('=').Append(pair.Value.ToString(CultureInfo.InvariantCulture));
		}

		return builder.ToString();
	}
}
