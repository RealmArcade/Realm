using Godot;

namespace Realm.Client.UI.InGame;

[GlobalClass]
public partial class RichTooltipLabel : Label
{
	public override GodotObject _MakeCustomTooltip(string forText)
	{
		return RichTooltip.Create(forText);
	}
}
