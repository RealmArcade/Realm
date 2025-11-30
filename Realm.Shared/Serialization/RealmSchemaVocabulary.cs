using System;

namespace Realm.Shared.Serialization;

public enum RealmSchemaControl
{
	Color,

	Tags,

	Flags,

	Textarea,

	Json,

	Text,

	Asset,

	Slider
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum)]
public class SchemaDescriptionAttribute : Attribute
{
	public SchemaDescriptionAttribute(string description)
	{
		Description = description;
	}

	public string Description { get; }
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum)]
public class SchemaTitleAttribute : Attribute
{
	public SchemaTitleAttribute(string title)
	{
		Title = title;
	}

	public string Title { get; }
}

[AttributeUsage(AttributeTargets.Property, AllowMultiple = true)]
public class SchemaReferenceAttribute : Attribute
{
	public SchemaReferenceAttribute(params string[] sheets)
	{
		Sheets = sheets;
	}

	public string[] Sheets { get; }
}

[AttributeUsage(AttributeTargets.Property, AllowMultiple = true)]
public class SchemaDictionaryReferenceAttribute : Attribute
{
	public SchemaDictionaryReferenceAttribute(string dictionary)
	{
		Dictionary = dictionary;
	}

	public string Dictionary { get; }
}

[AttributeUsage(AttributeTargets.Property, AllowMultiple = true)]
public class SchemaAssetAttribute : Attribute
{
	public SchemaAssetAttribute(string[] kinds, string[] folders)
	{
		Kinds = kinds;
		Folders = folders;
	}

	public string[] Kinds { get; }

	public string[] Folders { get; }
}

[AttributeUsage(AttributeTargets.Property)]
public class SchemaControlAttribute : Attribute
{
	public SchemaControlAttribute(RealmSchemaControl control)
	{
		Control = control;
	}

	public RealmSchemaControl Control { get; }
}

[AttributeUsage(AttributeTargets.Property)]
public class SchemaUnitAttribute : Attribute
{
	public SchemaUnitAttribute(string unit)
	{
		Unit = unit;
	}

	public string Unit { get; }
}

[AttributeUsage(AttributeTargets.Property, AllowMultiple = true)]
public class SchemaFlagAttribute : Attribute
{
	public SchemaFlagAttribute(int value, string label)
	{
		Value = value;
		Label = label;
	}

	public int Value { get; }

	public string Label { get; }
}

[AttributeUsage(AttributeTargets.Property, AllowMultiple = true)]
public class SchemaEnumLabelAttribute : Attribute
{
	public SchemaEnumLabelAttribute(int value, string label)
	{
		Value = value;
		Label = label;
	}

	public int Value { get; }

	public string Label { get; }
}

[AttributeUsage(AttributeTargets.Property)]
public class SchemaRangeAttribute : Attribute
{
	public SchemaRangeAttribute(double minimum, double maximum)
	{
		Minimum = minimum;
		Maximum = maximum;
	}

	public double Minimum { get; }

	public double Maximum { get; }
}

[AttributeUsage(AttributeTargets.Property)]
public class SchemaSensitiveAttribute : Attribute
{
}

[AttributeUsage(AttributeTargets.Property)]
public class SchemaDerivedAttribute : Attribute
{
	public SchemaDerivedAttribute(string source)
	{
		Source = source;
	}

	public string Source { get; }
}
