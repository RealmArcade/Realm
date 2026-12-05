using Godot;

namespace Realm.Client.UI.InGame;

[GlobalClass]
public partial class RichTooltipIcon : TextureRect
{
	public override Control _MakeCustomTooltip(string forText)
	{
		return RichTooltip.Create(forText);
	}
}
