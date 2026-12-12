using Godot;

namespace Realm.Client.UI.InGame;

[GlobalClass]
public partial class RichTooltipPanel : PanelContainer
{
	public override GodotObject _MakeCustomTooltip(string forText)
	{
		return RichTooltip.Create(forText);
	}
}
