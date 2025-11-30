namespace Realm.Ecs.Common;

/// <summary>
/// Specifies a tooltip description for a property, field, or parameter.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public class TooltipAttribute : Attribute
{
	/// <summary>The text a map authoring surface shows for the member.</summary>
	public string Text { get; }

	/// <summary>Attaches the text a map authoring surface shows for the member.</summary>
	/// <param name="text">The tooltip text.</param>
	public TooltipAttribute(string text)
	{
		Text = text;
	}
}